using System.Buffers.Binary;
using System.Collections.Concurrent;
using Warspear.Common.Protocol;

namespace Warspear.Common.Game;

/// <summary>
/// Tipo de entidade no mundo.
/// </summary>
public enum EntityType
{
    Player,
    NPC,
    Mob,
    StaticObject
}

/// <summary>
/// Entidade base no mundo (port de wsserver/net/world.py::Entity).
/// </summary>
public sealed class Entity
{
    public uint NetId { get; set; }
    public EntityType Type { get; }
    public int X { get; set; }
    public int Y { get; set; }
    public int LastSentX { get; set; }
    public int LastSentY { get; set; }
    public int Area { get; set; }              // triplet (zona ativa)
    public int SpawnX { get; set; }
    public int SpawnY { get; set; }
    public int TemplateId { get; set; }
    public float Speed { get; set; }
    public int Hp { get; set; }
    public int MaxHp { get; set; }
    public int AttackPower { get; set; }
    public int Level { get; set; }
    public bool Alive => Hp > 0;

    // Mob AI
    public string State { get; set; } = "idle";  // idle, chase, attack, return
    public Entity? Target { get; set; }
    public int AggroRadius { get; set; } = 150;
    public int LeashRadius { get; set; } = 500;
    public float AttackSpeed { get; set; } = 2.0f;
    public DateTime LastAttackTime { get; set; }
    public DateTime DeathTime { get; set; }
    public int RespawnTime { get; set; } = 30;

    public Entity(uint netId, EntityType type)
    {
        NetId = netId;
        Type = type;
    }

    public double DistanceTo(Entity other)
    {
        int dx = X - other.X;
        int dy = Y - other.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    public int TakeDamage(int dmg)
    {
        int actual = Math.Min(dmg, Hp);
        Hp -= actual;
        return actual;
    }

    public void Reset()
    {
        Hp = MaxHp;
        State = "idle";
        Target = null;
        X = SpawnX;
        Y = SpawnY;
        Alive.GetHashCode(); // force evaluation
    }
}

/// <summary>
/// Gerenciador de escritores por netid (para broadcast).
/// </summary>
public sealed class WriterManager
{
    private readonly ConcurrentDictionary<uint, Func<byte[], ValueTask>> _writers = new();

    public void Register(uint netId, Func<byte[], ValueTask> write)
    {
        _writers[netId] = write;
    }

    public void Unregister(uint netId)
    {
        _writers.TryRemove(netId, out _);
    }

    public async ValueTask BroadcastAsync(byte[] data, uint? except = null)
    {
        foreach (var kv in _writers)
        {
            if (except.HasValue && kv.Key == except.Value) continue;
            try { await kv.Value(data); } catch { }
        }
    }

    public async ValueTask SendToAsync(uint netId, byte[] data)
    {
        if (_writers.TryGetValue(netId, out var write))
        {
            try { await write(data); } catch { }
        }
    }

    public async ValueTask SendToAreaAsync(int area, byte[] data, uint? except = null)
    {
        // TODO: filtrar por area quando World tiver index por area
        await BroadcastAsync(data, except);
    }
}

/// <summary>
/// Mundo do jogo (port de wsserver/net/world.py::World).
/// </summary>
public sealed class GameWorld
{
    public readonly ConcurrentDictionary<uint, Entity> Entities = new();
    public readonly ConcurrentDictionary<uint, Entity> Players = new();
    public readonly ConcurrentDictionary<uint, Entity> Mobs = new();
    public readonly ConcurrentDictionary<uint, Entity> NPCs = new();
    public readonly WriterManager Writers = new();

    public bool HasBootstrap { get; set; }
    public HashSet<int> OfficialAreas { get; } = new();
    public HashSet<int> SafeAreas { get; } = new();

    public Entity? GetEntity(uint netId)
    {
        Entities.TryGetValue(netId, out var e);
        return e;
    }

    public Entity AddPlayer(uint netId, uint eid, int x, int y)
    {
        var ent = new Entity(eid, EntityType.Player) { NetId = netId, X = x, Y = y, LastSentX = x, LastSentY = y };
        Entities[eid] = ent;
        Players[eid] = ent;
        return ent;
    }

    public Entity AddEntityFromBootstrap(uint netId, int x, int y, EntityType type,
                                         int lastSentX = 0, int lastSentY = 0, int area = 0)
    {
        var ent = new Entity(netId, type)
        {
            X = x, Y = y,
            LastSentX = lastSentX, LastSentY = lastSentY,
            Area = area,
            SpawnX = x, SpawnY = y
        };
        Entities[netId] = ent;
        if (type == EntityType.Mob) Mobs[netId] = ent;
        else if (type == EntityType.NPC) NPCs[netId] = ent;
        return ent;
    }

    public void RemovePlayer(uint netId)
    {
        if (Entities.TryRemove(netId, out var ent))
        {
            Players.TryRemove(netId, out _);
            Mobs.TryRemove(netId, out _);
            NPCs.TryRemove(netId, out _);
            Writers.Unregister(netId);
        }
    }

    // Aplica stats de mob template (port de _apply_mob_stats)
    public void ApplyMobStats(Entity ent)
    {
        // Template stats basicos (HP/atk/def por tier)
        // No Python: _TIER_DROP = {0:1, 1:2, 2:3, 3:4, 4:5}, _LEGACY_TIER = {1:0, 2:1, 3:2}
        // Simplificado: tier por template conhecido
        var knownTemplates = new HashSet<int> { 2334, 1416, 2333, 2336, 2521, 2522, 2358 };
        if (!knownTemplates.Contains(ent.TemplateId)) return;

        int tier = 0;
        if (ent.TemplateId == 2334 || ent.TemplateId == 1416) tier = 0;      // rat/wolf
        else if (ent.TemplateId == 2333 || ent.TemplateId == 2336) tier = 1; // skeleton/goblin
        else if (ent.TemplateId == 2521 || ent.TemplateId == 2522) tier = 2; // sprite/bear
        else if (ent.TemplateId == 2358) tier = 3;                           // orc/troll/golem

        int hp = tier switch { 0 => 30, 1 => 100, 2 => 250, 3 => 600, _ => 100 };
        int atk = tier switch { 0 => 3, 1 => 12, 2 => 25, 3 => 45, _ => 10 };

        ent.MaxHp = hp;
        ent.Hp = hp;
        ent.AttackPower = atk;
        ent.Level = tier + 1;
        ent.AggroRadius = 150;
        ent.LeashRadius = 500;
        ent.AttackSpeed = 2.0f;
        ent.RespawnTime = 30;
    }

    // Classificação de spawns (port de classify_spawns)
    public static Dictionary<int, string> ClassifySpawns(List<byte[]> spawns)
    {
        var counts = new Dictionary<int, int>();
        foreach (var s in spawns)
        {
            if (s.Length < 2) continue;
            int tmpl = BinaryPrimitives.ReadUInt16LittleEndian(s);
            counts[tmpl] = counts.GetValueOrDefault(tmpl) + 1;
        }
        var result = new Dictionary<int, string>();
        foreach (var kv in counts)
        {
            // hp>0 e repetido = mob; hp=0 = static; unico = npc
            // Simplificado: templates conhecidos = mob; count=1 = npc; else static
            var knownMobs = new HashSet<int> { 2334, 1416, 2333, 2336, 2521, 2522, 2358 };
            if (knownMobs.Contains(kv.Key))
                result[kv.Key] = "mob";
            else if (kv.Value == 1)
                result[kv.Key] = "npc";
            else
                result[kv.Key] = "static";
        }
        return result;
    }
}