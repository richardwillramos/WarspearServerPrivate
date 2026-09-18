namespace Warspear.Common.Database;

public class Character
{
    public int Id { get; set; }
    public uint AccountNetId { get; set; }
    public int Slot { get; set; }
    public string Name { get; set; } = "";
    public string CharClass { get; set; } = "Warrior";
    public int Level { get; set; } = 1;
    public long Xp { get; set; } = 0;
    public int Hp { get; set; } = 100;
    public int MaxHp { get; set; } = 100;
    public int Mp { get; set; } = 50;
    public int MaxMp { get; set; } = 50;
    public int Attack { get; set; } = 10;
    public int Defense { get; set; } = 5;
    public ushort X { get; set; } = 300;
    public ushort Y { get; set; } = 300;
    public int MapId { get; set; } = 0;
    public bool Online { get; set; } = false;
    public int? GuildId { get; set; } = null;
    public int Fame { get; set; } = 0;
    public int Gold { get; set; } = 0;
    public int KillCount { get; set; } = 0;
    public int DeathCount { get; set; } = 0;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime LastLogin { get; set; }
}
