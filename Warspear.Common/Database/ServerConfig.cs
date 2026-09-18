namespace Warspear.Common.Database;

public class ServerConfig
{
    public int Id { get; set; } = 1;
    public double GlobalExpMultiplier { get; set; } = 1.0;
    public double DoubleXpRate { get; set; } = 1.0;
    public bool PvPEnabled { get; set; } = true;
    public int MaxLevel { get; set; } = 120;
    public bool EventStatus { get; set; } = false;
    public int DropRate { get; set; } = 1;
    public string Motd { get; set; } = "Welcome to Warspear Online!";
}

public class ExpBracket
{
    public int Id { get; set; }
    public int MinLevel { get; set; }
    public int MaxLevel { get; set; }
    public double XpDivisor { get; set; }
}

public class MobTemplate
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int Level { get; set; } = 1;
    public int Hp { get; set; } = 50;
    public int Attack { get; set; } = 8;
    public int XpReward { get; set; } = 20;
    public int RespawnTime { get; set; } = 30;
    public int MinX { get; set; } = 0;
    public int MaxX { get; set; } = 0;
    public int MinY { get; set; } = 0;
    public int MaxY { get; set; } = 0;
    public int MapId { get; set; } = 0;
}

public class Dungeon
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int MinLevel { get; set; } = 1;
    public int MaxLevel { get; set; } = 999;
    public int MapId { get; set; } = 0;
    public int MaxPlayers { get; set; } = 5;
}

public class LevelXpEntry
{
    public int Level { get; set; }
    public long XpRequired { get; set; }
}
