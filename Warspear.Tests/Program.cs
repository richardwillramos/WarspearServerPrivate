using System.Security.Cryptography;
using System.Text.Json;
using Warspear.Common.Protocol;

namespace Warspear.Tests;

/// <summary>
/// Validação do codec (Fase 1 da migração): o Wire.cs do C# precisa ler o
/// bootstrap REAL exatamente como o wire.py do Python.
/// Fonte da verdade: wire_ref.json gerado por dump_wire_ref.py (Python).
/// </summary>
public static class Program
{
    private static int _failures;

    public static int Main()
    {
        var refPath = Path.Combine(Path.GetTempPath(), "opencode", "wire_ref.json");
        var binPath = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..",
                                   "data", "bootstrap_login.bin");
        binPath = Path.GetFullPath(binPath);
        if (!File.Exists(binPath))
            binPath = @"F:\WS\WarspearServer\data\bootstrap_login.bin";

        Console.WriteLine($"ref : {refPath}");
        Console.WriteLine($"bin : {binPath}");

        TestVarints();

        var refDoc = JsonDocument.Parse(File.ReadAllText(refPath)).RootElement;
        var data = File.ReadAllBytes(binPath);
        Check("file_size", refDoc.GetProperty("file_size").GetInt32(), data.Length);

        // ---- parse top-level (Wire.ParseFrames) ----
        var expectedTop = refDoc.GetProperty("frames").EnumerateArray().ToList();
        var actualTop = Wire.ParseFrames(data);
        Check("top-level frame count", expectedTop.Count, actualTop.Count);

        var rawExpected = new List<byte[]>();
        for (int i = 0; i < Math.Min(expectedTop.Count, actualTop.Count); i++)
        {
            var exp = expectedTop[i];
            var act = actualTop[i];
            int expPid = exp.GetProperty("pid").GetInt32();
            int expSize = exp.GetProperty("size").GetInt32();
            string expMd5 = exp.GetProperty("md5").GetString()!;
            Check($"top[{i}] pid", expPid, act.pid);
            Check($"top[{i}] size", expSize, act.payload.Length);
            Check($"top[{i}] md5", expMd5, Md5(act.payload));

            // frame bruto esperado = varint(pid)+varint(size)+payload
            rawExpected.Add(Wire.Frame(act.pid, act.payload));

            // ---- id=492: descompacta e compara os internos ----
            if (expPid == 492 && exp.TryGetProperty("inner", out var expInner))
            {
                byte[] inner;
                try
                {
                    inner = Wire.Unpack492(act.payload);
                }
                catch (Exception ex)
                {
                    Fail($"top[{i}] Unpack492: {ex.Message}");
                    continue;
                }
                Check($"top[{i}] inner_len", exp.GetProperty("inner_len").GetInt32(), inner.Length);
                var actInner = Wire.ParseFrames(inner);
                var expList = expInner.EnumerateArray().ToList();
                Check($"top[{i}] inner count", expList.Count, actInner.Count);
                for (int k = 0; k < Math.Min(expList.Count, actInner.Count); k++)
                {
                    var e = expList[k];
                    if (e.GetProperty("pid").GetInt32() != actInner[k].pid)
                        Fail($"top[{i}].inner[{k}] pid {e.GetProperty("pid").GetInt32()} != {actInner[k].pid}");
                    if (e.GetProperty("size").GetInt32() != actInner[k].payload.Length)
                        Fail($"top[{i}].inner[{k}] size {e.GetProperty("size").GetInt32()} != {actInner[k].payload.Length}");
                    if (e.GetProperty("md5").GetString() != Md5(actInner[k].payload))
                        Fail($"top[{i}].inner[{k}] md5 difere");
                }

                // ---- round-trip Pack492 ----
                var repacked = Wire.Pack492(inner);
                var back = Wire.Unpack492(repacked);
                if (!back.AsSpan().SequenceEqual(inner))
                    Fail($"top[{i}] Pack492->Unpack492 roundtrip difere");

                // grava um 492 re-empacotado pelo C# p/ cross-check no Python
                File.WriteAllBytes(Path.Combine(Path.GetTempPath(), "opencode", "cs_pack492.bin"), repacked);
            }
        }

        // ---- FrameSplitter: relê o arquivo em pedaços irregulares ----
        var splitter = new FrameSplitter();
        var got = new List<byte[]>();
        int[] chunks = { 1, 3, 7, 2, 13, 64, 5, 300 };
        int pos = 0, ci = 0;
        while (pos < data.Length)
        {
            int n = Math.Min(chunks[ci++ % chunks.Length], data.Length - pos);
            got.AddRange(splitter.Feed(data.AsSpan(pos, n)));
            pos += n;
        }
        Check("splitter frame count", rawExpected.Count, got.Count);
        for (int i = 0; i < Math.Min(rawExpected.Count, got.Count); i++)
        {
            if (!rawExpected[i].AsSpan().SequenceEqual(got[i]))
                Fail($"splitter frame[{i}] bytes difere do esperado");
        }

        Console.WriteLine(_failures == 0
            ? "PASS: codec (Wire/FrameSplitter) identico ao Python"
            : $"FAIL: {_failures} discrepancia(s)");
        return _failures == 0 ? 0 : 1;
    }

    private static void TestVarints()
    {
        foreach (uint v in new uint[] { 0, 1, 127, 128, 300, 16383, 16384,
                                        2097151, 2097152, int.MaxValue, uint.MaxValue })
        {
            var enc = Wire.WriteVarint(v);
            var (dec, next) = Wire.ReadVarint(enc, 0);
            if ((uint)dec != v || next != enc.Length)
                Fail($"varint roundtrip {v} -> {dec} (next={next}, len={enc.Length})");
        }
        // regressão: bytes conhecidos do protocolo
        Check("varint 7 = 07", "07", Convert.ToHexString(Wire.WriteVarint(7)).ToLower());
        Check("varint 492 = ec03", "ec03", Convert.ToHexString(Wire.WriteVarint(492)).ToLower());
        Check("varint 300 = ac02", "ac02", Convert.ToHexString(Wire.WriteVarint(300)).ToLower());
    }

    private static string Md5(byte[] data) =>
        Convert.ToHexString(MD5.HashData(data)).ToLowerInvariant();

    private static void Check<T>(string what, T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            Fail($"{what}: esperado {expected}, obtido {actual}");
    }

    private static void Fail(string msg)
    {
        _failures++;
        Console.WriteLine($"  FAIL {msg}");
    }
}
