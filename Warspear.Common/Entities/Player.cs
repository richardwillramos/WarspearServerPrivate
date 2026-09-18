using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Sockets;
using Warspear.Common.Game;

namespace Warspear.Common.Entities;

public class Player : Entity
{
    public int Mp { get; set; } = 50;
    public int MaxMp { get; set; } = 50;
    public int Xp { get; set; } = 0;
    public int XpToLevel { get; set; } = 100;
    public int Level { get; set; } = 1;
    public int Attack { get; set; }
    public int BaseAttack { get; set; }
    public int Defense { get; set; }
    public uint? TargetNetId { get; set; }
    public List<int> Skills { get; set; } = new() { 1, 2, 3, 4 };
    public List<Buff> Buffs { get; set; } = new();
    public TcpClient? Client { get; set; }

    public Player(uint netId, string name, ushort x = 300, ushort y = 300, int level = 1, int hp = 100)
        : base(netId, name, x, y, EntityType.Player)
    {
        Hp = hp;
        MaxHp = hp;
        Attack = 10 + level * 2;
        BaseAttack = Attack;
        Defense = 5 + level;
    }

    public float GetDamageMult()
    {
        float mult = 1.0f;
        foreach (var b in Buffs) mult *= b.DamageMult;
        return mult;
    }

    public bool HasBuff(int skillId) => Buffs.Any(b => b.SkillId == skillId);

    public Buff? AddBuff(int skillId)
    {
        var existing = Buffs.FirstOrDefault(b => b.SkillId == skillId);
        if (existing != null) { existing.Remaining = existing.Duration; return existing; }

        var def = SkillDefs.Get(skillId);
        var buff = new Buff(skillId, def.Name, def.Duration, def.DamageMult, def.MpDrain);
        Buffs.Add(buff);
        Attack = (int)(BaseAttack * GetDamageMult());
        return buff;
    }

    public void RemoveBuff(int skillId)
    {
        Buffs.RemoveAll(b => b.SkillId == skillId);
        Attack = (int)(BaseAttack * GetDamageMult());
    }

    public void TickBuffs(float dt = 2.0f)
    {
        for (int i = Buffs.Count - 1; i >= 0; i--)
        {
            Buffs[i].Remaining -= dt;
            if (Buffs[i].MpDrain > 0)
                Mp = Math.Max(0, Mp - Buffs[i].MpDrain);
            if (Buffs[i].Remaining <= 0)
                RemoveBuff(Buffs[i].SkillId);
        }
    }

    public int TakeDamage(int amount)
    {
        int actual = Math.Max(1, amount - Defense / 2);
        Hp = Math.Max(0, Hp - actual);
        if (Hp <= 0) Alive = false;
        return actual;
    }

    public int Heal(int amount)
    {
        int healed = Math.Min(amount, MaxHp - Hp);
        Hp += healed;
        return healed;
    }

    public bool GainXp(int amount)
    {
        Xp += amount;
        if (Xp >= XpToLevel)
        {
            Xp -= XpToLevel;
            LevelUp();
            return true;
        }
        return false;
    }

    public void LevelUp()
    {
        Level++;
        XpToLevel = ExpSystem.GetXpToNextLevel(Level);
        MaxHp += 10;
        Hp = MaxHp;
        Attack += 2;
        BaseAttack = Attack;
        Defense += 1;
    }
}
