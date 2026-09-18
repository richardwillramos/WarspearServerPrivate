using Warspear.Common.Entities;

namespace Warspear.Common.Game;

public class GameWorld
{
    public Dictionary<uint, Entity> Entities { get; } = new();
    public Dictionary<uint, Player> Players { get; } = new();
    public Dictionary<uint, Mob> Mobs { get; } = new();
    public Dictionary<uint, NPC> Npcs { get; } = new();
    private uint _nextMobNetId = 0x10000001;
    private uint _nextNpcNetId = 0x20000001;
    private readonly Random _rng = new();

    public GameWorld() { SpawnInitialEntities(); }

    private void SpawnInitialEntities()
    {
        var mobTemplates = new[]
        {
            new { Name = "Rat", Level = 1, Hp = 30, Attack = 3, Xp = 10, Count = 5 },
            new { Name = "Skeleton", Level = 3, Hp = 60, Attack = 8, Xp = 25, Count = 4 },
            new { Name = "Wild Wolf", Level = 2, Hp = 45, Attack = 6, Xp = 18, Count = 4 },
            new { Name = "Goblin Scout", Level = 4, Hp = 80, Attack = 12, Xp = 35, Count = 3 },
            new { Name = "Dark Sprite", Level = 5, Hp = 100, Attack = 15, Xp = 50, Count = 2 },
        };

        foreach (var t in mobTemplates)
        {
            for (int i = 0; i < t.Count; i++)
            {
                var mob = new Mob(_nextMobNetId++, t.Name,
                    (ushort)_rng.Next(800, 1200), (ushort)_rng.Next(800, 1200),
                    t.Level, t.Hp, t.Attack, t.Xp);
                Mobs[mob.NetId] = mob;
                Entities[mob.NetId] = mob;
            }
        }

        var npcDefs = new[] {
            ("Guard", "dialog", "Welcome to the tutorial area!"),
            ("Merchant", "shop", "Buy something!"),
            ("Healer", "healer", "I can heal your wounds."),
        };

        for (int i = 0; i < npcDefs.Length; i++)
        {
            var (name, ntype, dlg) = npcDefs[i];
            var npc = new NPC(_nextNpcNetId++, name, (ushort)(280 + i * 20), 280, ntype, dlg);
            Npcs[npc.NetId] = npc;
            Entities[npc.NetId] = npc;
        }
    }

    public Entity? GetEntity(uint netId) =>
        Entities.TryGetValue(netId, out var e) ? e : null;

    public List<Entity> GetNearbyEntities(ushort x, ushort y, int radius = 20)
    {
        var center = new Entity(0, "", x, y, EntityType.Player);
        return Entities.Values.Where(e => e.DistanceTo(center) <= radius).ToList();
    }

    public Mob? FindNearestEnemy(ushort px, ushort py)
    {
        var center = new Entity(0, "", px, py, EntityType.Player);
        return Mobs.Values.Where(m => m.Alive && m.DistanceTo(center) < 500)
            .OrderBy(m => m.DistanceTo(center)).FirstOrDefault();
    }

    public Mob? FindNearestEnemy(ushort px, ushort py, string name)
    {
        var center = new Entity(0, "", px, py, EntityType.Player);
        return Mobs.Values.Where(m => m.Alive && m.Name == name && m.DistanceTo(center) < 500)
            .OrderBy(m => m.DistanceTo(center)).FirstOrDefault();
    }

    public Mob? FindMobByNetId(uint netId)
    {
        return Mobs.TryGetValue(netId, out var mob) ? mob : null;
    }
}
