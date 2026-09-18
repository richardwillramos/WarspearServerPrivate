using Warspear.Common.Database;
using Warspear.Common.Entities;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

public class MobSpawnEntry
{
    public string Name { get; set; } = "";
    public int Level { get; set; } = 1;
    public int Hp { get; set; } = 50;
    public int Attack { get; set; } = 8;
    public int XpReward { get; set; } = 20;
    public int RespawnTime { get; set; } = 30;
    public int Count { get; set; } = 1;
    public int MinX { get; set; } = 0;
    public int MaxX { get; set; } = 0;
    public int MinY { get; set; } = 0;
    public int MaxY { get; set; } = 0;
    public int MapId { get; set; } = 0;
}

public class NPCGenerator
{
    private readonly List<MobSpawnEntry> _entries = new();
    public IReadOnlyList<MobSpawnEntry> Entries => _entries;

    public void LoadFromFile(string path)
    {
        _entries.Clear();
        if (!File.Exists(path)) return;

        var lines = File.ReadAllLines(path);
        MobSpawnEntry? current = null;

        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();

            if (string.IsNullOrEmpty(line) || line.StartsWith("//"))
                continue;

            if (line.StartsWith("#"))
            {
                if (current != null)
                    _entries.Add(current);
                current = new MobSpawnEntry();
                continue;
            }

            if (current == null) continue;

            var colonIdx = line.IndexOf(':');
            if (colonIdx < 0) continue;

            var key = line[..colonIdx].Trim();
            var val = line[(colonIdx + 1)..].Trim();

            switch (key)
            {
                case "Name": current.Name = val; break;
                case "Level": int.TryParse(val, out int lv); current.Level = lv; break;
                case "Hp": case "HP": int.TryParse(val, out int hp); current.Hp = hp; break;
                case "Attack": int.TryParse(val, out int atk); current.Attack = atk; break;
                case "XpReward": int.TryParse(val, out int xp); current.XpReward = xp; break;
                case "RespawnTime": int.TryParse(val, out int rt); current.RespawnTime = rt; break;
                case "Count": int.TryParse(val, out int ct); current.Count = ct; break;
                case "MapId": int.TryParse(val, out int map); current.MapId = map; break;
                case "Area":
                    var parts = val.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length >= 4)
                    {
                        int.TryParse(parts[0], out int ax);
                        int.TryParse(parts[1], out int bx);
                        int.TryParse(parts[2], out int ay);
                        int.TryParse(parts[3], out int by);
                        current.MinX = ax; current.MaxX = bx;
                        current.MinY = ay; current.MaxY = by;
                    }
                    break;
            }
        }

        if (current != null)
            _entries.Add(current);
    }

    public List<Mob> SpawnMobs()
    {
        var mobs = new List<Mob>();
        var rng = new Random();
        uint nextId = 0x10000001;

        foreach (var entry in _entries)
        {
            for (int i = 0; i < entry.Count; i++)
            {
                ushort x = (ushort)rng.Next(
                    Math.Min(entry.MinX, entry.MaxX),
                    Math.Max(entry.MinX, entry.MaxX) + 1);
                ushort y = (ushort)rng.Next(
                    Math.Min(entry.MinY, entry.MaxY),
                    Math.Max(entry.MinY, entry.MaxY) + 1);

                var mob = new Mob(nextId++, entry.Name, x, y,
                    entry.Level, entry.Hp, entry.Attack, entry.XpReward)
                {
                    RespawnTime = entry.RespawnTime
                };
                mobs.Add(mob);
            }
        }

        return mobs;
    }

    public static void DropLoot(Mob mob, uint playerNetId)
    {
        var drops = new List<LootDrop>();
        var rng = new Random();

        // Binary weapon drop (10% chance)
        if (rng.NextDouble() < 0.1)
        {
            drops.Add(new LootDrop
            {
                Type = "weapon",
                ItemId = rng.Next(1000, 9999),
                Quantity = 1,
                DropTime = DateTime.UtcNow
            });
        }

        // Binary armor drop (5% chance)
        if (rng.NextDouble() < 0.05)
        {
            drops.Add(new LootDrop
            {
                Type = "armor",
                ItemId = rng.Next(1000, 9999),
                Quantity = 1,
                DropTime = DateTime.UtcNow
            });
        }

        // Save drops to binary file in npc folder
        var npcDir = Path.Combine(AppContext.BaseDirectory, "Data", "npc");
        Directory.CreateDirectory(npcDir);
        var filePath = Path.Combine(npcDir, $"{mob.NetId}_drops.dat");

        var existingDrops = LoadDrops(filePath);
        existingDrops.AddRange(drops);
        SaveDrops(filePath, existingDrops);
    }

    public static List<LootDrop> LoadDrops(string filePath)
    {
        var drops = new List<LootDrop>();
        if (!File.Exists(filePath)) return drops;

        try
        {
            var json = File.ReadAllText(filePath);
            var saved = System.Text.Json.JsonSerializer.Deserialize<List<LootDrop>>(json);
            if (saved != null) drops = saved;
        }
        catch { /* ignore corrupted files */ }

        return drops;
    }

    public static void SaveDrops(string filePath, List<LootDrop> drops)
    {
        try
        {
            var json = System.Text.Json.JsonSerializer.Serialize(drops);
            File.WriteAllText(filePath, json);
        }
        catch { /* ignore write errors */ }
    }
}

public class LootDrop
{
    public string Type { get; set; } = "";
    public int ItemId { get; set; }
    public int Quantity { get; set; }
    public DateTime DropTime { get; set; }
}
