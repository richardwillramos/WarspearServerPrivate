namespace Warspear.Common.Protocol;

public static class Opcodes
{
    // Client -> Server
    public const byte Ping = 0x02;
    public const byte Status = 0x03;
    public const byte SkillCast = 0x08;
    public const byte IdentCreate = 0x09;
    public const byte IdentLogin = 0x0a;
    public const byte Action = 0x0c;
    public const byte Entry = 0x36;
    public const byte TargetSelect = 0x98;
    public const byte Config = 0xf4;
    public const byte PlayerXml = 0xf8;
    public const byte StateSync = 0x0e;
    public const byte PlayerState = 0xb4;
    public const byte EntityRequest = 0x9b;
    public const byte EntityInfo = 0x23;
    public const byte EntityData = 0x07;
    public const byte EntryTail = 0x24;
    public const byte MagicRequest = 0x26;
    public const byte Generic = 0x20;
    public const byte ClientReady = 0x6d;

    // Server -> Client
    public const byte Keepalive = 0x00;
    public const byte Pong = 0x04;
    public const byte ServerUpdate = 0x05;
    public const byte EntityDespawn = 0x0a;
    public const byte EntityId = 0x0d;
    public const byte TimerSync = 0x10;
    public const byte EntityState = 0x13;
    public const byte HeroConfirm = 0x37;
    public const byte PlayerData = 0x41;
    public const byte SkillAck = 0x49;
    public const byte EntityState2 = 0x55;
    public const byte WorldData = 0xec;
    public const byte ServerConfig = 0xf4;

    // Fixed wire sizes (differs from 2 + length_byte)
    public const byte TargetSelectSize = 7;
}
