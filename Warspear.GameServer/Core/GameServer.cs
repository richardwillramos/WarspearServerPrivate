using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using Warspear.Common.Database;
using Warspear.Common.Game;
using Warspear.Common.Net;
using Warspear.Common.Protocol;
using Warspear.GameServer.Handlers;

namespace Warspear.GameServer.Core;

/// <summary>
/// Maquina de estados do handshake (port de wsserver/net/server.py::Handshake).
/// </summary>
internal sealed class HandshakeMachine
{
    private const byte GREETING_PID = 0;
    private const byte CHALLENGE_PID = 1;
    private const byte LOGIN_ACK_PID = 125;

    public static readonly byte[] Greeting = Wire.Frame(GREETING_PID, new byte[] { 0x03, 0x02, 0x0d, 0x07 });
    private static readonly byte[] Challenge = Wire.Frame(CHALLENGE_PID,
        new byte[] { 0x02 }.Concat(new byte[8]).Concat(Wire.WriteVarint(240)).Concat(new byte[240]).ToArray());
    private static readonly byte[] LoginAck = Wire.Frame(LOGIN_ACK_PID, new byte[] { 0x00, 0x00 });

    private enum Stage { Hello, Mac, Done }
    private Stage _stage = Stage.Hello;
    private readonly HashSet<int> _helloSeen = new();

    /// <summary>Processa frame C->S. True = handshake concluido.</summary>
    public async ValueTask<bool> FeedAsync(Func<byte[], ValueTask> write, int pid, byte[] payload)
    {
        if (_stage == Stage.Hello)
        {
            if (pid != 85 && pid != 0)
                return false;

            _helloSeen.Add(pid);
            if (_helloSeen.Contains(85) && _helloSeen.Contains(0))
            {
                await write(Challenge);
                _stage = Stage.Mac;
            }
            return false;
        }

        if (_stage == Stage.Mac)
        {
            if (pid == CHALLENGE_PID && payload.Length == 8)
            {
                await write(LoginAck);
                _stage = Stage.Done;
                return true;
            }
            return false;
        }

        return true;
    }
}

/// <summary>
/// GameServer com protocolo REAL do Warspear 13.7.2.
///
/// Fluxo (notebook §1.2/§2.7/§2.8):
///   1. conecta -> greeting S->C id=0 `03020d07`
///   2. cliente -> C->S id=85 (hello) + id=0 (nonce)
///   3. servidor -> S->C id=1 desafio (251B)
///   4. cliente -> C->S id=1 MAC (8B, nao verificado)
///   5. servidor -> S->C id=125 `0000` (ack)
///   6. cliente -> C->S id=10 IDENT (netid, lang)
///   7. servidor -> bootstrap hibrido (Fresh.BuildFreshBootstrap) + keepalive
///   8. mundo: handlers via Registry
///
/// Port fiel de wsserver/net/server.py + wsserver/net/handlers.py + wsserver/net/world.py.
/// </summary>
public sealed class GameServer
{
    private readonly TcpListener _listener;
    private readonly FrameSplitter _splitter = new();
    private readonly Registry _registry = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly Dictionary<uint, ConnectionContext> _connections = new();
    private readonly object _connectionsLock = new();

    public int Port { get; }
    public GameWorld World { get; } = new();
    public int PlayerCount => _connections.Count;
    public event Action<string>? OnLog;

    // Spawn do heroi extraido do id=7 do bootstrap (template)
    private (int x, int y, int triplet)? _bootstrapSpawn;

    public GameServer(int port = 15103)
    {
        Port = port;
        _listener = new TcpListener(IPAddress.Any, port);
        _listener.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);

        RegisterHandlers();
    }

    private void RegisterHandlers()
    {
        // Handlers de mundo
        _registry.Register(2, WorldHandlers.TimeRequestAsync);
        _registry.Register(3, WorldHandlers.ClientTickAsync);
        _registry.Register(5, WorldHandlers.TimeSyncAsync);      // C->S id=5 (time sync)
        _registry.Register(7, WorldHandlers.TransitionRequestAsync);
        _registry.Register(8, WorldHandlers.PlayerWalkAsync);
        _registry.Register(12, WorldHandlers.CastSkillAsync);
        _registry.Register(35, WorldHandlers.TalentRequestAsync);
        _registry.Register(36, WorldHandlers.Unknown36Async);
        _registry.Register(54, WorldHandlers.EnterMapAckAsync);
    }

    public async Task StartAsync()
    {
        _listener.Start();
        Log($"GameServer (REAL protocol) started on port {Port}");

        _ = AcceptLoopAsync(_cts.Token);
        _ = AiTickLoopAsync(_cts.Token);
        _ = SaveTickLoopAsync(_cts.Token);

        await Task.Delay(Timeout.Infinite, _cts.Token);
    }

    public void Stop()
    {
        _cts.Cancel();
        _listener.Stop();
        lock (_connectionsLock)
        {
            foreach (var conn in _connections.Values)
                conn.Socket.Close();
            _connections.Clear();
        }
        Log("GameServer stopped");
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var client = await _listener.AcceptSocketAsync(ct);
                var conn = new ConnectionContext
                {
                    Socket = client,
                    RemoteEndPoint = client.RemoteEndPoint!,
                    Server = this
                };
                lock (_connectionsLock)
                    _connections[conn.Identity] = conn;

                Log($"Connection from {conn.Peer}");
                _ = HandleClientAsync(conn, ct);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) { Log($"Accept error: {ex.Message}"); }
        }
    }

    private async Task HandleClientAsync(ConnectionContext conn, CancellationToken ct)
    {
        var hs = new HandshakeMachine();
        var buffer = new byte[65536];
        CancellationTokenSource? identCts = null;

        try
        {
            conn.State = ConnState.Handshake;
            await SendAsync(conn, HandshakeMachine.Greeting);
            Log($"{conn.Peer} -> greeting id=0");

            while (!ct.IsCancellationRequested && conn.Socket.Connected)
            {
                int read;
                try
                {
                    read = await conn.Socket.ReceiveAsync(buffer, SocketFlags.None, ct);
                }
                catch (OperationCanceledException) { break; }
                catch (SocketException) { break; }

                if (read == 0)
                    break;

                var frames = _splitter.Feed(buffer.AsSpan(0, read));
                foreach (var frame in frames)
                {
                    int pid = Wire.SplitFrame(frame, out int payloadOffset, out int payloadSize);
                    var payload = frame.AsSpan(payloadOffset, payloadSize).ToArray();
                    Log($"{conn.Peer} <- id={pid} size={payload.Length} head={ByteArrayToHex(payload, 24)}");

                    if (conn.State == ConnState.Handshake)
                    {
                        bool done = await hs.FeedAsync(data => SendAsync(conn, data), pid, payload);
                        if (done)
                        {
                            conn.State = ConnState.Authenticated;
                            identCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                            _ = IdentFallbackAsync(conn, identCts.Token);
                        }
                    }
                    else if (conn.State == ConnState.Authenticated)
                    {
                        if (pid == 10) // IDENT
                        {
                            var (netid, lang) = Identity.ParseIdent(payload);
                            conn.Identity = netid;
                            conn.Lang = lang;
                            Log($"{conn.Peer} IDENT netid={netid} lang={lang}");

                            identCts?.Cancel();
                            await EnterWorldAsync(conn);
                        }
                        else if (pid == 9) // Criação de personagem (ANTES do IDENT)
                        {
                            await CreateCharacterAsync(conn, payload);
                        }
                        else
                        {
                            Log($"{conn.Peer} id={pid} ignored (awaiting IDENT)");
                        }
                    }
                    else if (conn.State == ConnState.InWorld)
                    {
                        // Registra writer para broadcast
                        World.Writers.Register(conn.Identity, data => SendAsync(conn, data));
                        await _registry.DispatchAsync(conn, pid, payload);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Log($"Error in {conn.Peer}: {ex}");
        }
        finally
        {
            identCts?.Cancel();
            World.Writers.Unregister(conn.Identity);
            lock (_connectionsLock)
                _connections.Remove(conn.Identity);
            World.RemovePlayer(conn.Identity);
            conn.State = ConnState.Closed;
            conn.Socket.Close();
            Log($"Connection closed: {conn.Peer}");
        }
    }

    private async Task IdentFallbackAsync(ConnectionContext conn, CancellationToken ct)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(5), ct);
        }
        catch (OperationCanceledException) { return; }

        if (conn.State != ConnState.Authenticated)
            return;

        string ip = conn.RemoteEndPoint is IPEndPoint ep ? ep.Address.ToString() : conn.Peer;
        uint netid = (uint)(Crc32(ip) & 0x7FFFFFFF);
        Log($"{conn.Peer} no IDENT after 5s; fallback netid={netid}");

        conn.Identity = netid;
        conn.Lang = null;
        await EnterWorldAsync(conn);
    }

    private static uint Crc32(string s)
    {
        uint crc = 0xFFFFFFFF;
        foreach (byte b in System.Text.Encoding.ASCII.GetBytes(s))
        {
            crc ^= b;
            for (int i = 0; i < 8; i++)
                crc = (crc >> 1) ^ (0xEDB88320 * (crc & 1));
        }
        return ~crc;
    }

    private async Task CreateCharacterAsync(ConnectionContext conn, byte[] payload)
    {
        if (payload.Length < 7)
        {
            Log($"{conn.Peer} id=9 too short: {payload.Length}B");
            return;
        }

        if (conn.CreatedRecord != null)
        {
            await SendAsync(conn, Wire.Frame(6, conn.CreatedRecord));
            await SendAsync(conn, Wire.Frame(125, new byte[] { 0x00, 0x00 }));
            Log($"{conn.Peer} id=9 retry -> resend id=6 netid={conn.CreatedNetId}");
            return;
        }

        ushort level = BinaryPrimitives.ReadUInt16LittleEndian(payload);
        ushort unk18 = BinaryPrimitives.ReadUInt16LittleEndian(payload.AsSpan(2));
        byte classId = payload[4];
        byte extra = payload[5];
        byte nameLen = payload[6];

        if (7 + nameLen > payload.Length)
        {
            Log($"{conn.Peer} id=9 name_len={nameLen} > payload");
            return;
        }

        string name = System.Text.Encoding.ASCII.GetString(payload, 7, nameLen).Trim();
        if (string.IsNullOrEmpty(name))
        {
            Log($"{conn.Peer} id=9 empty name");
            return;
        }
        name = name[..Math.Min(16, name.Length)];

        string ip = conn.RemoteEndPoint is IPEndPoint ep ? ep.Address.ToString() : conn.Peer;
        uint? accountId = SessionStore.LookupAccount(ip);

        var magic = CharRecord.NewCharMagic(level, classId, extra);

        var ch = await AccountStore.CreateCharacterAsync(
            name, accountId, level, classId,
            CharRecord.NewAppearance, magic, CharRecord.NewPromotion, unk18);

        conn.CreatedNetId = ch.NetId;
        conn.CreatedRecord = CharRecord.BuildCharRecord(
            ch.NetId, name, level, unk18,
            DateTime.Now.Year, DateTime.Now.Month, DateTime.Now.Day,
            DateTime.Now.Hour, DateTime.Now.Minute, DateTime.Now.Second,
            CharRecord.NewAppearance, magic, CharRecord.NewPromotion);

        await SendAsync(conn, Wire.Frame(6, conn.CreatedRecord));
        await SendAsync(conn, Wire.Frame(125, new byte[] { 0x00, 0x00 }));

        Log($"{conn.Peer} id=9 created {name} netid={ch.NetId} account_id={accountId} class={classId} unk18={unk18}");
    }

    private async Task EnterWorldAsync(ConnectionContext conn)
    {
        // 1. Busca o character pelo netid (já veio no IDENT)
        var ch = await AccountStore.GetCharacterByNetIdAsync(conn.Identity);

        uint? accountId = ch?.AccountId;

        // 2. Se não tem character, tenta derivar account_id do netid (ws_genesis: netid = 7000000 + account_id)
        if (!accountId.HasValue && conn.Identity >= 7000000)
        {
            accountId = conn.Identity - 7000000;
        }

        // 3. Se ainda não tem, cai no session store (fluxo master login → id=53)
        if (!accountId.HasValue)
        {
            string ip = conn.RemoteEndPoint is IPEndPoint ep ? ep.Address.ToString() : conn.Peer;
            accountId = SessionStore.LookupAccount(ip);
        }

        // 4. Ensure account exists
        var acct = accountId.HasValue
            ? await AccountStore.EnsureAccountAsync(accountId.Value, conn.Name)
            : await AccountStore.EnsureAccountAsync(conn.Identity, conn.Name);
        conn.Name = acct.Username;

        // 5. Link character to account_id if we derived it
        if (accountId.HasValue && ch == null)
        {
            await AccountStore.SetAccountIdForNetIdAsync(conn.Identity, accountId.Value);
        }

        // 6. Se não tinha character, busca de novo
        if (ch == null)
            ch = await AccountStore.GetCharacterByNetIdAsync(conn.Identity);

        // IMPORTANTE: usar o nome do CHARACTER (do id=9), não o da conta
        if (ch != null)
            conn.Name = ch.Name;
        // IMPORTANTE: usar o nome do CHARACTER (do id=9), não o da conta
        if (ch != null)
            conn.Name = ch.Name;
        int level = ch?.Level ?? 1;
        int classId = ch?.ClassId ?? 1;

        conn.State = ConnState.InWorld;

        // Bootstrap híbrido
        var template = LoadBootstrapTemplate();
        var officialPath = Fresh.OfficialPath(classId);
        var official = File.Exists(officialPath) ? File.ReadAllBytes(officialPath) : template;

        var bootstrap = Fresh.BuildFreshBootstrap(
            template, official,
            conn.Identity, conn.Name!,
            level, classId,
            0, 0, 1);

        await SendAsync(conn, bootstrap);
        conn.HasSentBootstrap = true;

        // Extrai spawn do id=7 interno do bootstrap (se ainda não tem)
        if (_bootstrapSpawn == null)
            _bootstrapSpawn = FindBootstrapSpawn(bootstrap);

        int sx = _bootstrapSpawn?.x ?? 27;
        int sy = _bootstrapSpawn?.y ?? 13;
        int area = _bootstrapSpawn?.triplet ?? 0x7a6f80;

        // Registra player no mundo
        var ent = World.AddPlayer(conn.Identity, conn.Identity, sx, sy);
        ent.Area = area;
        ent.Level = level;
        ent.AttackPower = 10 + 10 * level;
        World.Writers.Register(conn.Identity, data => SendAsync(conn, data));

        // Inicializa entidades do bootstrap (uma única vez)
        if (!World.HasBootstrap)
        {
            World.HasBootstrap = true;
            await InitEntitiesFromBootstrap(template);
        }

        Log($"{conn.Peer} bootstrap sent ({bootstrap.Length}B) netid={conn.Identity} name={conn.Name} lvl={level} cls={classId} spawn=({sx},{sy}) area=0x{area:X6}");

        // Keepalive por conexao
        _ = Keepalive.RunAsync(data => SendAsync(conn, data), _cts.Token);
    }

    private static byte[] LoadBootstrapTemplate()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "data", "bootstrap_login.bin");
        path = Path.GetFullPath(path);
        return File.Exists(path) ? File.ReadAllBytes(path) : Array.Empty<byte>();
    }

    private (int x, int y, int triplet)? FindBootstrapSpawn(byte[] data)
    {
        try
        {
            var frames = Wire.ParseFrames(data);
            foreach (var (pid, payload) in frames)
            {
                if (pid == 492)
                {
                    try
                    {
                        var inner = Wire.ParseFrames(Wire.Unpack492(payload));
                        foreach (var (ipid, ipayload) in inner)
                        {
                            if (ipid == 7 && ipayload.Length >= 8)
                            {
                                int triplet = (ipayload[3] << 16) | (ipayload[4] << 8) | ipayload[5];
                                return (ipayload[6], ipayload[7], triplet);
                            }
                        }
                    }
                    catch { }
                }
                else if (pid == 7 && payload.Length >= 8)
                {
                    int triplet = (payload[3] << 16) | (payload[4] << 8) | payload[5];
                    return (payload[6], payload[7], triplet);
                }
            }
        }
        catch (Exception ex)
        {
            Log($"Bootstrap spawn not found: {ex}");
        }
        return null;
    }

    private async Task InitEntitiesFromBootstrap(byte[] bootstrap)
    {
        Log("[BOOTSTRAP] Parsing entities from bootstrap...");
        int count = 0;

        var frames = Wire.ParseFrames(bootstrap);
        var spawnFrames = new List<byte[]>();

        // Coleta todos id=26 (recursivo em blobs 492)
        void Walk(List<(int pid, byte[] payload)> fr)
        {
            foreach (var (pid, pay) in fr)
            {
                if (pid == 492)
                {
                    try { Walk(Wire.ParseFrames(Wire.Unpack492(pay))); }
                    catch { }
                }
                else if (pid == 26 && pay.Length >= 14)
                {
                    spawnFrames.Add(pay);
                }
            }
        }
        Walk(frames);

        // Classifica templates
        var tipos = GameWorld.ClassifySpawns(spawnFrames);

        // Área oficial do bootstrap (para safe area)
        int area = _bootstrapSpawn?.triplet ?? 0x7a6f80;
        World.OfficialAreas.Add(area);
        World.SafeAreas.Add(area);

        foreach (var payload in spawnFrames)
        {
            try
            {
                int tmpl = BinaryPrimitives.ReadUInt16LittleEndian(payload);
                uint netid = BinaryPrimitives.ReadUInt32LittleEndian(payload.AsSpan(2));
                float speed = BinaryPrimitives.ReadSingleLittleEndian(payload.AsSpan(6));
                int x = payload[10];
                int y = payload[11];
                int px = payload[12];
                int py = payload[13];
                int hp = BinaryPrimitives.ReadUInt16LittleEndian(payload.AsSpan(22));
                int maxhp = BinaryPrimitives.ReadUInt16LittleEndian(payload.AsSpan(24));

                var etype = tipos.GetValueOrDefault(tmpl, "npc");
                EntityType type = etype switch { "mob" => EntityType.Mob, "npc" => EntityType.NPC, _ => EntityType.StaticObject };

                var ent = World.AddEntityFromBootstrap(netid, x, y, type, px, py, area);
                ent.TemplateId = tmpl;
                ent.Speed = speed;
                ent.MaxHp = maxhp;
                ent.Hp = Math.Min(hp, maxhp);
                World.ApplyMobStats(ent);

                count++;
            }
            catch { }
        }

        Log($"[BOOTSTRAP] Entities loaded: {count} (areas: {string.Join(",", World.OfficialAreas.Select(a => $"0x{a:X6}"))})");
    }

    // ------------------------------------------------------------------
    // AI Tick Loop (mobs) - port de server.py::AiTickLoop
    // ------------------------------------------------------------------
    private async Task AiTickLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(2000, ct); // 2s tick

                foreach (var mob in World.Mobs.Values.ToList())
                {
                    if (!mob.Alive)
                    {
                        if ((DateTime.UtcNow - mob.DeathTime).TotalSeconds >= mob.RespawnTime)
                            mob.Reset();
                        continue;
                    }

                    if (mob.State == "idle")
                    {
                        // Procura player no aggro radius
                        foreach (var player in World.Players.Values)
                        {
                            if (!player.Alive) continue;
                            if (player.Area != mob.Area) continue;
                            if (World.SafeAreas.Contains(mob.Area)) continue; // safe area = sem aggro

                            if (mob.DistanceTo(player) <= mob.AggroRadius)
                            {
                                mob.Target = player;
                                mob.State = "chase";
                                break;
                            }
                        }
                    }
                    else if (mob.State == "chase" && mob.Target != null && mob.Target.Alive)
                    {
                        double dist = mob.DistanceTo(mob.Target);
                        if (dist > mob.LeashRadius || mob.Target.Area != mob.Area)
                        {
                            mob.State = "return";
                            mob.Target = null;
                        }
                        else if (dist <= 2)
                        {
                            mob.State = "attack";
                        }
                        else
                        {
                            // Move towards target
                            int dx = mob.Target.X - mob.X;
                            int dy = mob.Target.Y - mob.Y;
                            int d = Math.Max((int)dist, 1);
                            mob.X = (ushort)(mob.X + dx / d * 3);
                            mob.Y = (ushort)(mob.Y + dy / d * 3);

                            // Broadcast position update (id=19)
                            var frame19 = Wire.Frame(19, new byte[] {
                                (byte)mob.X, (byte)mob.Y,
                                (byte)(mob.NetId & 0xFF), (byte)((mob.NetId >> 8) & 0xFF),
                                (byte)((mob.NetId >> 16) & 0xFF), (byte)((mob.NetId >> 24) & 0xFF),
                                (byte)mob.LastSentX, (byte)mob.LastSentY
                            });
                            await World.Writers.SendToAreaAsync(mob.Area, frame19);
                        }
                    }
                    else if (mob.State == "attack" && mob.Target != null && mob.Target.Alive)
                    {
                        double dist = mob.DistanceTo(mob.Target);
                        if (dist > 3)
                        {
                            mob.State = "chase";
                        }
                        else if ((DateTime.UtcNow - mob.LastAttackTime).TotalSeconds >= mob.AttackSpeed)
                        {
                            mob.LastAttackTime = DateTime.UtcNow;
                            int dmg = Math.Max(1, mob.AttackPower - 5);
                            int actual = mob.Target.TakeDamage(dmg);

                            // S->C id=55 (HP update)
                            var hpUpdate = new byte[8];
                            BinaryPrimitives.WriteUInt32LittleEndian(hpUpdate.AsSpan(0), mob.Target.NetId);
                            BinaryPrimitives.WriteUInt16LittleEndian(hpUpdate.AsSpan(4), (ushort)mob.Target.Hp);
                            BinaryPrimitives.WriteUInt16LittleEndian(hpUpdate.AsSpan(6), (ushort)mob.Target.MaxHp);
                            await World.Writers.SendToAreaAsync(mob.Area, Wire.Frame(55, hpUpdate));

                            if (!mob.Target.Alive)
                            {
                                await HandleMobKillPlayerAsync(mob, mob.Target);
                            }
                        }
                    }
                    else if (mob.State == "return")
                    {
                        int dx = mob.SpawnX - mob.X;
                        int dy = mob.SpawnY - mob.Y;
                        double dist = Math.Sqrt(dx * dx + dy * dy);
                        if (dist < 2)
                        {
                            mob.State = "idle";
                            mob.Hp = mob.MaxHp;
                        }
                        else
                        {
                            mob.X = (ushort)(mob.X + (int)(dx / dist * 3));
                            mob.Y = (ushort)(mob.Y + (int)(dy / dist * 3));

                            var frame19 = Wire.Frame(19, new byte[] {
                                (byte)mob.X, (byte)mob.Y,
                                (byte)(mob.NetId & 0xFF), (byte)((mob.NetId >> 8) & 0xFF),
                                (byte)((mob.NetId >> 16) & 0xFF), (byte)((mob.NetId >> 24) & 0xFF),
                                (byte)mob.LastSentX, (byte)mob.LastSentY
                            });
                            await World.Writers.SendToAreaAsync(mob.Area, frame19);
                        }
                    }
                }
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) { Log($"AI tick error: {ex.Message}"); }
        }
    }

    private async Task HandleMobKillPlayerAsync(Entity mob, Entity player)
    {
        // S->C id=85 (death anim)
        var deathAnim = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(deathAnim, player.NetId);
        await World.Writers.SendToAreaAsync(player.Area, Wire.Frame(85, deathAnim));

        // S->C id=97 (remove)
        var remove = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(remove, player.NetId);
        await World.Writers.SendToAreaAsync(player.Area, Wire.Frame(97, remove));

        // Respawn player no spawn point
        player.Hp = player.MaxHp;
        player.X = player.SpawnX;
        player.Y = player.SpawnY;
        player.State = "idle";

        // TODO: penalty de morte
    }

    // ------------------------------------------------------------------
    // Save Tick Loop (persistência periódica)
    // ------------------------------------------------------------------
    private async Task SaveTickLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(30), ct);

                foreach (var player in World.Players.Values)
                {
                    try
                    {
                        await AccountStore.UpdateCharacterAsync(new CharacterRow
                        {
                            NetId = player.NetId,
                            Level = player.Level,
                            Xp = 0, // TODO: XP real
                            X = player.X,
                            Y = player.Y,
                            MapId = player.Area,
                            Hp = player.Hp,
                            Mp = 100 // TODO: MP real
                        });
                    }
                    catch { }
                }
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) { Log($"Save tick error: {ex.Message}"); }
        }
    }

    // ------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------
    public async ValueTask SendAsync(ConnectionContext conn, byte[] data)
    {
        try
        {
            await conn.Socket.SendAsync(data, SocketFlags.None);
        }
        catch (Exception ex)
        {
            Log($"Send error to {conn.Peer}: {ex.Message}");
        }
    }

    private static string ByteArrayToHex(byte[] data, int maxLen = 32)
    {
        int len = Math.Min(data.Length, maxLen);
        return Convert.ToHexString(data, 0, len).ToLower();
    }

    public void Log(string msg) => OnLog?.Invoke($"[{DateTime.Now:HH:mm:ss}] {msg}");
}