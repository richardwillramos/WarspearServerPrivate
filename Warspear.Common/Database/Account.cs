using System;

namespace Warspear.Common.Database;

public class Account
{
    public uint NetId { get; set; }
    public string Name { get; set; } = "";
    public string Password { get; set; } = "";
    public int Level { get; set; } = 1;
    public string CharacterClass { get; set; } = "Warrior";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime LastLogin { get; set; }
}
