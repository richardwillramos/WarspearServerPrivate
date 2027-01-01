using System.Buffers.Binary;
using Warspear.Common.Protocol;
using Warspear.Common.Game;
using Warspear.Common.Net;
using Warspear.Common.Database;
using GS = Warspear.GameServer.Core.GameServer;

namespace Warspear.GameServer.Handlers;

/// <summary>
/// Handlers de mundo (port de wsserver/net/handlers.py).
/// </summary>
public static class WorldHandlers
{
    private static GS GetServer(ConnectionContext ctx) => (GS)ctx.Server!;

    // ------------------------------------------------------------------
    // C->S id=7 : TransitionRequest (mudança de área)
    // Payload: [u8 x][u8 y][u24 triplet BE]
    // ------------------------------------------------------------------
    public static async ValueTask TransitionRequestAsync(ConnectionContext ctx, byte[] payload)
    {
        if (payload.Length < 4) return;

        int x = payload[0];
        int y = payload[1];
        int triplet = (payload[2] << 16) | (payload[3] << 8) | payload[4];

        var server = GetServer(ctx);
        var world = server.World;
        var ent = world.GetEntity(ctx.Identity);
        if (ent == null) return;

        // Atualiza posição e área
        ent.X = x;
        ent.Y = y;
        ent.Area = triplet;
        ent.LastSentX = x;
        ent.LastSentY = y;

        // Marca área como oficial
        world.OfficialAreas.Add(triplet);
        // Se for área de cidade (spawn de login), marca safe
        // _bootstrap_spawn do template = 7a6f80 -> triplet 0x7a6f80
        if (triplet == 0x7a6f80 || triplet == 0x7b6f80)
            world.SafeAreas.Add(triplet);

        // Broadcast S->C id=7 para jogadores próximos (Entering location)
        var frame7 = Wire.Frame(7, new byte[] {
            (byte)x, (byte)y,
            (byte)(triplet >> 16), (byte)(triplet >> 8), (byte)triplet,
            0x1b, 0x0d, 0x00, 0x01, 0x00  // resto do frame oficial (11B total)
        });

        await world.Writers.BroadcastAsync(frame7, ctx.Identity);

        GetServer(ctx).Log($"Transition: {ctx.Peer} -> area=0x{triplet:X6} ({x},{y})");
    }

    // ------------------------------------------------------------------
    // C->S id=8 : PlayerWalk (movimento)
    // ------------------------------------------------------------------
    public static async ValueTask PlayerWalkAsync(ConnectionContext ctx, byte[] payload)
    {
        if (payload.Length < 2) return;

        int x = payload[0];
        int y = payload[1];

        var world = GetServer(ctx).World;
        var ent = world.GetEntity(ctx.Identity);
        if (ent == null) return;

        // Checa walkable (grade 28x28, idx = y + x*0x1c)
        // TODO: carregar mapa real; por enquanto permite tudo em safe areas
        if (!world.SafeAreas.Contains(ent.Area))
        {
            // Fora de safe area: checar colisão básica
            // Por enquanto permite
        }

        ent.LastSentX = ent.X;
        ent.LastSentY = ent.Y;
        ent.X = x;
        ent.Y = y;

        // Broadcast S->C id=19 (position update) para jogadores na área
        var frame19 = Wire.Frame(19, new byte[] {
            (byte)x, (byte)y,
            (byte)(ent.NetId & 0xFF), (byte)((ent.NetId >> 8) & 0xFF),
            (byte)((ent.NetId >> 16) & 0xFF), (byte)((ent.NetId >> 24) & 0xFF),
            (byte)ent.LastSentX, (byte)ent.LastSentY
        });

        await world.Writers.SendToAreaAsync(ent.Area, frame19, ctx.Identity);

        GetServer(ctx).Log($"Walk: {ctx.Peer} -> ({x},{y}) area=0x{ent.Area:X6}");
    }

    // ------------------------------------------------------------------
    // C->S id=54 : EnterMapAck (cliente confirma entrada no mapa)
    // Resposta oficial: S->C id=55 [u32 netid LE][f32 1.0]
    // ------------------------------------------------------------------
    public static async ValueTask EnterMapAckAsync(ConnectionContext ctx, byte[] payload)
    {
        var server = GetServer(ctx);
        var world = server.World;
        var ent = world.GetEntity(ctx.Identity);
        if (ent == null) return;

        // Resposta oficial id=55: [u32 netid][f32 1.0]
        var id55 = new byte[8];
        BinaryPrimitives.WriteUInt32LittleEndian(id55.AsSpan(0), ctx.Identity);
        BinaryPrimitives.WriteSingleLittleEndian(id55.AsSpan(4), 1.0f);
        await server.SendAsync(ctx, Wire.Frame(55, id55));

        // Envia id=19 para a própria posição do player (oficial faz isso)
        var pos19 = new byte[9];
        pos19[0] = (byte)ent.X;
        pos19[1] = (byte)ent.Y;
        BinaryPrimitives.WriteUInt32LittleEndian(pos19.AsSpan(2), ent.NetId);
        pos19[6] = (byte)ent.LastSentX;
        pos19[7] = (byte)ent.LastSentY;
        pos19[8] = 0; // direction/state
        await server.SendAsync(ctx, Wire.Frame(19, pos19));

        server.Log($"EnterMapAck: {ctx.Peer} netid={ctx.Identity} -> id=55 + id=19 sent");
    }

    private static async ValueTask SendVisibleEntitiesAsync(ConnectionContext ctx, GameWorld world, Entity player)
    {
        foreach (var other in world.Entities.Values)
        {
            if (other.NetId == player.NetId) continue;
            if (other.Area != player.Area) continue;
            if (!other.Alive) continue;

            // S->C id=26 (spawn entity) - 46B
            // [u16 template][u32 netid][f32 speed][u8 x][u8 y][u8 px][u8 py]...
            var spawn = new byte[46];
            BinaryPrimitives.WriteUInt16LittleEndian(spawn.AsSpan(0), (ushort)other.TemplateId);
            BinaryPrimitives.WriteUInt32LittleEndian(spawn.AsSpan(2), other.NetId);
            BinaryPrimitives.WriteSingleLittleEndian(spawn.AsSpan(6), other.Speed);
            spawn[10] = (byte)other.X;
            spawn[11] = (byte)other.Y;
            spawn[12] = (byte)other.LastSentX;
            spawn[13] = (byte)other.LastSentY;
            // HP/maxHP em +22
            BinaryPrimitives.WriteUInt16LittleEndian(spawn.AsSpan(22), (ushort)other.Hp);
            BinaryPrimitives.WriteUInt16LittleEndian(spawn.AsSpan(24), (ushort)other.MaxHp);
            // resto zeros

            await world.Writers.SendToAsync(player.NetId, Wire.Frame(26, spawn));
        }
    }

    // ------------------------------------------------------------------
    // C->S id=12 : CastSkill (combate)
    // Payload (17B): [u8 tx][u8 ty][u32 target LE][u16 skill LE][u8 type][u24 triplet][u32][u8]
    // type=2 = ataque, skill=0 = ataque básico
    // ------------------------------------------------------------------
    public static async ValueTask CastSkillAsync(ConnectionContext ctx, byte[] payload)
    {
        if (payload.Length < 17) return;

        int tx = payload[0];
        int ty = payload[1];
        uint targetId = BinaryPrimitives.ReadUInt32LittleEndian(payload.AsSpan(2));
        ushort skill = BinaryPrimitives.ReadUInt16LittleEndian(payload.AsSpan(6));
        byte type = payload[8];
        // triplet em 9..11 ignorado por enquanto

        var world = GetServer(ctx).World;
        var caster = world.GetEntity(ctx.Identity);
        var target = world.GetEntity(targetId);

        if (caster == null || target == null || !target.Alive) return;

        // Distância
        double dist = Math.Sqrt((tx - target.X) * (tx - target.X) + (ty - target.Y) * (ty - target.Y));
        if (dist > 3) return; // fora de alcance

        // Dano baseado em attack_power do caster
        int dmg = Math.Max(1, caster.AttackPower - 5); // defesa fixa 5 por enquanto
        int actual = target.TakeDamage(dmg);

        // S->C id=55 (HP update) - [u32 netid][u16 hp][u16 max_hp]
        var hpUpdate = new byte[8];
        BinaryPrimitives.WriteUInt32LittleEndian(hpUpdate.AsSpan(0), target.NetId);
        BinaryPrimitives.WriteUInt16LittleEndian(hpUpdate.AsSpan(4), (ushort)target.Hp);
        BinaryPrimitives.WriteUInt16LittleEndian(hpUpdate.AsSpan(6), (ushort)target.MaxHp);

        await world.Writers.SendToAreaAsync(caster.Area, Wire.Frame(55, hpUpdate));

        // S->C id=73 (skill confirm) - [u8 result][u16 skill]
        var skillConfirm = new byte[] { 0x00, (byte)(skill & 0xFF), (byte)(skill >> 8) };
        await world.Writers.SendToAsync(caster.NetId, Wire.Frame(73, skillConfirm));

        // Se mob morreu
        if (!target.Alive)
        {
            await HandleMobDeathAsync(ctx, world, caster, target);
        }

        GetServer(ctx).Log($"Combat: {ctx.Peer} skill={skill} target={targetId} dmg={actual} hp={target.Hp}/{target.MaxHp}");
    }

    private static async ValueTask HandleMobDeathAsync(ConnectionContext ctx, GameWorld world, Entity killer, Entity mob)
    {
        // S->C id=85 (death anim) - [u32 netid]
        var deathAnim = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(deathAnim, mob.NetId);
        await world.Writers.SendToAreaAsync(mob.Area, Wire.Frame(85, deathAnim));

        // S->C id=97 (remove entity) - [u32 netid]
        var remove = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(remove, mob.NetId);
        await world.Writers.SendToAreaAsync(mob.Area, Wire.Frame(97, remove));

        // S->C id=86 (corpse) - [u32 netid][u8 x][u8 y]
        var corpse = new byte[6];
        BinaryPrimitives.WriteUInt32LittleEndian(corpse.AsSpan(0), mob.NetId);
        corpse[4] = (byte)mob.X;
        corpse[5] = (byte)mob.Y;
        await world.Writers.SendToAreaAsync(mob.Area, Wire.Frame(86, corpse));

        // XP gain
        int xpGain = mob.Level * 10;
        killer.Hp = Math.Min(killer.MaxHp, killer.Hp + 5); // heal pequeno

        // TODO: persistir XP no banco

        // Respawn do mob
        _ = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(mob.RespawnTime));
            mob.Reset();
            // Re-spawn via id=26 para jogadores na área
            var spawn = new byte[46];
            BinaryPrimitives.WriteUInt16LittleEndian(spawn.AsSpan(0), (ushort)mob.TemplateId);
            BinaryPrimitives.WriteUInt32LittleEndian(spawn.AsSpan(2), mob.NetId);
            BinaryPrimitives.WriteSingleLittleEndian(spawn.AsSpan(6), mob.Speed);
            spawn[10] = (byte)mob.X;
            spawn[11] = (byte)mob.Y;
            spawn[12] = (byte)mob.X;
            spawn[13] = (byte)mob.Y;
            BinaryPrimitives.WriteUInt16LittleEndian(spawn.AsSpan(22), (ushort)mob.Hp);
            BinaryPrimitives.WriteUInt16LittleEndian(spawn.AsSpan(24), (ushort)mob.MaxHp);
            await world.Writers.SendToAreaAsync(mob.Area, Wire.Frame(26, spawn));
        });
    }

    // ------------------------------------------------------------------
    // C->S id=2 : TimeRequest -> S->C id=4
    // ------------------------------------------------------------------
    public static async ValueTask TimeRequestAsync(ConnectionContext ctx, byte[] payload)
    {
        await GetServer(ctx).SendAsync(ctx, Keepalive.TimeReply());
    }

    // ------------------------------------------------------------------
    // C->S id=3 : ClientTick (ignorado)
    // ------------------------------------------------------------------
    public static async ValueTask ClientTickAsync(ConnectionContext ctx, byte[] payload)
    {
        // Apenas log debug se necessário
    }

    // ------------------------------------------------------------------
    // C->S id=35 : Talent/Skill related (stub - log only)
    // ------------------------------------------------------------------
    public static async ValueTask TalentRequestAsync(ConnectionContext ctx, byte[] payload)
    {
        GetServer(ctx).Log($"Talent/Skill id=35: {ctx.Peer} size={payload.Length} payload={ByteArrayToHex(payload)}");
    }

    // ------------------------------------------------------------------
    // C->S id=36 : Unknown (stub - log only)
    // ------------------------------------------------------------------
    public static async ValueTask Unknown36Async(ConnectionContext ctx, byte[] payload)
    {
        GetServer(ctx).Log($"Unknown id=36: {ctx.Peer} size={payload.Length} payload={ByteArrayToHex(payload)}");
    }

    // ------------------------------------------------------------------
    // C->S id=5 : Time sync request (client sends time, server replies id=4)
    // ------------------------------------------------------------------
    public static async ValueTask TimeSyncAsync(ConnectionContext ctx, byte[] payload)
    {
        GetServer(ctx).Log($"TimeSync id=5: {ctx.Peer} size={payload.Length}");
        await GetServer(ctx).SendAsync(ctx, Keepalive.TimeReply());
    }

    private static string ByteArrayToHex(byte[] data, int maxLen = 32)
    {
        int len = Math.Min(data.Length, maxLen);
        return Convert.ToHexString(data, 0, len).ToLower();
    }
}