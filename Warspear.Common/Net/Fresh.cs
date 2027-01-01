using System.Buffers.Binary;
using System.Collections.Generic;
using Warspear.Common.Protocol;

namespace Warspear.Common.Net;

/// <summary>
/// Bootstrap hibrido: mundo do template + estado do heroi oficial.
///
/// Port fiel de wsserver/net/fresh.py — reescrito para C# idiomatico.
/// </summary>
public static class Fresh
{
    // ------------------------------------------------------------------
    // Bootstraps oficiais POR CLASSE
    // ------------------------------------------------------------------
    private static readonly Dictionary<int, string> OfficialByClass = new()
    {
        { 1, "cls1" },   { 2, "cls2" },   { 3, "cls3" },   { 4, "cls4" },
        { 5, "cls5" },   { 6, "cls6" },   { 7, "cls7" },   { 8, "cls8" },
        { 9, "cls9" },   { 10, "cls10" }, { 11, "cls11" }, { 12, "cls12" },
        { 13, "cls13" }, { 14, "cls14" }, { 15, "cls15" }, { 16, "cls16" },
        { 17, "cls17" }, { 18, "cls18" }, { 19, "cls19" }, { 20, "cls20" },
    };
    private const string DefaultOfficial = "cls6";

    // GRUPO da classe: u16@24 = (grupo << 8) | classe
    private static readonly Dictionary<int, int> ClassGroup = new();
    private static readonly HashSet<int> SwapPids = new();
    private static readonly HashSet<int> DropAlways = new();
    private static readonly int[] SeekumNetIds;
    private static readonly int[] OldNetIds;
    private static readonly byte[][] OldNames;

    static Fresh()
    {
        foreach (var c in new[] { 1, 2, 3, 13, 17 }) ClassGroup[c] = 1;
        foreach (var c in new[] { 4, 5, 6, 14, 18 }) ClassGroup[c] = 2;
        foreach (var c in new[] { 7, 8, 9, 15, 19 }) ClassGroup[c] = 3;
        foreach (var c in new[] { 10, 11, 12, 16, 20 }) ClassGroup[c] = 4;

        SwapPids.UnionWith(new[] {
            8, 24, 32, 64, 100, 132, 241, 332, 345, 382, 384, 389,
            428, 446, 469, 471, 537, 548, 591, 602
        });

        DropAlways.UnionWith(new[] { 203, 206, 512, 533, 559 });

        SeekumNetIds = new[] {
            7298691, 7298724, 7299054, 7299062, 7299070, 7299079,
            7299084, 7299094, 7299097, 7299104, 7299114
        };

        var list = new List<int> { (int)Identity.TEMPLATE_NETID, 7277343, 7277054, 7277341, 7224805 };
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

    public static int ClassWord(int classId)
    {
        int cls = classId & 0xFF;
        return ((ClassGroup.GetValueOrDefault(cls, 1) << 8) | cls);
    }

    public static string OfficialPath(int classId)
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
            return payload;

        var nm = System.Text.Encoding.ASCII.GetBytes(name)[..Math.Min(16, name.Length)];
        var tb = tail.ToArray();

        BinaryPrimitives.WriteUInt32LittleEndian(tb.AsSpan(0), netid);
        BinaryPrimitives.WriteUInt32LittleEndian(tb.AsSpan(12), 0); // template=0
        BinaryPrimitives.WriteUInt16LittleEndian(tb.AsSpan(16), (ushort)level);
        BinaryPrimitives.WriteUInt16LittleEndian(tb.AsSpan(18), (ushort)unk18);
        BinaryPrimitives.WriteUInt16LittleEndian(tb.AsSpan(24), (ushort)ClassWord(classId));
        BinaryPrimitives.WriteUInt16LittleEndian(tb.AsSpan(26), (ushort)extra);

        var result = new byte[1 + nm.Length + tb.Length];
        result[0] = (byte)nm.Length;
        nm.CopyTo(result, 1);
        tb.CopyTo(result, 1 + nm.Length);
        return result;
    }

    // ------------------------------------------------------------------
    // patch de identidade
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
            payload = ReplaceAll(payload, oldNm, newName);
        return payload;
    }

    private static byte[] PatchFrame(int pid, byte[] payload, byte[] newLe, byte[] newDec, byte[] newName)
    {
        if (pid == 541 && payload.Length >= 5)
        {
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
    // flatten / merge / serialize (tipos internos)
    // ------------------------------------------------------------------
    private sealed class FrameItem
    {
        public int Pid;
        public byte[]? Payload;
        public List<FrameItem>? Inner;
    }

    private static List<FrameItem> ParseToItems(byte[] data)
    {
        var result = new List<FrameItem>();
        var frames = Wire.ParseFrames(data);
        foreach (var (pid, pay) in frames)
        {
            if (pid == 492)
            {
                try
                {
                    var inner = ParseToItems(Wire.Unpack492(pay));
                    result.Add(new FrameItem { Pid = 492, Inner = inner });
                }
                catch
                {
                    result.Add(new FrameItem { Pid = 492, Payload = pay });
                }
            }
            else
            {
                result.Add(new FrameItem { Pid = pid, Payload = pay });
            }
        }
        return result;
    }

    private static List<FrameItem> FlattenItems(List<FrameItem> items)
    {
        var result = new List<FrameItem>();
        foreach (var item in items)
        {
            if (item.Pid == 492 && item.Inner != null)
                result.AddRange(FlattenItems(item.Inner));
            else
                result.Add(item);
        }
        return result;
    }

    private static List<FrameItem> MergeItems(
        List<FrameItem> tItems,
        Dictionary<int, List<byte[]>> oq,
        HashSet<int> done,
        HashSet<int> drop,
        Dictionary<string, object> charInfo)
    {
        var result = new List<FrameItem>();
        foreach (var item in tItems)
        {
            if (item.Pid == 492 && item.Inner != null)
            {
                result.Add(new FrameItem
                {
                    Pid = 492,
                    Inner = MergeItems(item.Inner, oq, done, drop, charInfo)
                });
                continue;
            }

            if (drop.Contains(item.Pid))
                continue;

            if (SwapPids.Contains(item.Pid))
            {
                if (done.Contains(item.Pid))
                    continue;
                done.Add(item.Pid);

                if (!oq.TryGetValue(item.Pid, out var official) || official == null)
                {
                    result.Add(item);
                    continue;
                }

                foreach (var opay in official)
                {
                    if (item.Pid == 8)
                    {
                        result.Add(new FrameItem
                        {
                            Pid = 8,
                            Payload = RebuildId8(opay,
                                (uint)charInfo["netid"],
                                (string)charInfo["name"],
                                (int)charInfo["level"],
                                (int)charInfo["class_id"],
                                (int)charInfo["apparencia"],
                                (int)charInfo["extra"],
                                (int)charInfo["unk18"])
                        });
                    }
                    else
                    {
                        result.Add(new FrameItem { Pid = item.Pid, Payload = opay });
                    }
                }
                continue;
            }

            result.Add(item);
        }
        return result;
    }

    private static List<FrameItem> WalkPatch(List<FrameItem> items,
                                             byte[] newLe, byte[] newDec, byte[] newName)
    {
        var result = new List<FrameItem>();
        foreach (var item in items)
        {
            if (item.Pid == 492 && item.Inner != null)
            {
                result.Add(new FrameItem
                {
                    Pid = 492,
                    Inner = WalkPatch(item.Inner, newLe, newDec, newName)
                });
            }
            else if (item.Payload != null)
            {
                result.Add(new FrameItem
                {
                    Pid = item.Pid,
                    Payload = PatchFrame(item.Pid, item.Payload, newLe, newDec, newName)
                });
            }
        }
        return result;
    }

    private static List<FrameItem> PatchMobFlags(List<FrameItem> items, uint playerNetId)
    {
        var result = new List<FrameItem>();
        foreach (var item in items)
        {
            if (item.Pid == 492 && item.Inner != null)
            {
                result.Add(new FrameItem
                {
                    Pid = 492,
                    Inner = PatchMobFlags(item.Inner, playerNetId)
                });
                continue;
            }

            if (item.Pid == 29 && item.Payload != null && item.Payload.Length >= 5)
            {
                byte flag = item.Payload[0];
                uint eid = BinaryPrimitives.ReadUInt32LittleEndian(item.Payload.AsSpan(1));
                if (flag == 0xA0 && eid != playerNetId)
                {
                    var newPay = new byte[item.Payload.Length];
                    newPay[0] = 0x20;
                    item.Payload.AsSpan(1).CopyTo(newPay.AsSpan(1));
                    result.Add(new FrameItem { Pid = 29, Payload = newPay });
                    continue;
                }
            }
            result.Add(item);
        }
        return result;
    }

    private static byte[] SerializeItems(List<FrameItem> items)
    {
        var result = new List<byte>();
        foreach (var item in items)
        {
            if (item.Pid == 492 && item.Inner != null)
            {
                var innerBytes = SerializeItems(item.Inner);
                if (innerBytes.Length == 0)
                    continue; // blob vazio -> drop
                result.AddRange(Wire.Frame(492, Wire.Pack492(innerBytes)));
            }
            else if (item.Payload != null)
            {
                result.AddRange(Wire.Frame(item.Pid, item.Payload));
            }
        }
        return result.ToArray();
    }

    // ------------------------------------------------------------------
    // Sonda WS_ID24
    // ------------------------------------------------------------------
    private static List<FrameItem> ProbeWalk(List<FrameItem> items, string mode)
    {
        var result = new List<FrameItem>();
        foreach (var item in items)
        {
            if (item.Pid == 492 && item.Inner != null)
            {
                result.Add(new FrameItem
                {
                    Pid = 492,
                    Inner = ProbeWalk(item.Inner, mode)
                });
            }
            else if (item.Pid == 24 && item.Payload != null)
            {
                if (mode == "drop")
                    continue;
                if (mode == "zero")
                    result.Add(new FrameItem { Pid = 24, Payload = new byte[] { 0 } });
                else if (mode.StartsWith("pad:"))
                {
                    int n = int.Parse(mode[4..]);
                    var padded = new byte[item.Payload.Length + n];
                    item.Payload.CopyTo(padded, 0);
                    result.Add(new FrameItem { Pid = 24, Payload = padded });
                }
                else
                    result.Add(item);
            }
            else
                result.Add(item);
        }
        return result;
    }

    // ------------------------------------------------------------------
    // API publica
    // ------------------------------------------------------------------
    public static byte[] BuildFreshBootstrap(byte[] template, byte[] official,
                                             uint netid, string name, int level,
                                             int classId, int apparencia, int extra,
                                             int unk18 = 1)
    {
        var tItems = ParseToItems(template);
        var oItems = ParseToItems(official);
        var tFlat = FlattenItems(tItems);
        var oFlat = FlattenItems(oItems);

        var tPids = new HashSet<int>(tFlat.Select(x => x.Pid));
        var oPids = new HashSet<int>(oFlat.Select(x => x.Pid));

        var drop = new HashSet<int>(tPids);
        drop.ExceptWith(oPids);
        drop.UnionWith(DropAlways);

        var oq = new Dictionary<int, List<byte[]>>();
        foreach (var item in oFlat)
        {
            if (item.Payload == null) continue;
            if (!oq.TryGetValue(item.Pid, out var list))
                oq[item.Pid] = list = new List<byte[]>();
            list.Add(item.Payload);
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
        var merged = MergeItems(tItems, oq, done, drop, charInfo);

        var newLe = BitConverter.GetBytes(netid);
        var newDec = System.Text.Encoding.ASCII.GetBytes(netid.ToString());
        var newName = System.Text.Encoding.ASCII.GetBytes(name)[..Math.Min(16, name.Length)];

        var patched = WalkPatch(merged, newLe, newDec, newName);

        var probe = Environment.GetEnvironmentVariable("WS_ID24")?.Trim() ?? "drop";
        if (!string.IsNullOrEmpty(probe))
            patched = ProbeWalk(patched, probe);

        patched = PatchMobFlags(patched, netid);

        var data = SerializeItems(patched);
        data = Identity.FixTalentFrames(data);

        return data;
    }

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
                if (src[i + j] != oldVal[j]) { match = false; break; }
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