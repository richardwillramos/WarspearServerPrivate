using System.Text;

namespace Warspear.Common.Protocol;

public static class PacketBuilder
{
    public static byte[] BuildBundle(params byte[][] subMessages)
    {
        int totalLen = 0;
        foreach (var sub in subMessages) totalLen += sub.Length;
        var result = new byte[2 + totalLen];
        result[0] = Opcodes.WorldData;
        result[1] = (byte)(2 + totalLen);
        int offset = 2;
        foreach (var sub in subMessages)
        {
            Buffer.BlockCopy(sub, 0, result, offset, sub.Length);
            offset += sub.Length;
        }
        return result;
    }

    public static byte[] BuildSub(byte opcode, byte[] payload)
    {
        var result = new byte[2 + payload.Length];
        result[0] = opcode;
        result[1] = (byte)payload.Length;
        Buffer.BlockCopy(payload, 0, result, 2, payload.Length);
        return result;
    }

    public static byte[] BuildKeepalive() => new byte[] { 0, 0, 0, 0, 0, 0 };

    public static byte[] BuildSkillAckShort(byte seq)
        => new byte[] { Opcodes.SkillAck, 0x03, 0x03, seq, 0x00, 0x00 };

    public static byte[] BuildSkillAckLong(byte seq, uint netid, float multiplier)
    {
        var result = new byte[15];
        result[0] = Opcodes.SkillAck;
        result[1] = 0x03;
        result[2] = 0x03;
        result[3] = seq;
        BitConverter.TryWriteBytes(result.AsSpan(4, 4), netid);
        BitConverter.TryWriteBytes(result.AsSpan(8, 4), multiplier);
        return result;
    }

    public static byte[] BuildHeroConfirm(uint netid)
    {
        var result = new byte[10];
        result[0] = Opcodes.HeroConfirm;
        result[1] = 0x08;
        BitConverter.TryWriteBytes(result.AsSpan(2, 4), netid);
        BitConverter.TryWriteBytes(result.AsSpan(6, 4), 1.0f);
        return result;
    }

    public static byte[] BuildEntityUpdate(uint netid, ushort x, ushort y, byte state = 0)
    {
        var result = new byte[11];
        result[0] = Opcodes.EntityState;
        result[1] = 0x09;
        BitConverter.TryWriteBytes(result.AsSpan(2, 4), netid);
        BitConverter.TryWriteBytes(result.AsSpan(6, 2), x);
        BitConverter.TryWriteBytes(result.AsSpan(8, 2), y);
        result[10] = state;
        return result;
    }

    public static byte[] BuildEntityDespawn(uint netid)
    {
        var result = new byte[6];
        result[0] = Opcodes.EntityDespawn;
        result[1] = 0x04;
        BitConverter.TryWriteBytes(result.AsSpan(2, 4), netid);
        return result;
    }

    public static byte[] BuildHpUpdate(uint netid, int hp, int maxHp)
    {
        var result = new byte[9];
        result[0] = 0x09;
        result[1] = 0x06;
        BitConverter.TryWriteBytes(result.AsSpan(2, 4), netid);
        result[6] = (byte)(hp & 0xff);
        return result;
    }

    public static byte[] BuildDamage(uint attackerNetid, uint targetNetid, ushort damage)
    {
        var result = new byte[11];
        result[0] = 0x07;
        result[1] = 0x08;
        BitConverter.TryWriteBytes(result.AsSpan(2, 4), attackerNetid);
        BitConverter.TryWriteBytes(result.AsSpan(6, 2), damage);
        return result;
    }

    public static byte[] BuildXpUpdate(int xp, int xpToLevel)
    {
        var result = new byte[10];
        result[0] = 0x21;
        result[1] = 0x08;
        BitConverter.TryWriteBytes(result.AsSpan(2, 4), xp);
        BitConverter.TryWriteBytes(result.AsSpan(6, 4), xpToLevel);
        return result;
    }

    public static byte[] BuildLevelUp(uint netid, byte level)
    {
        var result = new byte[7];
        result[0] = 0x7a;
        result[1] = 0x06;
        BitConverter.TryWriteBytes(result.AsSpan(2, 4), netid);
        result[6] = level;
        return result;
    }

    public static byte[] BuildStatBundle(float attack, int hp, int maxHp, int mp, int maxMp, int defense)
    {
        var subs = new List<byte[]>();
        subs.Add(BuildSub(0x8d, [0x32, .. BitConverter.GetBytes(attack)]));
        subs.Add(BuildSub(0x8d, [0x03, .. BitConverter.GetBytes((float)hp)]));
        subs.Add(BuildSub(0x8d, [0x06, .. BitConverter.GetBytes((float)maxHp)]));
        subs.Add(BuildSub(0x8d, [0x41, .. BitConverter.GetBytes((float)mp)]));
        subs.Add(BuildSub(0x8d, [0x47, .. BitConverter.GetBytes((float)maxMp)]));
        subs.Add(BuildSub(0x8d, [0x39, .. BitConverter.GetBytes((float)defense)]));
        subs.Add(BuildSub(0x8d, [0x01, .. BitConverter.GetBytes(maxHp > 0 ? (float)hp / maxHp : 0f)]));
        return BuildBundle(subs.ToArray());
    }

    public static byte[] BuildLoot(int xp, int itemId = 0)
    {
        var result = new byte[10];
        result[0] = 0x11;
        result[1] = 0x08;
        BitConverter.TryWriteBytes(result.AsSpan(2, 4), xp);
        BitConverter.TryWriteBytes(result.AsSpan(6, 4), itemId);
        return result;
    }

    public static byte[] BuildNpcDialog(uint netid, string dialog)
    {
        var dialogBytes = Encoding.ASCII.GetBytes(dialog.Length > 100 ? dialog[..100] : dialog);
        var result = new byte[7 + dialogBytes.Length];
        result[0] = 0x1e;
        result[1] = (byte)(5 + dialogBytes.Length);
        BitConverter.TryWriteBytes(result.AsSpan(2, 4), netid);
        Buffer.BlockCopy(dialogBytes, 0, result, 6, dialogBytes.Length);
        return result;
    }

    public static byte[] BuildSkillEffect(uint netid, int skillId, ushort x, ushort y)
    {
        var result = new byte[12];
        result[0] = 0x0d;
        result[1] = 0x0a;
        BitConverter.TryWriteBytes(result.AsSpan(2, 4), netid);
        result[6] = (byte)(skillId & 0xff);
        BitConverter.TryWriteBytes(result.AsSpan(7, 2), x);
        BitConverter.TryWriteBytes(result.AsSpan(9, 2), y);
        return result;
    }

    public static byte[] BuildEntityState(uint netid, byte stateByte = 0x00)
    {
        var result = new byte[8];
        result[0] = Opcodes.EntityState2;
        result[1] = 0x00;
        BitConverter.TryWriteBytes(result.AsSpan(2, 4), netid);
        result[6] = stateByte;
        result[7] = 0x00;
        return result;
    }

    public static byte[] ReadExact(Stream stream, int n)
    {
        var buf = new byte[n];
        int read = 0;
        while (read < n)
        {
            int got = stream.Read(buf, read, n - read);
            if (got == 0) throw new IOException("Connection closed");
            read += got;
        }
        return buf;
    }
}
