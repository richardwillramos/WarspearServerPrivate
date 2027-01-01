namespace Warspear.Common.Protocol;

/// <summary>
/// Separa o TCP em mensagens completas — framing confirmado do Warspear
/// (notebook §2.6): frames <c>[varint id][varint size][payload]</c> LEB128
/// (max 5 bytes) nas duas direções.
///
/// Port fiel de <c>wsserver/core/codec.py::FrameSplitter</c>: devolve o frame
/// BRUTO (com cabeçalho); incomplete fica no buffer até chegar o resto.
/// </summary>
public sealed class FrameSplitter
{
    public const int MaxVarintBytes = 5;
    public const int MaxSize = 1 << 26; // blob id=492 chega a ~13KB; margem generosa

    private byte[] _buf = new byte[16 * 1024];
    private int _len;

    /// <summary>Acumula <paramref name="data"/> e devolve os frames completos encontrados.</summary>
    /// <exception cref="FormatException">framing corrompido (varint/size fora do domínio)</exception>
    public List<byte[]> Feed(ReadOnlySpan<byte> data)
    {
        if (!data.IsEmpty)
        {
            Ensure(_len + data.Length);
            data.CopyTo(_buf.AsSpan(_len));
            _len += data.Length;
        }

        var outFrames = new List<byte[]>();
        while (true)
        {
            var (frame, consumed) = TryParse();
            if (frame == null)
                break;
            Buffer.BlockCopy(_buf, consumed, _buf, 0, _len - consumed);
            _len -= consumed;
            outFrames.Add(frame);
        }
        return outFrames;
    }

    private (byte[]? frame, int consumed) TryParse()
    {
        var buf = _buf.AsSpan(0, _len);
        int i = 0;
        int n = buf.Length;

        // varint id
        bool idDone = false;
        for (int k = 0; k < MaxVarintBytes; k++)
        {
            if (i >= n)
                return (null, 0);
            byte b = buf[i];
            i++;
            if ((b & 0x80) == 0) { idDone = true; break; }
        }
        if (!idDone)
            throw new FormatException("framing corrompido: varint id > 5 bytes");

        // varint size
        int size = 0;
        int shift = 0;
        bool sizeDone = false;
        for (int k = 0; k < MaxVarintBytes; k++)
        {
            if (i >= n)
                return (null, 0);
            byte b = buf[i];
            i++;
            size |= (b & 0x7F) << shift;
            if ((b & 0x80) == 0) { sizeDone = true; break; }
            shift += 7;
        }
        if (!sizeDone)
            throw new FormatException("framing corrompido: varint size > 5 bytes");
        if (size > MaxSize)
            throw new FormatException($"framing corrompido: size={size}");
        if (i + size > n)
            return (null, 0);

        var frame = buf.Slice(0, i + size).ToArray();
        return (frame, i + size);
    }

    private void Ensure(int capacity)
    {
        if (capacity <= _buf.Length)
            return;
        int newSize = Math.Max(_buf.Length * 2, capacity);
        Array.Resize(ref _buf, newSize);
    }
}
