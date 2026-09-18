using System.Collections.Concurrent;

namespace Warspear.GameServer.Core;

public static class HeroNames
{
    private static readonly ConcurrentDictionary<uint, string> _names = new();
    private static bool _loaded;
    private static readonly object _lock = new();

    public static void Load(string dataDir)
    {
        lock (_lock)
        {
            if (_loaded) return;
            var path = Path.Combine(dataDir, "hero_names.txt");
            if (!File.Exists(path)) { _loaded = true; return; }
            foreach (var raw in File.ReadLines(path))
            {
                var line = raw.Trim();
                if (string.IsNullOrEmpty(line) || line.StartsWith('#')) continue;
                var eq = line.IndexOf('=');
                if (eq < 1 || eq >= line.Length - 1) continue;
                if (uint.TryParse(line[..eq].Replace("0x","").Replace("0X",""), System.Globalization.NumberStyles.HexNumber, null, out var netid))
                    _names[netid] = line[(eq+1)..];
            }
            _loaded = true;
        }
    }

    public static string GetName(uint netid)
    {
        return _names.TryGetValue(netid, out var name) ? name : $"Hero_{netid & 0xFFFF:X4}";
    }

    public static void SetName(uint netid, string name)
    {
        _names[netid] = name;
    }

    public static void Save(string dataDir)
    {
        var path = Path.Combine(dataDir, "hero_names.txt");
        using var sw = new StreamWriter(path);
        sw.WriteLine("# Custom hero names config");
        sw.WriteLine("# Format: netid_hex=name");
        foreach (var kv in _names.OrderBy(x => x.Key))
            sw.WriteLine($"{kv.Key:X8}={kv.Value}");
    }
}
