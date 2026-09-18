using System;

namespace Warspear.Common.Entities;

public class Mob : Entity
{
    public int Level { get; set; } = 1;
    public int Attack { get; set; }
    public int Defense { get; set; }
    public int XpReward { get; set; }
    public ushort SpawnX { get; set; }
    public ushort SpawnY { get; set; }
    public int RespawnTime { get; set; } = 30;
    public DateTime DeathTime { get; set; }
    public string State { get; set; } = "idle";
    public int AggroRadius { get; set; } = 3;
    public int LeashRadius { get; set; } = 10;
    public Player? Target { get; set; }
    public DateTime LastAttackTime { get; set; }
    public double AttackSpeed { get; set; } = 2.0;

    public Mob(uint netId, string name, ushort x, ushort y,
        int level = 1, int hp = 50, int attack = 8, int xpReward = 20)
        : base(netId, name, x, y, EntityType.Mob)
    {
        Level = level;
        Hp = hp;
        MaxHp = hp;
        Attack = attack;
        Defense = 2 + level;
        XpReward = xpReward;
        SpawnX = x;
        SpawnY = y;
    }

    public int TakeDamage(int amount)
    {
        int actual = Math.Max(1, amount - Defense / 2);
        Hp = Math.Max(0, Hp - actual);
        if (Hp <= 0) Alive = false;
        return actual;
    }

    public void Reset()
    {
        Hp = MaxHp;
        Alive = true;
        X = SpawnX;
        Y = SpawnY;
        Target = null;
        State = "idle";
    }
}
