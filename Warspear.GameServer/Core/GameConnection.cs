using System.Net.Sockets;
using System.Text;
using Warspear.Common.Protocol;
using Warspear.Common.Entities;
using Warspear.Common.Game;
using Warspear.Common.Database;

namespace Warspear.GameServer.Core;

public class GameConnection
{
    private readonly TcpClient _client;
    private readonly NetworkStream _stream;
    private readonly GameWorld _world;
    private readonly GameServer _server;
    private readonly PacketBuffer _buf = new();
    private readonly byte[] _serverHello;
    private static readonly byte[] HandshakeResp = [0x00, 0x04, 0x03, 0x02, 0x0d, 0x04];
    private static readonly byte[] ServerAck = [0x7d, 0x02, 0x00, 0x00];
    private static readonly byte[] Keepalive = PacketBuilder.BuildKeepalive();
    private static readonly byte[] Marker = Encoding.UTF8.GetBytes("</Player>\n");

    private static readonly Dictionary<int, float> SkillMultipliers = new()
    {
        [1] = 1.0f, [2] = 1.5f, [3] = 2.0f, [4] = 0.5f,
    };

    private static readonly Dictionary<int, string> TargetTypeMap = new()
    {
        [1] = "Guard", [2] = "Merchant", [3] = "Healer", [4] = "Banker",
        [5] = "Innkeeper", [6] = "Blacksmith", [7] = "Trainer",
        [10] = "Quest NPC", [15] = "Portal", [20] = "Decoration",
        [47] = "Rat", [48] = "Wolf", [49] = "Skeleton", [50] = "Goblin",
        [51] = "Dark Sprite", [52] = "Forest Bear", [53] = "Orc Warrior",
        [54] = "Troll Shaman", [55] = "Stone Golem", [56] = "Dragon Wyrmling",
        [60] = "Wild Boar", [61] = "Bandit", [62] = "Troll",
        [63] = "Orc Shaman", [64] = "Wraith", [65] = "Golem",
        [66] = "Demon", [67] = "Dragon", [68] = "Zombie",
    };

    public uint PlayerNetId { get; private set; }
    public Player? Player { get; private set; }

    public GameConnection(TcpClient client, GameWorld world, byte[] serverHello, GameServer server)
    {
        _client = client;
        _stream = client.GetStream();
        _world = world;
        _server = server;
        _serverHello = serverHello;
    }

    public async Task HandleClient()
    {
        try
        {
            if (!await PerformHandshake()) return;
            await GameLoop();
        }
        catch (Exception ex) { _server.Log($"Error: {ex.Message}"); }
        finally { Cleanup(); }
    }

    private async Task<bool> PerformHandshake()
    {
        var hello = await ReadExactAsync(80);
        LogDebug($"CLIENT_HELLO: {BitConverter.ToString(hello[..16]).Replace("-","").ToLower()}... ({hello.Length}B)");

        await SendAsync(HandshakeResp);
        await SendAsync(_serverHello);

        var ack = await ReadExactAsync(10);
        LogDebug($"CLIENT_ACK: opcode=0x{ack[0]:x2} len={ack[1]}");

        await SendAsync(ServerAck);

        var post = await ReadExactAsync(15);
        var ident = post.Length == 15 ? post[6..15] : post;
        PlayerNetId = BitConverter.ToUInt32(ident, 2);
        bool isCreation = ident[0] == Opcodes.IdentCreate;

        string heroName = HeroNames.GetName(PlayerNetId);
        Player = new Player(PlayerNetId, heroName);
        _world.Players[PlayerNetId] = Player;

        LogDebug($"[{(isCreation ? "CREATE" : "LOGIN")}] netid=0x{PlayerNetId:X8}");

        if (isCreation)
        {
            await DbHelper.CreateAccountAsync(PlayerNetId, Player.Name);
            Log($"Account created: {Player.Name} (0x{PlayerNetId:X8})");
        }
        else
        {
            var acct = await DbHelper.GetAccountAsync(PlayerNetId);
            if (acct != null)
            {
                Player.Name = acct.Name;
                Log($"Account loaded: {acct.Name} (Lv.{acct.Level} {acct.CharacterClass})");
            }
            await DbHelper.UpdateLastLoginAsync(PlayerNetId);
        }

        var gameState = LoadGameState(PlayerNetId, Player.Name);
        await SendAsync(gameState);
        await SendAsync(PacketBuilder.BuildHeroConfirm(PlayerNetId));

        var worldData = LoadWorldData();
        await SendAsync(worldData);
        return true;
    }

    private async Task GameLoop()
    {
        while (_client.Connected)
        {
            try
            {
                var data = await ReadExactAsync(1);
                if (data.Length == 0) break;
                _buf.Append(data);

                while (_buf.Length > 0)
                {
                    // XML scan
                    int xmlStart = -1;
                    var raw = _buf.ToArray();
                    int scanLen = Math.Min(raw.Length, 200);
                    for (int i = 0; i < scanLen; i++)
                    {
                        if (raw[i] == 0xf8) { xmlStart = i; break; }
                        if (raw[i] == 0x3c && i + 6 <= raw.Length)
                        {
                            var slice = Encoding.ASCII.GetString(raw, i + 1, Math.Min(5, raw.Length - i - 1));
                            if (slice.StartsWith("Player") || slice.StartsWith("Hotk") || slice.StartsWith("<?xml"))
                            { xmlStart = i; break; }
                        }
                    }

                    if (xmlStart > 0) { await HandlePreXml(xmlStart); continue; }
                    if (xmlStart == 0) { await HandleXmlBlob(); continue; }

                    if (_buf.Length < 2) break;
                    byte opcode = _buf.ToArray()[0];

                    if (opcode >= 0xC0) { await HandleBundle(); continue; }

                    int msgLen = _buf.ToArray()[1];
                    int msgTotal = opcode == Opcodes.TargetSelect ? Opcodes.TargetSelectSize : 2 + msgLen;
                    if (_buf.Length < msgTotal) break;

                    var packet = _buf.Consume(msgTotal);
                    await HandleMessage(opcode, msgLen, packet);
                }
            }
            catch (IOException) { break; }
            catch { break; }
        }
    }

    private async Task HandlePreXml(int xmlStart)
    {
        var preXml = _buf.Consume(xmlStart);
        int ppos = 0;
        while (ppos < preXml.Length)
        {
            if (ppos + 2 > preXml.Length) break;
            byte pop = preXml[ppos];
            int plen = preXml[ppos + 1];
            int ptotal = pop == Opcodes.TargetSelect ? Opcodes.TargetSelectSize : 2 + plen;
            if (ppos + ptotal > preXml.Length) break;
            var sub = preXml[ppos..(ppos + ptotal)];
            await HandleMessage(pop, plen, sub);
            ppos += ptotal;
        }
        await HandleXmlBlob();
    }

    private async Task HandleXmlBlob()
    {
        var raw = _buf.ToArray();
        int idx = _buf.Find(Marker);
        if (idx < 0) return;
        _buf.Consume(idx + Marker.Length);
        LogDebug($"XML blob consumed");
        await SendAsync(Keepalive);
    }

    private async Task HandleBundle()
    {
        var raw = _buf.ToArray();
        int bundleSize = raw[0];
        if (_buf.Length < bundleSize) return;
        _buf.Consume(1);
        var payload = _buf.Consume(bundleSize - 1);
        int pos = 0;
        while (pos < payload.Length)
        {
            if (pos + 2 > payload.Length) break;
            byte bop = payload[pos];
            int blen = payload[pos + 1];
            int btotal = bop == Opcodes.TargetSelect ? Opcodes.TargetSelectSize : 2 + blen;
            if (pos + btotal > payload.Length) break;
            await HandleSubMessage(payload[pos..(pos + btotal)], bop);
            pos += btotal;
        }
    }

    private async Task HandleSubMessage(byte[] data, byte opcode)
    {
        if (opcode == Opcodes.Ping && data.Length >= 6)
            await SendAsync([0x04, 0x04, data[2], data[3], data[4], data[5]]);
        else if (opcode == Opcodes.Status)
            await SendAsync(Keepalive);
        else if (opcode == Opcodes.Action && data.Length >= 19)
            await ProcessAction(data, 2);
        else if (opcode == Opcodes.SkillCast && data.Length >= 9)
            await HandleSkillCast(data);
        else if (opcode == Opcodes.TargetSelect && data.Length >= 7)
            HandleTargetSelect(data);
        else
            await SendAsync(Keepalive);
    }

    private async Task HandleMessage(byte opcode, int length, byte[] packet)
    {
        if (opcode == Opcodes.Ping)
            await SendAsync([0x04, 0x04, packet[2], packet[3], packet[4], packet[5]]);
        else if (opcode == Opcodes.Status)
            await SendAsync(Keepalive);
        else if (opcode == Opcodes.Action)
            await ProcessAction(packet, 2);
        else if (opcode == Opcodes.SkillCast)
            await HandleSkillCast(packet);
        else if (opcode == Opcodes.Entry)
            await HandleEntry();
        else if (opcode == Opcodes.TargetSelect)
            HandleTargetSelect(packet);
        else if (opcode == 0x05 || opcode == Opcodes.StateSync)
        {
            if (Player != null && length >= 4)
            {
                ushort nx = BitConverter.ToUInt16(packet, 2);
                ushort ny = BitConverter.ToUInt16(packet, 4);
                if (nx > 0 && nx < 2000 && ny > 0 && ny < 2000)
                {
                    Player.X = nx; Player.Y = ny;
                    BroadcastToNearby(PacketBuilder.BuildEntityUpdate(Player.NetId, Player.X, Player.Y));
                }
            }
            await SendAsync(Keepalive);
        }
        else
            await SendAsync(Keepalive);
    }

    private async Task ProcessAction(byte[] data, int pos)
    {
        if (pos + 17 > data.Length || Player == null) return;

        ushort skillId = BitConverter.ToUInt16(data, pos);
        uint casterNetId = BitConverter.ToUInt32(data, pos + 2);
        byte seq = (pos + 7 <= data.Length) ? data[pos + 6] : (byte)1;

        await SendAsync(Keepalive);

        if (casterNetId == Player.NetId)
        {
            var buff = Player.AddBuff(skillId);

            var subSkill = PacketBuilder.BuildSub(0x49, [0x03, 0x02, seq, 0x00]);
            var subStatus = PacketBuilder.BuildSub(0x55, [0x00]);
            var subPosB = PacketBuilder.BuildSub(0x5c, [.. BitConverter.GetBytes(-18), .. BitConverter.GetBytes(Player.NetId), 0x01, 0x00]);
            var subEffect = PacketBuilder.BuildSub(0x0c, [0x00]);
            var subEntity = PacketBuilder.BuildSub(0x14, [0x04]);
            var subState = PacketBuilder.BuildSub(0x13, [0x01, seq, 0x00, 0x01, 0x0f, 0x00, .. BitConverter.GetBytes((ushort)(Player.GetDamageMult() * 10))]);
            await SendAsync(PacketBuilder.BuildBundle(subSkill, subStatus, subPosB, subEffect, subEntity, subState));
            await SendAsync(PacketBuilder.BuildSkillAckShort(seq));
            await SendAsync(PacketBuilder.BuildStatBundle(Player.Attack, Player.Hp, Player.MaxHp, Player.Mp, Player.MaxMp, Player.Defense));
            BroadcastToNearby(PacketBuilder.BuildEntityUpdate(Player.NetId, Player.X, Player.Y));

            Log($"  BUFF: {buff?.Name} (dano x{buff?.DamageMult}, {buff?.Remaining}s)");
        }
        else
        {
            uint targetNetId = 0;
            if (pos + 11 <= data.Length)
                targetNetId = BitConverter.ToUInt32(data, pos + 7);

            Mob? target = null;

            if (targetNetId != 0)
            {
                target = _world.FindMobByNetId(targetNetId)
                      ?? _world.FindNearestEnemy(Player.X, Player.Y);
            }
            else
            {
                target = _world.FindNearestEnemy(Player.X, Player.Y);
            }

            if (target != null && target.Alive)
            {
                float skillMult = SkillMultipliers.GetValueOrDefault(skillId, 1.0f);
                int baseDmg = (int)(Player.Attack * Player.GetDamageMult() * skillMult);
                int damage = baseDmg + Random.Shared.Next(-2, 3);
                int actual = target.TakeDamage(damage);

                var dmgMsg = PacketBuilder.BuildDamage(Player.NetId, target.NetId, (ushort)actual);
                var hpMsg = PacketBuilder.BuildHpUpdate(target.NetId, target.Hp, target.MaxHp);
                await SendAsync(dmgMsg);
                await SendAsync(hpMsg);
                await SendAsync(PacketBuilder.BuildEntityUpdate(target.NetId, target.X, target.Y));
                BroadcastToNearby(dmgMsg);
                BroadcastToNearby(hpMsg);

                Log($"  COMBAT: {Player.Name} → {target.Name} {actual} dmg (skill x{skillMult})");

                if (target.Hp <= 0)
                    await HandleCombatKill(target, seq);
            }
        }
    }

    private async Task HandleCombatKill(Mob target, byte seq)
    {
        if (Player == null) return;

        target.Alive = false;
        target.DeathTime = DateTime.UtcNow;

        int xp = target.XpReward;
        int prevLevel = Player.Level;
        bool leveled = Player.GainXp(xp);

        int xpToNext = ExpSystem.GetXpToNextLevel(Player.Level);

        Log($"  KILL: {target.Name} (+{xp} XP, total {Player.Xp}/{xpToNext})");

        await SendAsync(PacketBuilder.BuildLoot(xp));
        await SendAsync(PacketBuilder.BuildXpUpdate(Player.Xp, xpToNext));
        await SendAsync(PacketBuilder.BuildEntityDespawn(target.NetId));
        BroadcastToNearby(PacketBuilder.BuildEntityDespawn(target.NetId));

        if (leveled)
        {
            Log($"  LEVEL UP! {Player.Name} → Level {Player.Level} (next: {xpToNext} XP)");
            await SendAsync(PacketBuilder.BuildLevelUp(Player.NetId, (byte)Player.Level));
            await SendAsync(PacketBuilder.BuildXpUpdate(Player.Xp, xpToNext));
            await SendAsync(PacketBuilder.BuildStatBundle(
                Player.Attack, Player.Hp, Player.MaxHp, Player.Mp, Player.MaxMp, Player.Defense));
        }
    }

    private async Task HandleEntry()
    {
        Log("  ENTRY received");

        await SendAsync(PacketBuilder.BuildHeroConfirm(PlayerNetId));

        var postEntryData = LoadPostEntryData();
        if (postEntryData != null)
        {
            var patched = (byte[])postEntryData.Clone();
            if (patched.Length >= 6)
            {
                patched[2] = (byte)(PlayerNetId & 0xff);
                patched[3] = (byte)((PlayerNetId >> 8) & 0xff);
                patched[4] = (byte)((PlayerNetId >> 16) & 0xff);
                patched[5] = (byte)((PlayerNetId >> 24) & 0xff);
            }
            await SendAsync(patched);
            Log($"  POST_ENTRY sent ({patched.Length}B, netid patched)");
        }

        var areaData = LoadAreaData();
        if (areaData != null)
            await SendAsync(areaData);

        var worldData = LoadWorldData();
        if (worldData != null)
            await SendAsync(worldData);

        if (Player != null)
        {
            int xpToNext = ExpSystem.GetXpToNextLevel(Player.Level);
            await SendAsync(PacketBuilder.BuildXpUpdate(Player.Xp, xpToNext));
            await SendAsync(PacketBuilder.BuildStatBundle(
                Player.Attack, Player.Hp, Player.MaxHp, Player.Mp, Player.MaxMp, Player.Defense));
            await SendAsync(PacketBuilder.BuildEntityUpdate(PlayerNetId, Player.X, Player.Y, 1));

            foreach (var e in _world.GetNearbyEntities(Player.X, Player.Y, 20))
            {
                if (e.NetId != PlayerNetId)
                    await SendAsync(PacketBuilder.BuildEntityUpdate(e.NetId, e.X, e.Y));
            }

            Log($"  READY: {Player.Name} Lv.{Player.Level} at ({Player.X},{Player.Y})");
        }
    }

    private void HandleTargetSelect(byte[] data)
    {
        if (data.Length < 4 || Player == null) return;

        byte typeId = data[3];
        string name = TargetTypeMap.GetValueOrDefault(typeId, $"Unknown({typeId})");

        if (typeId >= 47)
        {
            var mob = _world.FindNearestEnemy(Player.X, Player.Y, name);
            if (mob != null)
            {
                Player.TargetNetId = mob.NetId;
                Log($"  TARGET: {mob.Name} (0x{mob.NetId:X8})");
            }
            else
            {
                Player.TargetNetId = 0;
                Log($"  TARGET: no {name} found nearby");
            }
        }
        else if (typeId <= 15)
        {
            Log($"  TARGET: NPC type {typeId} ({name})");
        }
        else
        {
            Player.TargetNetId = 0;
            Log($"  TARGET: type={typeId} ({name})");
        }
    }

    private async Task HandleSkillCast(byte[] data)
    {
        if (data.Length < 9 || Player == null) return;

        ushort skillId = BitConverter.ToUInt16(data, 2);
        uint targetNetId = BitConverter.ToUInt32(data, 4);
        byte seq = data[8];

        var skill = SkillDefs.Get(skillId);

        Log($"  SKILL_CAST: {skill.Name} → target 0x{targetNetId:X8} (x{skill.DamageMult})");

        var subSkill = PacketBuilder.BuildSub(0x49, [0x03, 0x02, seq, 0x00]);
        var subStatus = PacketBuilder.BuildSub(0x55, [0x00]);
        var subPosB = PacketBuilder.BuildSub(0x5c, [.. BitConverter.GetBytes(-18), .. BitConverter.GetBytes(Player.NetId), 0x01, 0x00]);
        var subEffect = PacketBuilder.BuildSub(0x0c, [0x00]);
        var subEntity = PacketBuilder.BuildSub(0x14, [0x04]);
        var subState = PacketBuilder.BuildSub(0x13, [0x01, seq, 0x00, 0x01, 0x0f, 0x00, .. BitConverter.GetBytes((ushort)(skill.DamageMult * 10))]);
        await SendAsync(PacketBuilder.BuildBundle(subSkill, subStatus, subPosB, subEffect, subEntity, subState));
        await SendAsync(PacketBuilder.BuildSkillAckShort(seq));
        await SendAsync(PacketBuilder.BuildStatBundle(Player.Attack, Player.Hp, Player.MaxHp, Player.Mp, Player.MaxMp, Player.Defense));
        BroadcastToNearby(PacketBuilder.BuildEntityUpdate(Player.NetId, Player.X, Player.Y));

        Log($"  SKILL_OK: {skill.Name} (dano x{skill.DamageMult}, {skill.Duration}s)");
    }

    private void BroadcastToNearby(byte[] msg)
    {
        if (Player == null) return;
        foreach (var p in _world.Players.Values)
        {
            if (p.NetId != Player.NetId && p.Client != null && p.Client.Connected)
            {
                try { p.Client.GetStream().BeginWrite(msg, 0, msg.Length, null, null); } catch { }
            }
        }
    }

    private void Cleanup()
    {
        if (Player != null) _world.Players.Remove(Player.NetId);
        _stream.Close();
        _client.Close();
        _server.RemoveConnection(PlayerNetId);
        _server.Log($"Connection closed");
    }

    private async Task<byte[]> ReadExactAsync(int n) => await Task.Run(() => PacketBuilder.ReadExact(_stream, n));
    private async Task SendAsync(byte[] data) => await _stream.WriteAsync(data).ConfigureAwait(false);
    private void Log(string msg) => _server.Log(msg);
    private void LogDebug(string msg) => _server.Log(msg);
    private byte[] LoadServerHello() => _serverHello;
    private byte[] LoadGameState(uint netId, string name)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Data", "game_state_template.bin");
        if (!File.Exists(path)) return new byte[0];

        var gs = File.ReadAllBytes(path);

        // Patch netid (4 bytes LE) at all locations
        var netidBytes = BitConverter.GetBytes(netId);
        foreach (int offset in GameStateOffsets.NetIdOffsets)
        {
            if (offset + 4 <= gs.Length)
                Buffer.BlockCopy(netidBytes, 0, gs, offset, 4);
        }

        // Patch character name (length-prefixed ASCII) at name offset
        byte[] nameBytes = Encoding.ASCII.GetBytes(name);
        if (nameBytes.Length > GameStateOffsets.NameMaxLength)
            nameBytes = nameBytes[..GameStateOffsets.NameMaxLength];

        int nameLenOffset = GameStateOffsets.NameLengthOffset;
        int nameOffset = GameStateOffsets.NameOffset;
        if (nameOffset + nameBytes.Length <= gs.Length)
        {
            gs[nameLenOffset] = (byte)nameBytes.Length;
            Buffer.BlockCopy(nameBytes, 0, gs, nameOffset, nameBytes.Length);
        }

        // Patch Player id in XML if present
        byte[] idTag = Encoding.ASCII.GetBytes("id=\"");
        int xmlIdStart = -1;
        for (int i = GameStateOffsets.XmlPlayerIdOffset; i < gs.Length - idTag.Length; i++)
        {
            bool match = true;
            for (int j = 0; j < idTag.Length; j++)
            {
                if (gs[i + j] != idTag[j]) { match = false; break; }
            }
            if (match) { xmlIdStart = i; break; }
        }
        if (xmlIdStart >= 0)
        {
            xmlIdStart += 4;
            int xmlIdEnd = (byte)'"';
            int searchEnd = Math.Min(xmlIdStart + 32, gs.Length);
            for (int i = xmlIdStart; i < searchEnd; i++)
            {
                if (gs[i] == (byte)'"')
                { xmlIdEnd = i; break; }
            }
            byte[] pidStr = Encoding.ASCII.GetBytes(netId.ToString());
            int copyLen = Math.Min(pidStr.Length, xmlIdEnd - xmlIdStart);
            Buffer.BlockCopy(pidStr, 0, gs, xmlIdStart, copyLen);
            for (int i = xmlIdStart + copyLen; i < xmlIdEnd; i++)
                gs[i] = 0x20;
        }

        return gs;
    }

    private static class GameStateOffsets
    {
        public static readonly int[] NetIdOffsets = [0x01F3, 0x26FC, 0x5035, 0x6293];
        public const int NameLengthOffset = 0x01E5;
        public const int NameOffset = 0x01E6;
        public const int NameMaxLength = 32;
        public const int XmlPlayerIdOffset = 0x5C3C;
    }
    private byte[] LoadWorldData()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Data", "world_tutorial.bin");
        return File.Exists(path) ? File.ReadAllBytes(path) : new byte[0];
    }
    private byte[] LoadAreaData()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Data", "entry_area_data.bin");
        return File.Exists(path) ? File.ReadAllBytes(path) : new byte[0];
    }
    private byte[]? LoadPostEntryData()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Data", "post_entry_data.bin");
        return File.Exists(path) ? File.ReadAllBytes(path) : null;
    }
}
