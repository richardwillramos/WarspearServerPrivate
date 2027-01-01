using System.Buffers.Binary;

namespace Warspear.Common.Net;

/// <summary>
/// Registro de personagem — usado no id=63 (master) e no id=6 (criacao).
///
/// Layout extraido byte a byte de duas fontes oficiais:
///
///   - ``criacao_oficial.pcapng``: S->C **id=6** (87B, "Ultimaaaa") = char NOVO
///   - ``tools/master_reference.json`` id=63 (85B, "Maguinh") = char existente
///
/// :: 
///
///     +00 u32 netid LE
///     +04 u16 level       <- eco do 1o u16 do C->S id=9
///     +06 u16 unk18       <- eco do 2o u16 do C->S id=9 (NAO e a classe!)
///     +08 16B aparencia   (char novo: 08 + 15 zeros)
///     +18 u32 0x00000800
///     +1c u8  0
///     +1d 11B  [0]=0, [1]=promocao (0 char novo / 2 em Maguinh), resto 0
///     +28 u8  0
///     +29 u8  0
///     +2a u8  name_len
///     +2b nome ASCII
///     magic 6B depois do nome: u16 + u8 + 00 + u8 + 08
///          char novo `01 00 03 00 00 08` / Maguinh `09 00 03 00 01 08`
///          (os dois u8 ecoam os u8 do id=9: 03 e 00 na captura de criacao)
///     17 zeros
///     data 6x u16 LE (ano, mes, dia, hora, min, seg)
///
/// Total = **78 + name_len**.
///
/// CLASSE: o campo +06 NAO e a classe — ele ecoa o 2o u16 do id=9, que vale
/// 1 em TODAS as 11 capturas de classe (paladino..templario) enquanto a
/// classe real esta em ``magic[2]`` (= u8_1 do id=9) e no ``u16@24`` do id=8,
/// decodido como ``(grupo << 8) | classe``.
///
/// Port fiel de wsserver/core/chars.py.
/// </summary>
public static class CharRecord
{
    // ---- defaults do char da referencia (Maguinh, id=63) -----------------
    // Usados quando o banco ainda nao gravou o campo (rows antigas),
    // preservando o match byte a byte com a referencia oficial.
    public static readonly byte[] DefaultAppearance = Convert.FromHexString("08d753fba2e454fca20000fda2fea200");
    public static readonly byte[] DefaultMagic = Convert.FromHexString("090003000108");
    public const byte DefaultPromotion = 2;
    public const int DefaultLevel = 0x19;      // 25
    public const int DefaultClass = 0x0002;    // 2

    // ---- valores de um char recem-criado (id=6 oficial) ------------------
    public static readonly byte[] NewAppearance = new byte[] { 0x08 }.Concat(new byte[15]).ToArray(); // 16B, so o primeiro byte e 08
    public const byte NewPromotion = 0;

    /// <summary>
    /// magic de um char novo (6B).
    ///
    /// Oficial: id=9 = ``01 00 06 00 03 00 09 <nome>`` -> id=6 magic
    /// ``01 00 03 00 00 08``, ou seja ``u16(level) + u8(id9[4]) + 00 +
    /// u8(id9[5]) + 08``.
    /// </summary>
    public static byte[] NewCharMagic(int level, int u8_1, int u8_2)
    {
        var result = new byte[6];
        BinaryPrimitives.WriteUInt16LittleEndian(result, (ushort)level);
        result[2] = (byte)u8_1;
        result[3] = 0x00;
        result[4] = (byte)u8_2;
        result[5] = 0x08;
        return result;
    }

    /// <summary>
    /// Monta o record de 78 + name_len bytes (§id=6 / §id=63).
    ///
    /// ``unk18`` = o 2o u16 do C->S id=9 (ecoado em +06); NAO e a classe —
    /// a classe vai dentro de ``magic`` (magic[2]).
    ///
    /// ``appearance``/``magic``/``promotion`` default para o da referencia
    /// quando None (rows antigas do banco sem essas colunas).
    /// </summary>
    public static byte[] BuildCharRecord(
        uint netid, string name, int level, int unk18,
        int year, int month, int day, int hour, int minute, int second,
        byte[]? appearance = null, byte[]? magic = null, int? promotion = null)
    {
        appearance ??= DefaultAppearance;
        magic ??= DefaultMagic;
        promotion ??= DefaultPromotion;

        var nameBytes = System.Text.Encoding.ASCII.GetBytes(name);
        int nameLen = nameBytes.Length;
        if (nameLen > 255)
        {
            nameBytes = nameBytes[..255];
            nameLen = 255;
        }

        var rec = new byte[78 + nameLen];
        int o = 0;

        BinaryPrimitives.WriteUInt32LittleEndian(rec.AsSpan(o), netid); o += 4;          // +00 netid
        BinaryPrimitives.WriteUInt16LittleEndian(rec.AsSpan(o), (ushort)level); o += 2;   // +04 level
        BinaryPrimitives.WriteUInt16LittleEndian(rec.AsSpan(o), (ushort)unk18); o += 2;    // +06 eco do u16_2 do id=9
        appearance[..16].CopyTo(rec, o); o += 16;                                        // +08 16B aparencia
        BinaryPrimitives.WriteUInt32LittleEndian(rec.AsSpan(o), 0x00000800); o += 4;      // +18
        rec[o++] = 0x00;                                                                 // +1c
        rec[o++] = 0x00; rec[o++] = (byte)promotion.Value;                               // +1d [0]=0, [1]=promocao
        for (int i = 0; i < 9; i++) rec[o++] = 0x00;                                     // resto 0 (9B)
        rec[o++] = 0x00; rec[o++] = 0x00;                                                // +28, +29
        rec[o++] = (byte)nameLen;                                                        // +2a
        nameBytes.CopyTo(rec, o); o += nameLen;                                          // +2b nome
        magic[..6].CopyTo(rec, o); o += 6;                                               // magic 6B
        for (int i = 0; i < 17; i++) rec[o++] = 0x00;                                    // 17 zeros
        BinaryPrimitives.WriteUInt16LittleEndian(rec.AsSpan(o), (ushort)year); o += 2;    // ano
        BinaryPrimitives.WriteUInt16LittleEndian(rec.AsSpan(o), (ushort)month); o += 2;   // mes
        BinaryPrimitives.WriteUInt16LittleEndian(rec.AsSpan(o), (ushort)day); o += 2;     // dia
        BinaryPrimitives.WriteUInt16LittleEndian(rec.AsSpan(o), (ushort)hour); o += 2;    // hora
        BinaryPrimitives.WriteUInt16LittleEndian(rec.AsSpan(o), (ushort)minute); o += 2;  // min
        BinaryPrimitives.WriteUInt16LittleEndian(rec.AsSpan(o), (ushort)second); o += 2;  // seg

        if (o != rec.Length)
            throw new InvalidOperationException($"char record = {o}B, esperado {rec.Length} (name_len={nameLen})");

        return rec;
    }
}