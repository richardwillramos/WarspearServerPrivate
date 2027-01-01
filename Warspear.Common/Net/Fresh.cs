using System.Buffers.Binary;
using Warspear.Common.Protocol;

namespace Warspear.Common.Net;

/// <summary>
/// Bootstrap hibrido: mundo do template + estado do heroi oficial.
///
/// O ``data/bootstrap_login.bin`` (heroi Ligerinhu, template 226 Seeker)
/// carrega o MUNDO correto (entidades id=26/29/43/69/412, mapa id=401) que
/// bate com ``_init_entities_from_bootstrap``. Mas o estado do HEROI nele e
/// de um veterano Seeker — frames de classe/progressao (talents id=24,
/// bag id=32, HP id=100/602, spells id=446/332 etc.) nao batem com um char
/// novo de qualquer classe, e e la que o reader do cliente estoura
/// (``CompressedPackets read error 5``).
///
/// Aqui o stream e remontado frame a frame:
///
/// * **MUNDO (KEEP)**: payload do template (netid/nome patchados).
/// * **HEROI (SWAP)**: payload da captura OFICIAL da mesma classe
///   (``data/bootstrap_clsN.bin``), extraido da janela apos o IDENT.
///   ids: 7, 8, 24, 32, 64, 100, 132, 241, 332, 345, 382, 384, 389, 428,
///   446, 469, 471, 537, 548, 591, 602.
/// * **VETERANO (DROP)**: id presente so no template (35, 46, 49, 56, 207,
///   221, 541, 559, ...) — o char novo nao tem.
/// * **id=8** e reconstruido: base oficial + netid/nome/level/class/
///   apparencia/extra do char criado (tail de 41B mapeado, §id=8).
/// * **So no oficial (10, 15, 17)**: por ora ignorados (logado) — o fluxo
///   atual do login ja alcancava o mundo sem eles.
///
/// Referencias: logs/run_diff.txt (tpl x oficial), logs/dump_swap_pids.txt.
///
/// Port fiel de wsserver/net/fresh.py.
/// </summary>
public static class Fresh
{
    // ------------------------------------------------------------------
    // Bootstraps oficiais POR CLASSE
    // ------------------------------------------------------------------
    //   CAPTURADOS (tutorial completo no oficial): 1,2,3,4,5,7,8,9,13,15,17,19
    //   SINTETIZADOS (sem captura): 6,10,11,12,14,16,18,20 — clonam um
    //   capturado completo e so trocam o frame id=382 (lista de skills) pela
    //   lista correta da classe (fonte: nomes do usuario + strings_en.dat).
    //   Receita em tools/synth_boot.py; cls6 antigo (rotulado errado,
    //   continha dados de Mago) guardado em tests/bootstrap_cls6_old.bak.
    private static readonly Dictionary<int, string> OfficialByClass = new()
    {
        { 1, "cls1" },   { 2, "cls2" },   { 3, "cls3" },   { 4, "cls4" },
        { 5, "cls5" },   { 6, "cls6" },   { 7, "cls7" },   { 8, "cls8" },
        { 9, "cls9" },   { 10, "cls10" }, { 11, "cls11" }, { 12, "cls12" },
        { 13, "cls13" }, { 14, "cls14" }, { 15, "cls15" }, { 16, "cls16" },
        { 17, "cls17" }, { 18, "cls18" }, { 19, "cls19" }, { 20, "cls20" },
    };
    private const string DefaultOfficial = "cls6"; // Shaman — fresh lvl1 fallback

    // ------------------------------------------------------------------
    // GRUPO da classe (classes.csd, u16@6): o id=8 do heroi carrega
    // ``u16@24 = (grupo << 8) | classe``. Validado byte a byte nos 11
    // captures reais + Ligerinhu (0x010d = g1/13) e Aindishea (0x0414 = g4/20).
    // ------------------------------------------------------------------
    private static readonly Dictionary<int, int> ClassGroup = new();
    static Fresh()
    {
        foreach (var c in new[] { 1, 2, 3, 13, 17 }) ClassGroup[c] = 1;
        foreach (var c in new[] { 4, 5, 6, 14, 18 }) ClassGroup[c] = 2;
        foreach (var c in new[] { 7, 8, 9, 15, 19 }) ClassGroup[c] = 3;
        foreach (var c in new[] { 10, 11, 12, 16, 20 }) ClassGroup[c] = 4;
    }

    public static int ClassWord(int classId)
    {
        int cls = classId & 0xFF;
        return ((ClassGroup.GetValueOrDefault(cls, 1) << 8) | cls);
    }

    // ------------------------------------------------------------------
    // Ids de HEROI substituidos pelos oficiais (classe-casados)
    // ------------------------------------------------------------------
    // id=7 NAO swapado (removido 01/01): ele carrega a LISTA de locais da
    // captura oficial (15x "Entering location"), e o ULTIMO define a area
    // ATIVA do client. Captura cls20 terminava na zona 736680 (estrangeira
    // p/ o nosso mundo) -> grade28x28 sem a celula (18,13) -> ASSERT
    // "Cell isn't free: 18:13" serverpacketshandlers.cpp:1186. O id=7 do
    // template (7a6f80, celula27:13) e o correto: mesma zona dos spawns e
    // o _find_spawn do server le exatamente ele.
    //
    // id=24 (talents/tree list) e id=382 (spell/talent ids) SAO swapados
    // JUNTOS da captura oficial da mesma classe. Ambos devem vir da mesma
    // fonte (ambos oficial ou ambos template) para evitar "Tree (N) not
    // found" e read error 5. Quando nao ha captura oficial da classe,
    // OfficialPath faz fallback p/ cls6 e ambos vêm de cls6 (consistente).
    private static readonly HashSet<int> SwapPids = new()
    {
        8,    // record do heroi (reconstruido, ver abaixo)
        24,   // talents/tree list (u16 ids por classe)
        32,   // bag (10 slots do char novo)
        64,   // estado/progressao do heroi (264B)
        100,  // HP atual/max do heroi
        132,  // mapas conhecidos (fresh = 16)
        241,  // heroi state (33B x 96B)
        332,  // heroi state (504B x 104B)
        345,  // quest states (28 x 18/20 frames)
        382,  // spell/talent ids (deve bater com id=24 da mesma fonte)
        384,  // heroi state
        389,  // heroi state
        428,  // heroi frame (10 x 1)
        446,  // heroi state grande (1380B x 72B)
        469,  // heroi state (class-spec)
        471,  // heroi state (class-spec em +294)
        537,  // 14 frames de slot do heroi
        548,  // heroi state grande
        591,  // heroi state (22B)
        602,  // HP/regen do heroi
    };

    // Frames do TEMPLATE que o dump oficial novo passou a conter, saindo do
    // drop calculado (t_pids - o_pids) e sendo enviados ao client. Com eles
    // o bootstrap salta de 24KB para 55KB e o client 13.7.2 morre logo apos
    // "Hero selected" (ASSERT skillsdata.cpp:44). Sao frames de veterano do
    // template — o char novo nao os tem.
    private static readonly HashSet<int> DropAlways = new() { 203, 206, 512, 533, 559 };

    // Identidades antigas (template + capturas oficiais) -> nova.
    // As capturas re-feitas em 30/12 (tutorial das 20 classes) sao todas do
    // char "Seekum" — netids 7298691..7299114 — e NAO estavam nesta lista:
    // os frames SWAP 32/64/100/428/537 eram enviados com o netid do capture
    // enquanto o id=8 levava o netid real do char -> o client 13.7.2 morria
    // no ASSERT skillsdata.cpp:44 (GetSkillDescriptorById) apos "Hero
    // selected" (crash 31/12 22:38-23:21). Corrigido adicionando os 11
    // netids + o nome Seekum.
    private static readonly int[] SeekumNetIds = {
        7298691, 7298724, 7299054, 7299062, 7299070, 7299079,
        7299084, 7299094, 7299097, 7299104, 7299114
    };
    private static readonly int[] OldNetIds;
    private static readonly byte[][] OldNames;

    static Fresh()
    {
        var list = new List<int> { Identity.TEMPLATE_NETID, 7277343, 7277054, 7277341, 7224805 };
        list.AddRange(SeekumNetIds);
        OldNetIds = list.ToArray();

        OldNames = new[]
        {
            Identity.TEMPLATE_NAME,
            "Ricom"u8.ToArray(),
            "Ultimaaaa"u8.ToArray(),
            "Nafinha"u8.ToArray(),
            "Aindishea"u8.ToArray(),
            "Seekum"u8.ToArray()
        };
    }

    private static string OfficialPath(int classId)
    {
        var baseDir = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "data");
        baseDir = Path.GetFullPath(baseDir);
        var tag = OfficialByClass.GetValueOrDefault(classId, DefaultOfficial);
        var p = Path.Combine(baseDir, $"bootstrap_{tag}.bin");
        if (!File.Exists(p))
            p = Path.Combine(baseDir, $"bootstrap_{DefaultOfficial}.bin");
        return p;
    }

    // ------------------------------------------------------------------
    // reconstrucao do id=8
    // ------------------------------------------------------------------
    /// <summary>
    /// `[u8 len][nome][41B tail]` — tail (§id=8):
    ///
    /// ``[u32 netid][u32 0][u32 0][u32 template][u16 level][u16 unk18]
    /// [u16 bag][u16 400][u16 (grupo<<8)|classe][u16 extra][13B estado]``
    ///
    /// * ``unk18`` = o 2o u16 do id=9. ** NAO e a classe ** — vale 1 em
    ///   todas as capturas de classe; ecoado no +06 do char record.
    ///   (fresh=1, Ligerinhu=31, Ultimaaaa=6, Nafinha=7, Chadzera=4.)
    /// * ``u16@24`` = ``(grupo << 8) | classe`` (ver ``ClassWord``).
    ///   O ``256 + apparencia`` antigo so acertava as classes do grupo 1;
    ///   para o Ceifeiro (g4) mandava 0x0114 (grupo 1) — classe errada no
    ///   client. ``apparencia`` fica so por compatibilidade da assinatura.
    ///
    /// Base = record OFICIAL (flags/estado fresh); campos do char vem da
    /// conta. template=0 (char novo; o client resolve o modelo pela classe).
    /// </summary>
    public static byte[] RebuildId8(byte[] payload, uint netid, string name,
                                    int level, int classId, int apparencia,
                                    int extra, int unk18 = 1)
    {
        if (payload.Length < 2)
            return payload;

        int nlen = payload[0];
        if (1 + nlen > payload.Length)
            return payload;

        var tail = payload.AsSpan(1 + nlen);
        if (tail.Length != 41)
            return payload; // sem reconstruir

        var nm = System.Text.Encoding.ASCII.GetBytes(name)[..Math.Min(16, name.Length)];
        var tb = tail.ToArray();

        BinaryPrimitives.WriteUInt32LittleEndian(tb.AsSpan(0), netid);
        // +4..+11 (dois u32 zero) ja sao do fresh
        BinaryPrimitives.WriteUInt32LittleEndian(tb.AsSpan(12), 0); // template=0
        BinaryPrimitives.WriteUInt16LittleEndian(tb.AsSpan(16), (ushort)level);
        BinaryPrimitives.WriteUInt16LittleEndian(tb.AsSpan(18), (ushort)unk18);
        // +20..+21 bag (fresh = 10) e +22..+23 (400) mantem o oficial
        BinaryPrimitives.WriteUInt16LittleEndian(tb.AsSpan(24), (ushort)ClassWord(classId));
        BinaryPrimitives.WriteUInt16LittleEndian(tb.AsSpan(26), (ushort)extra);
        // +28..+40 (flags/estado) mantem o oficial

        var result = new byte[1 + nm.Length + tb.Length];
        result[0] = (byte)nm.Length;
        nm.CopyTo(result, 1);
        tb.CopyTo(result, 1 + nm.Length);
        return result;
    }

    // ------------------------------------------------------------------
    // patch de identidade (netid LE + decimal + nome)
    // ------------------------------------------------------------------
    private static byte[] SubIdent(byte[] payload, byte[] newLe, byte[] newDec, byte[] newName)
    {
        foreach (var old in OldNetIds)
        {
            var oldLe = BitConverter.GetBytes(old);
            payload = ReplaceAll(payload, oldLe, newLe);
            var oldD = System.Text.Encoding.ASCII.GetBytes(old.ToString());
            payload = ReplaceAll(payload, oldD, newDec);
        }
        foreach (var oldNm in OldNames)
        {
            payload = ReplaceAll(payload, oldNm, newName);
        }
        return payload;
    }

    private static byte[] PatchFrame(int pid, byte[] payload, byte[] newLe, byte[] newDec, byte[] newName)
    {
        if (pid == 541 && payload.Length >= 5)
        {
            // [u32 netid][varint vlen][XML] — o decimal novo muda o vlen
            try
            {
                var (vlen, vi) = Wire.ReadVarint(payload, 4);
                var xml = payload[vi..(vi + vlen)];
                xml = SubIdent(xml, newLe, newDec, newName);
                var result = new List<byte>();
                result.AddRange(newLe);
                result.AddRange(Wire.WriteVarint(xml.Length));
                result.AddRange(xml);
                result.AddRange(payload[(vi + vlen)..]);
                return result.ToArray();
            }
            catch { }
        }
        return SubIdent(payload, newLe, newDec, newName);
    }

    // ------------------------------------------------------------------
    // flatten / merge / serialize
    // ------------------------------------------------------------------
    private static List<(int pid, byte[] payload)> Flatten(List<(int pid, byte[] payload)> frames)
    {
        var outList = new List<(int, byte[])>();
        foreach (var (pid, pay) in frames)
        {
            if (pid == 492)
            {
                try
                {
                    var inner = Wire.ParseFrames(Wire.Unpack492(pay));
                    outList.AddRange(Flatten(inner));
                }
                catch { }
            }
            else
            {
                outList.Add((pid, pay));
            }
        }
        return outList;
    }

    private static List<object> Merge(List<(int pid, byte[] payload)> tFrames,
                                      Dictionary<int, List<byte[]>> oq,
                                      HashSet<int> done,
                                      HashSet<int> drop,
                                      Dictionary<string, object> charInfo)
    {
        var outList = new List<object>();
        foreach (var (pid, pay) in tFrames)
        {
            if (pid == 492)
            {
                try
                {
                    var sub = Wire.ParseFrames(Wire.Unpack492(pay));
                    outList.Add((492, Merge(sub, oq, done, drop, charInfo)));
                    continue;
                }
                catch
                {
                    outList.Add((492, pay));
                    continue;
                }
            }

            if (drop.Contains(pid))
                continue;

            if (SwapPids.Contains(pid))
            {
                if (done.Contains(pid))
                    continue;
                done.Add(pid);

                var official = oq.GetValueOrDefault(pid);
                if (official == null)
                {
                    outList.Add((pid, pay));
                    continue;
                }

                foreach (var opay in official)
                {
                    if (pid == 8)
                    {
                        outList.Add((8, RebuildId8(opay,
                            (uint)charInfo["netid"],
                            (string)charInfo["name"],
                            (int)charInfo["level"],
                            (int)charInfo["class_id"],
                            (int)charInfo["apparencia"],
                            (int)charInfo["extra"],
                            (int)charInfo["unk18"])));
                    }
                    else
                    {
                        outList.Add((pid, opay));
                    }
                }
                continue;
            }

            outList.Add((pid, pay));
        }
        return outList;
    }

    private static List<object> WalkPatch(List<object> items,
                                          byte[] newLe, byte[] newDec, byte[] newName)
    {
        var outList = new List<object>();
        foreach (var item in items)
        {
            if (item is (int pid, List<object> inner))
            {
                outList.Add((pid, WalkPatch(inner, newLe, newDec, newName)));
            }
            else if (item is (int pid, byte[] pay))
            {
                outList.Add((pid, PatchFrame(pid, pay, newLe, newDec, newName)));
            }
        }
        return outList;
    }

    private static List<object> PatchMobFlags(List<object> items, uint playerNetId)
    {
        var outList = new List<object>();
        foreach (var item in items)
        {
            if (item is (int pid, List<object> inner) && pid == 492)
            {
                outList.Add((492, PatchMobFlags(inner, playerNetId)));
                continue;
            }

            if (item is (int pid, byte[] pay) && pid == 29 && pay.Length >= 5)
            {
                byte flag = pay[0];
                uint eid = BinaryPrimitives.ReadUInt32LittleEndian(pay.AsSpan(1));
                if (flag == 0xA0 && eid != playerNetId)
                {
                    var newPay = new byte[pay.Length];
                    newPay[0] = 0x20;
                    pay.AsSpan(1).CopyTo(newPay.AsSpan(1));
                    outList.Add((29, newPay));
                    continue;
                }
            }
            outList.Add(item);
        }
        return outList;
    }

    private static byte[] Serialize(List<object> items)
    {
        var outBuf = new List<byte>();
        foreach (var item in items)
        {
            if (item is (int pid, List<object> inner))
            {
                var serialized = Serialize(inner);
                if (serialized.Length == 0)
                {
                    // Blob 492 sem frames internos: o client 13.7.0 recusa
                    // ulen=0 com "Decompress: bad size!" e cai.
                    continue;
                }
                outBuf.AddRange(Wire.Frame(492, Wire.Pack492(serialized)));
            }
            else if (item is (int pid, byte[] pay))
            {
                outBuf.AddRange(Wire.Frame(pid, pay));
            }
        }
        return outBuf.ToArray();
    }

    // ------------------------------------------------------------------
    // Sonda de diagnostico do id=24 (27/12)
    // ------------------------------------------------------------------
    // O client 13.7.0 para com "CompressedPackets read error 5" exatamente no
    // fim do payload do id=24 (tanto o oficial 163B quanto o template 253B),
    // ou seja: o handler le MAIS do que o frame contem. WS_ID24 permite
    // testar variantes sem recompilar nada:
    //   WS_ID24=zero     -> payload vira [00] (count=0)
    //   WS_ID24=drop     -> frame id=24 removido do stream
    //   WS_ID24=pad:N    -> N bytes de zeros anexados ao payload original
    private static List<object> ProbeWalk(List<object> items, string mode)
    {
        var outList = new List<object>();
        foreach (var item in items)
        {
            if (item is (int pid, List<object> inner) && pid == 492)
            {
                outList.Add((492, ProbeWalk(inner, mode)));
            }
            else if (item is (int pid, byte[]) && pid == 24)
            {
                if (mode == "drop")
                    continue;
                if (mode == "zero")
                    outList.Add((24, new byte[] { 0 }));
                else if (mode.StartsWith("pad:"))
                {
                    int n = int.Parse(mode[4..]);
                    var pay = (byte[])item.GetType().GetProperty("Item2")!.GetValue(item)!;
                    var padded = new byte[pay.Length + n];
                    pay.CopyTo(padded, 0);
                    outList.Add((24, padded));
                }
                else
                {
                    outList.Add(item);
                }
            }
            else
            {
                outList.Add(item);
            }
        }
        return outList;
    }

    // ------------------------------------------------------------------
    // API publica
    // ------------------------------------------------------------------
    /// <summary>
    /// Devolve o bootstrap hibrido para o char dado.
    ///
    /// ``template`` = data/bootstrap_login.bin (mundo),
    /// ``official`` = data/bootstrap_clsN.bin (heroi da classe).
    /// </summary>
    public static byte[] BuildFreshBootstrap(byte[] template, byte[] official,
                                             uint netid, string name, int level,
                                             int classId, int apparencia, int extra,
                                             int unk18 = 1)
    {
        var tOuter = Wire.ParseFrames(template);
        var oOuter = Wire.ParseFrames(official);
        var tInner = Flatten(tOuter);
        var oInner = Flatten(oOuter);

        var tPids = new HashSet<int>(tInner.Select(x => x.pid));
        var oPids = new HashSet<int>(oInner.Select(x => x.pid));

        var drop = new HashSet<int>(tPids);
        drop.ExceptWith(oPids);
        drop.UnionWith(DropAlways);

        var oq = new Dictionary<int, List<byte[]>>();
        foreach (var (p, pay) in oInner)
        {
            if (!oq.ContainsKey(p)) oq[p] = new List<byte[]>();
            oq[p].Add(pay);
        }

        var charInfo = new Dictionary<string, object>
        {
            ["netid"] = netid,
            ["name"] = name,
            ["level"] = level,
            ["class_id"] = classId,
            ["apparencia"] = apparencia,
            ["extra"] = extra,
            ["unk18"] = unk18
        };

        var done = new HashSet<int>();
        var merged = new List<object>();

        foreach (var (pid, pay) in tOuter)
        {
            if (pid == 492)
            {
                try
                {
                    var sub = Wire.ParseFrames(Wire.Unpack492(pay));
                    merged.Add((492, Merge(sub, oq, done, drop, charInfo)));
                }
                catch
                {
                    merged.Add((492, pay));
                }
            }
            else
            {
                merged.Add((pid, pay));
            }
        }

        var newLe = BitConverter.GetBytes(netid);
        var newDec = System.Text.Encoding.ASCII.GetBytes(netid.ToString());
        var newName = System.Text.Encoding.ASCII.GetBytes(name)[..Math.Min(16, name.Length)];

        var patched = WalkPatch(merged, newLe, newDec, newName);

        // Sonda WS_ID24 (ver ProbeWalk). PADRAO = "drop": sem o drop o
        // client (13.7.0 E 13.7.2) morre com "CompressedPackets read error 5"
        // no fim do payload do id=24 — o handler le mais do que o frame contem.
        var probe = Environment.GetEnvironmentVariable("WS_ID24")?.Trim() ?? "drop";
        if (!string.IsNullOrEmpty(probe))
        {
            patched = ProbeWalk(patched, probe);
        }

        // Patch flag id=29: 0xa0 (aggro, nao clicavel) -> 0x20 (inert, clicavel)
        // para que mobs possam ser selecionadas com id=12 / skill=0.
        patched = PatchMobFlags(patched, netid);

        var data = Serialize(patched);

        // Mesma correcao de nodes do caminho antigo (Identity.FixTalentFrames):
        // sem ela o client loga "Talent (883|882|889) not found in tree (42)" e
        // morre com AV em SetTalents.
        data = Identity.FixTalentFrames(data);

        return data;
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
}