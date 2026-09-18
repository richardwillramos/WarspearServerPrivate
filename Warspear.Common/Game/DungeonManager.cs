using Warspear.Common.Database;

namespace Warspear.Common.Game;

public static class DungeonManager
{
    private static List<Dungeon> _dungeons = new();

    public static void LoadDungeons(List<Dungeon> dungeons)
    {
        _dungeons = dungeons;
    }

    public static Dungeon? GetDungeon(int id)
    {
        return _dungeons.FirstOrDefault(d => d.Id == id);
    }

    public static bool CanEnter(int dungeonId, int playerLevel)
    {
        var dungeon = GetDungeon(dungeonId);
        if (dungeon == null) return false;
        return playerLevel >= dungeon.MinLevel && playerLevel <= dungeon.MaxLevel;
    }

    public static List<Dungeon> GetAvailableDungeons(int playerLevel)
    {
        return _dungeons.Where(d => playerLevel >= d.MinLevel && playerLevel <= d.MaxLevel).ToList();
    }

    public static List<Dungeon> GetAllDungeons() => new(_dungeons);
}
