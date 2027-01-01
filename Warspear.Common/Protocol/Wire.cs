using System.Buffers.Binary;
using K4os.Compression.LZ4;

namespace Warspear.Common.Protocol;

/// <summary>
/// Codec do protocolo Warspear Online 13.7.2 (RE — notebook §2.6/§2.8).
///
/// Frame = <c>[varint id][varint size][payload]</c> (LEB128 sem sinal, max 5 bytes),
/// nas duas direções do TCP.
///
/// Pacote <c>id=492</c> = <c>[varint compressed_len][LZ4 block][u32 LE uncompressed_size]</c>;
/// o bloco LZ4 descompacta para um stream de frames varint (o dispatcher do
/// cliente recursa nele — FUN_009f6210).
///
/// Port fiel de <c>F:\WS\PrivateServer\wsserver\core\wire.py</c>.
/// </summary>
public static class Wire
{
    // ------------------------------------------------------------------
    // varint LEB128
    // ------------------------------------------------------------------

    /// <summary>Le um varint sem sinal. Devolve (valor, próximo índice).</summary>
    /// <exception cref="FormatException">varint incompleto ou &gt; 5 bytes</exception>
    public static (int value, int next) ReadVarint(ReadOnlySpan<byte> buf, int i = 0)
    {
        uint v = 0;
        int shift = 0;
        while (true)
        {
            if (i >= buf.Length || shift >= 35)
                throw new FormatException("varint incompleto/invalido");
            byte b = buf[i];
            i++;
            v |= (uint)(b & 0x7F) << shift;
            if ((b & 0x80) == 0)
                return ((int)v, i);
            shift += 7;
        }
    }

    /// <summary>Escreve um varint sem sinal (LEB128).</summary>
    public static byte[] WriteVarint(uint v)
    {
        var outBuf = new List<byte>(5);
        while (true)
        {
            byte b = (byte)(v & 0x7F);
            v >>= 7;
            if (v != 0)
                outBuf.Add((byte)(b | 0x80));
            else
            {
                outBuf.Add(b);
                return outBuf.ToArray();
            }
        }
    }

    public static byte[] WriteVarint(int v) => WriteVarint((uint)v);

    /// <summary>Escreve um u16 little-endian em 2 bytes.</summary>
    public static byte[] GetBytesUInt16(ushort v)
    {
        return new byte[] { (byte)(v & 0xFF), (byte)((v >> 8) & 0xFF) };
    }

    // ------------------------------------------------------------------
    // LZ4 block (sem frame header — FUN_00556d90 no cliente)
    // ------------------------------------------------------------------

    /// <summary>
    /// Descompacta um bloco LZ4 clássico. <paramref name="expectedLen"/> =
    /// tamanho declarado (trailer u32 do id=492); o decode precisa exatamente
    /// preencher esse tamanho (senão o stream está corrompido).
    /// </summary>
    public static byte[] Lz4Decompress(ReadOnlySpan<byte> src, int expectedLen)
    {
        if (expectedLen < 0 || expectedLen > (64 << 20))
            throw new FormatException($"lz4: saida excedeu limite ({expectedLen})");
        var dst = new byte[expectedLen];
        int decoded = LZ4Codec.Decode(src, dst);
        if (decoded < 0)
            throw new FormatException("lz4: bloco invalido");
        if (decoded != expectedLen)
            throw new FormatException($"lz4: ulen {expectedLen} != saida {decoded}");
        return dst;
    }

    /// <summary>Comprime em bloco LZ4 cru (equivale a lz4.block.compress(store_size=False)).</summary>
    public static byte[] Lz4Compress(ReadOnlySpan<byte> data)
    {
        var dst = new byte[LZ4Codec.MaximumOutputSize(data.Length)];
        int encoded = LZ4Codec.Encode(data, dst);
        if (encoded <= 0)
            throw new FormatException("lz4: falha ao comprimir");
        return dst.AsSpan(0, encoded).ToArray();
    }

    // ------------------------------------------------------------------
    // pacote id=492
    // ------------------------------------------------------------------

    /// <summary>Extrai o stream de frames interno de um payload id=492.</summary>
    public static byte[] Unpack492(ReadOnlySpan<byte> payload)
    {
        var (clen, off) = ReadVarint(payload, 0);
        if (off + clen + 4 > payload.Length)
            throw new FormatException($"id=492: bloco truncado (clen={clen}, rest={payload.Length - off})");
        var comp = payload.Slice(off, clen);
        uint ulen = BinaryPrimitives.ReadUInt32LittleEndian(payload.Slice(off + clen, 4));
        return Lz4Decompress(comp, (int)ulen);
    }

    /// <summary>Monta um payload id=492 a partir do stream de frames interno.</summary>
    public static byte[] Pack492(ReadOnlySpan<byte> innerFrames)
    {
        var comp = Lz4Compress(innerFrames);
        var head = WriteVarint(comp.Length);
        var result = new byte[head.Length + comp.Length + 4];
        head.CopyTo(result, 0);
        comp.CopyTo(result.AsSpan(head.Length));
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(head.Length + comp.Length), (uint)innerFrames.Length);
        return result;
    }

    // ------------------------------------------------------------------
    // frames
    // ------------------------------------------------------------------

    /// <summary>
    /// Separa <c>[varint id][varint size][payload]</c> em frames completos.
    /// Para no primeiro frame incompleto (devolve os completos até lá).
    /// </summary>
    public static List<(int pid, byte[] payload)> ParseFrames(ReadOnlySpan<byte> buf)
    {
        var frames = new List<(int, byte[])>();
        int i = 0;
        int n = buf.Length;
        while (i < n)
        {
            int pid, size;
            try
            {
                (pid, i) = ReadVarint(buf, i);
                (size, i) = ReadVarint(buf, i);
            }
            catch (FormatException)
            {
                break;
            }
            if (i + size > n)
                break;
            frames.Add((pid, buf.Slice(i, size).ToArray()));
            i += size;
        }
        return frames;
    }

    /// <summary>Monta um frame completo <c>[varint id][varint size][payload]</c>.</summary>
    public static byte[] Frame(int pid, ReadOnlySpan<byte> payload)
    {
        var head = WriteVarint(pid);
        var size = WriteVarint(payload.Length);
        var result = new byte[head.Length + size.Length + payload.Length];
        head.CopyTo(result, 0);
        size.CopyTo(result.AsSpan(head.Length));
        payload.CopyTo(result.AsSpan(head.Length + size.Length));
        return result;
    }

    /// <summary>Le o varint id de um frame bruto (primeiro campo).</summary>
    public static int SplitFrame(ReadOnlySpan<byte> raw, out int payloadOffset, out int payloadSize)
    {
        var (pid, i) = ReadVarint(raw, 0);
        var (size, j) = ReadVarint(raw, i);
        payloadOffset = j;
        payloadSize = size;
        return pid;
    }
}
