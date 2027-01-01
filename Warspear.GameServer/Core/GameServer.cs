using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using Warspear.Common.Database;
using Warspear.Common.Net;
using Warspear.Common.Protocol;

namespace Warspear.GameServer.Core;

/// <summary>
/// Maquina de estados do handshake (port de wsserver/net/server.py::Handshake).
/// </summary>
internal sealed class HandshakeMachine
{
    private const byte GREETING_PID = 0;
    private const byte CHALLENGE_PID = 1;
    private const byte LOGIN_ACK_PID = 125;

    private static readonly byte[] Greeting = Wire.Frame(GREETING_PID, new byte[] { 0x03, 0x02, 0x0d, 0x07 });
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

        return true; // ja concluido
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
/// Port fiel de wsserver/net/server.py + wsserver/net/handlers.py (handlers basicos).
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
    public event Action<string>? OnLog;

    public GameServer(int port = 15103)
    {
        Port = port;
        _listener = new TcpListener(IPAddress.Any, port);
        _listener.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);

        RegisterHandlers();
    }

    private void RegisterHandlers()
    {
        // Handlers basicos de mundo (port de wsserver/net/handlers.py)
        _registry.Register(2, TimeRequestAsync);      // C->S id=2 -> S->C id=4 (time)
        _registry.Register(3, ClientTickAsync);       // C->S id=3 (tick cliente)
        _registry.Register(7, TransitionRequestAsync); // C->S id=7 (mudanca de area)
        _registry.Register(8, PlayerWalkAsync);       // C->S id=8 (andar)
        _registry.Register(12, CastSkillAsync);       // C->S id=12 (cast skill)
        _registry.Register(54, EnterMapAckAsync);     // C->S id=54 (ack entrada mapa)
        // TODO: 19, 20, 26, 29, 55, 73, 85, 86, 92, 97, 102, 134, 345, 430, 492, 595...
    }

    public async Task StartAsync()
    {
        _listener.Start();
        Log($"GameServer (REAL protocol) started on port {Port}");

        // Accept loop
        _ = AcceptLoopAsync(_cts.Token);

        // Keepalive global nao necessario: cada conexao tem o seu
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
                    RemoteEndPoint = client.RemoteEndPoint!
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
            await SendAsync(conn, Greeting);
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
            lock (_connectionsLock)
                _connections.Remove(conn.Identity);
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

        // Fallback: deriva netid do IP (CRC32)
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
        // C->S id=9: [u16 level][u16 unk18][u8 class][u8 extra][u8 name_len][nome]
        if (payload.Length < 7)
        {
            Log($"{conn.Peer} id=9 too short: {payload.Length}B");
            return;
        }

        // Retry: reenvia o mesmo record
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

        // account_id vem do session_store (IP -> account_id do master id=53)
        string ip = conn.RemoteEndPoint is IPEndPoint ep ? ep.Address.ToString() : conn.Peer;
        uint? accountId = SessionStore.LookupAccount(ip);

        // magic = u16(level) + u8(class) + 00 + u8(extra) + 08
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
        // Garante conta
        var acct = await AccountStore.EnsureAccountAsync(conn.Identity, conn.Name);
        conn.Name = acct.Username;

        // Busca personagem (pode nao existir se acabou de criar)
        var ch = await AccountStore.GetCharacterByNetIdAsync(conn.Identity);
        int level = ch?.Level ?? 1;
        int classId = ch?.ClassId ?? 1;

        conn.State = ConnState.InWorld;

        // Bootstrap hibrido
        var template = LoadBootstrapTemplate();
        var officialPath = Fresh.OfficialPath(classId);
        var official = File.Exists(officialPath) ? File.ReadAllBytes(officialPath) : template;

        var bootstrap = Fresh.BuildFreshBootstrap(
            template, official,
            conn.Identity, conn.Name!,
            level, classId,
            0, 0, // apparencia, extra - defaults
            1); // unk18

        await SendAsync(conn, bootstrap);
        conn.HasSentBootstrap = true;

        Log($"{conn.Peer} bootstrap sent ({bootstrap.Length}B) netid={conn.Identity} name={conn.Name} lvl={level} cls={classId}");

        // Keepalive por conexao
        _ = Keepalive.RunAsync(data => SendAsync(conn, data), _cts.Token);
    }

    private static byte[] LoadBootstrapTemplate()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "data", "bootstrap_login.bin");
        path = Path.GetFullPath(path);
        return File.Exists(path) ? File.ReadAllBytes(path) : Array.Empty<byte>();
    }

    // ------------------------------------------------------------------
    // Handlers basicos (stubs - implementacao completa na Fase 3/4)
    // ------------------------------------------------------------------

    private async ValueTask TimeRequestAsync(ConnectionContext ctx, byte[] payload)
    {
        // C->S id=2 -> S->C id=4 (server time ms)
        await SendAsync(ctx, Keepalive.TimeReply());
    }

    private async ValueTask ClientTickAsync(ConnectionContext ctx, byte[] payload)
    {
        // C->S id=3 (tick do cliente) - apenas log
    }

    private async ValueTask TransitionRequestAsync(ConnectionContext ctx, byte[] payload)
    {
        // C->S id=7 (mudanca de area) - [u8 x][u8 y][u24 triplet BE]
        // TODO: implementar transicao real (handler 7613 do Python)
        Log($"{ctx.Peer} transition request: {ByteArrayToHex(payload)}");
    }

    private async ValueTask PlayerWalkAsync(ConnectionContext ctx, byte[] payload)
    {
        // C->S id=8 (andar)
        Log($"{ctx.Peer} walk: {ByteArrayToHex(payload)}");
    }

    private async ValueTask CastSkillAsync(ConnectionContext ctx, byte[] payload)
    {
        // C->S id=12 (cast skill) - 17B: [u8 tx][u8 ty][u32 ent LE][u16 skill LE][u8 tipo][u24 triplet][u32][u8]
        if (payload.Length >= 8)
        {
            ushort skill = BinaryPrimitives.ReadUInt16LittleEndian(payload.AsSpan(6));
            Log($"{ctx.Peer} cast skill={skill} payload={ByteArrayToHex(payload)}");
        }
    }

    private async ValueTask EnterMapAckAsync(ConnectionContext ctx, byte[] payload)
    {
        // C->S id=54 (ack entrada no mapa)
        Log($"{ctx.Peer} enter map ack");
    }

    // ------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------

    private async ValueTask SendAsync(ConnectionContext conn, byte[] data)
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

    private void Log(string msg) => OnLog?.Invoke($"[{DateTime.Now:HH:mm:ss}] {msg}");
}
}