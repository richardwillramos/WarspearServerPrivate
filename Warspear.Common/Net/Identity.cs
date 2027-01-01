using System.Buffers.Binary;
using Warspear.Common.Protocol;

namespace Warspear.Common.Net;

/// <summary>
/// IDENT (C->S id=10) e patch de bootstrap por conta — Fase 1.
///
/// IDENT (notebook §2.6, 7B): `[u32 netid LE][02][2B lang]`
///   ex: `f9aa6e00 02 7074` -> netid=7252729, lang="pt".
///
/// O bootstrap de template (data/bootstrap_login.bin) foi capturado com o
/// heroi Ligerinhu (netid=7223782, template=226 Seeker): 52 refs de netid LE,
/// 1 decimal no XML do id=541 e 1 nome no id=8 (`[u8 len][nome] + netid + template`).
/// `PatchBootstrap()` substitui tudo pelo netid/nome/template da conta
/// e recompacta os blobs LZ4.
///
/// Port fiel de wsserver/net/identity.py.
/// </summary>
public static class Identity
{
    // Identidade gravada no template (bootstrap_login.bin)
    public const uint TEMPLATE_NETID = 7223782;
    public static readonly byte[] TEMPLATE_NAME = "Ligerinhu"u8.ToArray();
    public const int TEMPLATE_CLASS = 226; // Seeker Ligerinhu

    // ------------------------------------------------------------------
    // Correcao dos "nodes" de talento do id=401 (SetTalents)
    // ------------------------------------------------------------------
    // O bootstrap de template foi capturado contra o servidor oficial, que
    // referenciava os nodes de `talents_tree.csd` de um pak anterior.
    // No warspear.pak atual (build 13.7.0) quatro talentos foram renumerados;
    // os ids antigos 3886/3887/3890 nao existem mais e o 3900 passou
    // a pertencer a outro talento.
    //
    // Sem a correcao o client loga:
    //     Svp::SetTalents: Talent (883|882|889) not found in tree (42)!
    // o handler id=401 insere nos map0x20 com shared_ptr nulo e morre com AV.
    //
    // Fonte: extracao de `talents_tree.csd` (entrada 71881 do pak), secao 0xe75a..0xeb72 = arvore 42.
    private static readonly Dictionary<int, int> TalentNodeFix = new()
    {
        { 883, 4204 },   // node antigo 3886
        { 882, 3900 },   // node antigo 3887
        { 889, 4190 },   // node antigo 3890
        { 884, 4186 },   // node antigo 3900 (hoje pertence ao talento 882)
    };
    private const int TalentRecSize = 33; // record de talento no wire

    // ------------------------------------------------------------------
    // IDENT
    // ------------------------------------------------------------------

    /// <summary>Le o payload do id=10. Devolve (netid, lang).</summary>
    public static (uint netid, string lang) ParseIdent(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < 6)
            throw new ArgumentException($"IDENT curto: {payload.Length}B");

        uint netid = BinaryPrimitives.ReadUInt32LittleEndian(payload);
        string lang = payload.Length >= 7
            ? System.Text.Encoding.ASCII.GetString(payload.Slice(5, 2))
            : "";
        return (netid, lang);
    }

    /// <summary>Monta o payload do id=10 (para testes): [u32 LE][02][lang2B].</summary>
    public static byte[] MakeIdent(uint netid, string lang = "pt")
    {
        var bytes = new byte[7];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, netid);
        bytes[4] = 2;
        var langBytes = System.Text.Encoding.ASCII.GetBytes(lang);
        bytes[5] = langBytes.Length > 0 ? langBytes[0] : (byte)'?';
        bytes[6] = langBytes.Length > 1 ? langBytes[1] : (byte)'?';
        return bytes;
    }

    // ------------------------------------------------------------------
    // patch de identidade (netid LE + decimal + nome)
    // ------------------------------------------------------------------

    /// <summary>Reparseia frames de um stream (interno ou externo) e patcha cada um.</summary>
    private static byte[] PatchStream(byte[] stream, byte[] oldLe, byte[] newLe,
                                      byte[] oldDec, byte[] newDec,
                                      byte[] oldName, byte[] newName,
                                      int oldTemplate = TEMPLATE_CLASS,
                                      int? newTemplate = null)
    {
        var outBuf = new List<byte>();
        var oldTplLe = BitConverter.GetBytes(oldTemplate);
        var newTplLe = newTemplate.HasValue ? BitConverter.GetBytes(newTemplate.Value) : null;

        var frames = Wire.ParseFrames(stream);
        foreach (var (pid, payload) in frames)
        {
            if (pid == 541 && payload.Length >= 5)
            {
                // [u32 netid][varint vlen][XML] — vlen interno muda se o
                // decimal mudar de digitos; recalcula.
                var (vlen, vi) = Wire.ReadVarint(payload, 4);
                var xml = payload[vi..(vi + vlen)];
                xml = ReplaceAll(xml, oldDec, newDec);
                xml = ReplaceAll(xml, oldLe, newLe);
                foreach (var nm in new[] { TEMPLATE_NAME })
                    xml = ReplaceAll(xml, nm, newName);

                var newPayload = new List<byte>();
                newPayload.AddRange(newLe);
                newPayload.AddRange(Wire.WriteVarint(xml.Length));
                newPayload.AddRange(xml);
                newPayload.AddRange(payload[(vi + vlen)..]);
                outBuf.AddRange(Wire.Frame(pid, newPayload.ToArray()));
                continue;
            }

            byte[] p = payload;
            p = ReplaceAll(p, oldLe, newLe);
            p = ReplaceAll(p, oldDec, newDec);

            // Patch template/class se especificado
            if (newTplLe != null)
                p = ReplaceAll(p, oldTplLe, newTplLe);

            // nome no id=8: [u8 len][nome]... — ajusta byte de comprimento
            if (pid == 8)
            {
                var idx = FindBytes(p, oldName);
                if (idx >= 1 && p[idx - 1] == oldName.Length)
                {
                    var nm = new byte[p.Length - oldName.Length + newName.Length];
                    p[..(idx - 1)].CopyTo(nm, 0);
                    nm[idx - 1] = (byte)newName.Length;
                    newName.CopyTo(nm, idx);
                    p[(idx + oldName.Length)..].CopyTo(nm, idx + newName.Length);
                    p = nm;
                }
                else
                {
                    p = ReplaceAll(p, oldName, newName);
                }
            }

            outBuf.AddRange(Wire.Frame(pid, p));
        }
        return outBuf.ToArray();
    }

    // ------------------------------------------------------------------
    // Fix talent nodes (id=401)
    // ------------------------------------------------------------------

    private static byte[] FixTalentNodes(byte[] payload)
    {
        var outBuf = new byte[payload.Length];
        payload.CopyTo(outBuf, 0);
        int n = 0;

        for (int s = 0; s <= payload.Length - TalentRecSize; s++)
        {
            int talent = BinaryPrimitives.ReadInt32LittleEndian(payload.AsSpan(s));
            if (!TalentNodeFix.TryGetValue(talent, out var fix))
                continue;

            // Confirma que `s` e mesmo o inicio de um record de talento
            if (BinaryPrimitives.ReadInt32LittleEndian(payload.AsSpan(s + 4)) != 0)
                continue;
            if (BinaryPrimitives.ReadInt32LittleEndian(payload.AsSpan(s + 8)) > 10) // level
                continue;
            if (BinaryPrimitives.ReadInt32LittleEndian(payload.AsSpan(s + 16)) != 0)
                continue;
            if (payload[s + 24] != 0)
                continue;
            int cost = BinaryPrimitives.ReadInt32LittleEndian(payload.AsSpan(s + 12));
            if (cost <= 0 || cost > 100000)
                continue;

            int node = BinaryPrimitives.ReadInt32LittleEndian(payload.AsSpan(s + 29));
            if (node == fix)
                continue;

            BinaryPrimitives.WriteInt32LittleEndian(outBuf.AsSpan(s + 29), fix);
            n++;
        }
        return n > 0 ? outBuf : payload;
    }

    /// <summary>
    /// Percorre os frames (recursivo nos blobs id=492) e corrige o id=401.
    /// Devolve o proprio `stream` quando nada muda.
    /// </summary>
    public static byte[] FixTalentFrames(byte[] stream)
    {
        var outBuf = new List<byte>();
        bool changed = false;

        var frames = Wire.ParseFrames(stream);
        foreach (var (pid, payload) in frames)
        {
            byte[] newPayload = payload;
            if (pid == 492)
            {
                var inner = Wire.Unpack492(payload);
                var newInner = FixTalentFrames(inner);
                if (!inner.AsSpan().SequenceEqual(newInner))
                {
                    newPayload = Wire.Pack492(newInner);
                    changed = true;
                }
            }
            else if (pid == 401)
            {
                newPayload = FixTalentNodes(payload);
                if (!payload.AsSpan().SequenceEqual(newPayload))
                    changed = true;
            }
            outBuf.AddRange(Wire.Frame(pid, newPayload));
        }
        return changed ? outBuf.ToArray() : stream;
    }

    // ------------------------------------------------------------------
    // API publica
    // ------------------------------------------------------------------

    /// <summary>
    /// Devolve o bootstrap com netid/nome/template da conta patchados.
    ///
    /// Percorre os frames id=492, descompacta (Unpack492), substitui as
    /// refs do heroi do template e recompacta (Pack492). Frames externos
    /// id!=492 tambem sao patchados no payload.
    /// </summary>
    public static byte[] PatchBootstrap(byte[] data, uint netid, string name,
                                        int? templateId = null)
    {
        // Correcao dos nodes de talento vale para TODAS as contas
        data = FixTalentFrames(data);

        var newLe = BitConverter.GetBytes(netid);
        var newDec = System.Text.Encoding.ASCII.GetBytes(netid.ToString());
        var newName = System.Text.Encoding.ASCII.GetBytes(name)[..Math.Min(32, name.Length)];
        var oldLe = BitConverter.GetBytes(TEMPLATE_NETID);
        var oldDec = System.Text.Encoding.ASCII.GetBytes(TEMPLATE_NETID.ToString());

        if (netid == TEMPLATE_NETID && newName.AsSpan().SequenceEqual(TEMPLATE_NAME) && templateId == null)
            return data; // conta do proprio template: nada a mudar

        var outBuf = new List<byte>();
        int n492 = 0;

        var frames = Wire.ParseFrames(data);
        foreach (var (pid, payload) in frames)
        {
            if (pid == 492)
            {
                var inner = Wire.Unpack492(payload);
                var newInner = PatchStream(inner, oldLe, newLe, oldDec, newDec,
                                           TEMPLATE_NAME, newName,
                                           TEMPLATE_CLASS, templateId);
                outBuf.AddRange(Wire.Frame(492, Wire.Pack492(newInner)));
                n492++;
            }
            else
            {
                var p = PatchStream(payload, oldLe, newLe, oldDec, newDec,
                                    TEMPLATE_NAME, newName,
                                    TEMPLATE_CLASS, templateId);
                outBuf.AddRange(p);
            }
        }

        return outBuf.ToArray();
    }

    // ------------------------------------------------------------------
    // helpers
    // ------------------------------------------------------------------

    private static byte[] ReplaceAll(byte[] src, byte[] oldVal, byte[] newVal)
    {
        if (oldVal.Length == 0 || src.Length < oldVal.Length)
            return src;

        var result = new List<byte>(src.Length);
        int i = 0;
        while (i <= src.Length - oldVal.Length)
        {
            bool match = true;
            for (int j = 0; j < oldVal.Length; j++)
            {
                if (src[i + j] != oldVal[j])
                { match = false; break; }
            }
            if (match)
            {
                result.AddRange(newVal);
                i += oldVal.Length;
            }
            else
            {
                result.Add(src[i]);
                i++;
            }
        }
        result.AddRange(src[i..]);
        return result.ToArray();
    }

    private static int FindBytes(byte[] haystack, byte[] needle)
    {
        if (needle.Length == 0 || haystack.Length < needle.Length)
            return -1;
        for (int i = 0; i <= haystack.Length - needle.Length; i++)
        {
            bool match = true;
            for (int j = 0; j < needle.Length; j++)
            {
                if (haystack[i + j] != needle[j])
                { match = false; break; }
            }
            if (match) return i;
        }
        return -1;
    }
}