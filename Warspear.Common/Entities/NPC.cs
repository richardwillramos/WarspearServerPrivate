namespace Warspear.Common.Entities;

public class NPC : Entity
{
    public string NpcType { get; set; } = "dialog";
    public string Dialog { get; set; }

    public NPC(uint netId, string name, ushort x, ushort y,
        string npcType = "dialog", string dialog = "")
        : base(netId, name, x, y, EntityType.Npc)
    {
        NpcType = npcType;
        Dialog = string.IsNullOrEmpty(dialog) ? $"Welcome, adventurer! I am {name}." : dialog;
        Hp = 9999;
    }
}
