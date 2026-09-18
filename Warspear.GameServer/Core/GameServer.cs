using System.Net.Sockets;
using System.Net;
using Warspear.Common.Protocol;
using Warspear.Common.Entities;
using Warspear.Common.Game;
using Warspear.Common.Database;

namespace Warspear.GameServer.Core;

public class GameServer
{
    private readonly TcpListener _listener;
    private readonly GameWorld _world;
    private readonly Dictionary<uint, GameConnection> _connections = new();
    private bool _running;
    private readonly byte[] _serverHello;

    public int Port { get; }
    public int PlayerCount => _connections.Count;
    public GameWorld World => _world;
    public bool IsRunning => _running;
    public DbClient Db { get; } = new();

    public event Action<string>? OnLog;

    public GameServer(int port = 15103)
    {
        Port = port;
        _world = new GameWorld();
        _listener = new TcpListener(IPAddress.Any, port);
        // Allow address reuse so server can restart without waiting for old sockets to time out
        _listener.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        _serverHello = LoadServerHello();
    }

    private byte[] LoadServerHello()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Data", "server_hello.bin");
        return File.Exists(path) ? File.ReadAllBytes(path)
            : [0x01, 0xfb, 0x01, .. new byte[251], 0x05, 0x04, 0x00, 0x00, 0x00, 0x00];
    }

    public async Task StartAsync()
    {
        _running = true;

        Log("Connecting to DBServer (timeout 3s)...");
        bool dbOk = false;
        try
        {
            dbOk = await Db.ConnectAsync();
        }
        catch (Exception ex)
        {
            Log($"DBServer connection error: {ex.Message}");
        }

        if (!dbOk)
            Log("DBServer not available, running standalone");
        else
            Log("Connected to DBServer");

        if (dbOk)
        {
            var config = await Db.SendRequestAsync("get_server_config");
            if (config != null && !config.Value.TryGetProperty("error", out _))
            {
                var cfg = System.Text.Json.JsonSerializer.Deserialize<ServerConfig>(config.Value.GetRawText());
                if (cfg != null)
                {
                    var bracketsResp = await Db.SendRequestAsync("get_exp_brackets");
                    var brackets = bracketsResp != null
                        ? System.Text.Json.JsonSerializer.Deserialize<List<ExpBracket>>(bracketsResp.Value.GetRawText()) ?? new()
                        : new();
                    ExpSystem.LoadConfig(cfg, brackets);
                    Log($"Exp loaded: MaxLv={cfg.MaxLevel}, Mult={cfg.GlobalExpMultiplier}x, Double={cfg.DoubleXpRate}x");
                }
            }

            try
            {
                var levelXpResp = await Db.SendRequestAsync("get_level_xp");
                if (levelXpResp != null && !levelXpResp.Value.TryGetProperty("error", out _))
                {
                    var entries = System.Text.Json.JsonSerializer.Deserialize<List<LevelXpEntry>>(levelXpResp.Value.GetRawText());
                    if (entries != null && entries.Count > 0)
                    {
                        ExpSystem.LoadLevelXpTable(entries);
                        Log($"Level XP table loaded from DBServer: {entries.Count} entries");
                    }
                }
            }
            catch { }
        }

        var levelXpPath = Path.Combine(AppContext.BaseDirectory, "Data", "level_xp_table.txt");
        if (File.Exists(levelXpPath))
        {
            var entries = DbHelper.LoadLevelXpFromTxt(levelXpPath);
            if (entries.Count > 0)
            {
                ExpSystem.LoadLevelXpTable(entries);
                Log($"Level XP table loaded from TXT: {entries.Count} entries");
            }
        }
        else
        {
            Log("level_xp_table.txt not found, using default XP curve");
        }

        HeroNames.Load(AppContext.BaseDirectory + "/Data");
        Log("Hero names config loaded");

        LoadMobsFromNPCGener();

        _listener.Start();
        Log($"GameServer started on port {Port}");
        _ = Task.Run(AcceptLoop);
        _ = Task.Run(AiTickLoop);
    }

    private void LoadMobsFromNPCGener()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Data", "NPCGener.txt");
        if (!File.Exists(path))
        {
            Log("NPCGener.txt not found, no mobs spawned");
            return;
        }

        var npcGen = new NPCGenerator();
        npcGen.LoadFromFile(path);
        var mobs = npcGen.SpawnMobs();

        foreach (var mob in mobs)
        {
            _world.Mobs[mob.NetId] = mob;
            _world.Entities[mob.NetId] = mob;
        }

        Log($"Mobs loaded from NPCGener.txt: {npcGen.Entries.Count} entries, {mobs.Count} spawned");
    }

    public void Stop()
    {
        _running = false;
        _listener.Stop();
        Db.Disconnect();
        Log("GameServer stopped");
    }

    private async Task AcceptLoop()
    {
        while (_running)
        {
            try
            {
                var client = await _listener.AcceptTcpClientAsync();
                var conn = new GameConnection(client, _world, _serverHello, this);
                Log($"Connection from {client.Client.RemoteEndPoint}");
                _connections[conn.PlayerNetId] = conn;
                _ = conn.HandleClient();
            }
            catch { if (!_running) break; }
        }
    }

    private async Task AiTickLoop()
    {
        while (_running)
        {
            await Task.Delay(2000);
            foreach (var p in _world.Players.Values.ToList())
            {
                if (p.Alive && p.Buffs.Count > 0)
                    p.TickBuffs(2.0f);
            }
            foreach (var mob in _world.Mobs.Values.ToList())
            {
                if (!mob.Alive)
                {
                    if ((DateTime.UtcNow - mob.DeathTime).TotalSeconds >= mob.RespawnTime)
                        mob.Reset();
                    continue;
                }
                if (mob.State == "idle")
                {
                    foreach (var p in _world.Players.Values)
                    {
                        if (p.Alive && mob.DistanceTo(p) <= mob.AggroRadius)
                        {
                            mob.Target = p;
                            mob.State = "chase";
                            break;
                        }
                    }
                }
                else if (mob.State == "chase" && mob.Target != null && mob.Target.Alive)
                {
                    var dist = mob.DistanceTo(mob.Target);
                    if (dist > mob.LeashRadius) { mob.State = "return"; mob.Target = null; }
                    else if (dist <= 2) mob.State = "attack";
                    else
                    {
                        int dx = mob.Target.X - mob.X;
                        int dy = mob.Target.Y - mob.Y;
                        int d = Math.Max((int)dist, 1);
                        mob.X = (ushort)(mob.X + dx / d * 3);
                        mob.Y = (ushort)(mob.Y + dy / d * 3);
                    }
                }
                else if (mob.State == "attack" && mob.Target != null && mob.Target.Alive)
                {
                    var dist = mob.DistanceTo(mob.Target);
                    if (dist > 3) mob.State = "chase";
                    else if ((DateTime.UtcNow - mob.LastAttackTime).TotalSeconds >= mob.AttackSpeed)
                    {
                        mob.LastAttackTime = DateTime.UtcNow;
                        int actual = mob.Target.TakeDamage(mob.Attack);
                        Log($"  {mob.Name} hits {mob.Target.Name} for {actual} dmg");
                    }
                }
                else if (mob.State == "return")
                {
                    int dx = mob.SpawnX - mob.X;
                    int dy = mob.SpawnY - mob.Y;
                    double dist = Math.Sqrt(dx * dx + dy * dy);
                    if (dist < 2) { mob.State = "idle"; mob.Hp = mob.MaxHp; }
                    else { mob.X = (ushort)(mob.X + (int)(dx / dist * 3)); mob.Y = (ushort)(mob.Y + (int)(dy / dist * 3)); }
                }
            }
        }
    }

    public void Log(string msg) => OnLog?.Invoke(msg);
    public void RemoveConnection(uint netId) => _connections.Remove(netId);
}
