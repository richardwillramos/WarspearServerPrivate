using Warspear.Common.Database;
using Warspear.Common.Entities;

namespace Warspear.Common.Game;

public static class ExpSystem
{
    private static List<ExpBracket> _brackets = new();
    private static ServerConfig _config = new();
    private static Dictionary<int, long> _levelXpTable = new();

    public static void LoadConfig(ServerConfig config, List<ExpBracket> brackets)
    {
        _config = config;
        _brackets = brackets.OrderBy(b => b.MinLevel).ToList();
    }

    public static void LoadLevelXpTable(List<LevelXpEntry> entries)
    {
        _levelXpTable.Clear();
        foreach (var entry in entries)
            _levelXpTable[entry.Level] = entry.XpRequired;
    }

    public static void ReloadConfig()
    {
        _config = new ServerConfig();
        _brackets.Clear();
        _levelXpTable.Clear();
    }

    public static ServerConfig GetConfig() => _config;

    public static double GetXpDivisor(int playerLevel)
    {
        foreach (var b in _brackets)
        {
            if (playerLevel >= b.MinLevel && playerLevel <= b.MaxLevel)
                return b.XpDivisor;
        }
        if (_brackets.Count > 0)
            return _brackets.Last().XpDivisor;
        return 1.0;
    }

    public static int CalculateMobXp(Mob mob, Player player)
    {
        if (player.Level >= _config.MaxLevel)
            return 0;

        int playerLv = player.Level;
        int mobLv = mob.Level;
        int baseXp = mob.XpReward;

        double diffBonus = CalculateDiffBonus(playerLv, mobLv);
        if (diffBonus <= 0)
            return 0;

        double divisor = GetXpDivisor(playerLv);
        double serverMult = _config.GlobalExpMultiplier * _config.DoubleXpRate;

        int finalXp = (int)(baseXp * diffBonus * serverMult / divisor);
        return Math.Max(0, finalXp);
    }

    public static int CalculateMobXp(int mobBaseXp, int mobLevel, int playerLevel)
    {
        if (playerLevel >= _config.MaxLevel)
            return 0;

        double diffBonus = CalculateDiffBonus(playerLevel, mobLevel);
        if (diffBonus <= 0)
            return 0;

        double divisor = GetXpDivisor(playerLevel);
        double serverMult = _config.GlobalExpMultiplier * _config.DoubleXpRate;

        int finalXp = (int)(mobBaseXp * diffBonus * serverMult / divisor);
        return Math.Max(0, finalXp);
    }

    private static double CalculateDiffBonus(int playerLevel, int mobLevel)
    {
        int diff = mobLevel - playerLevel;

        return diff switch
        {
            >= 15 => 2.5,
            >= 10 => 2.0,
            >= 5  => 1.5,
            >= 0  => 1.0,
            >= -5 => 0.5,
            >= -10 => 0.2,
            _      => 0.0
        };
    }

    public static long XpToNextLevel(int currentLevel)
    {
        if (currentLevel >= _config.MaxLevel)
            return long.MaxValue;

        if (_levelXpTable.TryGetValue(currentLevel, out var xp))
            return xp;

        long baseXp = 50 + (long)currentLevel * currentLevel * 2;
        double divisor = GetXpDivisor(currentLevel);
        return (long)(baseXp * divisor / _config.GlobalExpMultiplier);
    }

    public static bool CanGainXp(int playerLevel, int mobLevel)
    {
        if (playerLevel >= _config.MaxLevel)
            return false;

        int diff = mobLevel - playerLevel;
        return diff >= -10;
    }

    public static int GetXpToNextLevel(int currentLevel)
    {
        return (int)Math.Min(XpToNextLevel(currentLevel), int.MaxValue);
    }
}
