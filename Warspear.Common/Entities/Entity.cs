namespace Warspear.Common.Entities;

public class Entity
{
    public uint NetId { get; set; }
    public string Name { get; set; } = "";
    public ushort X { get; set; }
    public ushort Y { get; set; }
    public EntityType Type { get; set; }
    public int Hp { get; set; }
    public int MaxHp { get; set; }
    public bool Alive { get; set; } = true;

    public Entity(uint netId, string name, ushort x, ushort y, EntityType type)
    {
        NetId = netId;
        Name = name;
        X = x;
        Y = y;
        Type = type;
    }

    public double DistanceTo(Entity other)
    {
        double dx = X - other.X;
        double dy = Y - other.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }
}

public enum EntityType { Player = 0, Mob = 1, Npc = 2 }
