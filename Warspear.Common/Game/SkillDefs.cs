namespace Warspear.Common.Game;

public record SkillDef(string Name, float Duration, float DamageMult, int MpDrain);

public static class SkillDefs
{
    private static readonly Dictionary<int, SkillDef> _skills = new()
    {
        [0x0e0b] = new("Exacerbação", 30, 1.5f, 2),
        [0x0d00] = new("Fortalecer", 25, 1.2f, 0),
        [0x0e1a] = new("Precisão", 15, 1.4f, 1),
        [0x0e1b] = new("Veneno", 10, 1.6f, 3),
        [0x0e02] = new("Velocidade", 20, 1.1f, 1),
        [0x0e00] = new("Escudo", 25, 1.0f, 0),
        [0x0f11] = new("Exacerbação", 30, 1.5f, 2),
        [0x120a] = new("Golpe Poderoso", 0, 2.0f, 5),
        [0x1306] = new("Investida", 0, 1.5f, 3),
    };

    public static SkillDef Get(int skillId)
    {
        return _skills.TryGetValue(skillId, out var def) ? def
            : new SkillDef($"Skill 0x{skillId:X4}", 15, 1.2f, 1);
    }

    public static void Register(int skillId, SkillDef def) => _skills[skillId] = def;
}
