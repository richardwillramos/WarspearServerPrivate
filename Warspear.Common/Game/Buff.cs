namespace Warspear.Common.Game;

public class Buff
{
    public int SkillId { get; set; }
    public string Name { get; set; }
    public float Duration { get; set; }
    public float Remaining { get; set; }
    public float DamageMult { get; set; }
    public int MpDrain { get; set; }

    public Buff(int skillId, string name, float duration, float damageMult = 1.0f, int mpDrain = 0)
    {
        SkillId = skillId;
        Name = name;
        Duration = duration;
        Remaining = duration;
        DamageMult = damageMult;
        MpDrain = mpDrain;
    }
}
