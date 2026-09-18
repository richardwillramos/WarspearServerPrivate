namespace Warspear.Common.Database;

public class Guild
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public uint LeaderNetId { get; set; }
    public int Level { get; set; } = 1;
    public int Fame { get; set; } = 0;
    public long Gold { get; set; } = 0;
    public int MaxMembers { get; set; } = 30;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class GuildMember
{
    public int GuildId { get; set; }
    public uint NetId { get; set; }
    public int Rank { get; set; } = 0;
    public DateTime JoinedAt { get; set; } = DateTime.UtcNow;
}
