using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Warspear.Common.Database;

namespace Warspear.DBServer.Core;

public class DatabaseServer
{
    private TcpListener? _listener;
    private bool _running;

    public int Port { get; }
    public bool IsRunning => _running;
    public event Action<string>? OnLog;

    public DatabaseServer(int port = 8050)
    {
        Port = port;
    }

    public async Task StartAsync()
    {
        _running = true;

        _listener = new TcpListener(IPAddress.Any, Port);
        _listener.Start();
        Log($"DBServer listening on port {Port}");
        _ = Task.Run(AcceptLoop);

        try
        {
            Log("Connecting to MySQL...");
            await DbHelper.InitializeDatabaseAsync();
            Log("MySQL connected, database initialized");
        }
        catch (OperationCanceledException)
        {
            Log("WARNING: MySQL connection timed out (5s). Running without database.");
        }
        catch (Exception ex)
        {
            Log($"WARNING: MySQL unavailable: {ex.Message}");
            Log("DBServer running without MySQL (data will not persist)");
        }
    }

    public void Stop()
    {
        _running = false;
        _listener?.Stop();
        Log("DBServer stopped");
    }

    private async Task AcceptLoop()
    {
        while (_running)
        {
            try
            {
                var client = await _listener!.AcceptTcpClientAsync();
                Log($"TMSrv connected: {client.Client.RemoteEndPoint}");
                _ = HandleClient(client);
            }
            catch { if (!_running) break; }
        }
    }

    private async Task HandleClient(TcpClient client)
    {
        var stream = client.GetStream();
        while (client.Connected && _running)
        {
            try
            {
                var buf = new byte[8192];
                int read = await stream.ReadAsync(buf);
                if (read == 0) break;

                var request = Encoding.UTF8.GetString(buf, 0, read);
                var response = await ProcessRequestAsync(request);
                var respBytes = Encoding.UTF8.GetBytes(response);
                await stream.WriteAsync(respBytes);
            }
            catch { break; }
        }
        Log($"TMSrv disconnected: {client.Client.RemoteEndPoint}");
        client.Close();
    }

    private async Task<string> ProcessRequestAsync(string request)
    {
        try
        {
            var doc = JsonDocument.Parse(request);
            var root = doc.RootElement;
            string action = root.GetProperty("action").GetString() ?? "";

            return action switch
            {
                "get_account" => await HandleGetAccount(root),
                "create_account" => await HandleCreateAccount(root),
                "get_character" => await HandleGetCharacter(root),
                "get_character_by_name" => await HandleGetCharacterByName(root),
                "get_characters_by_account" => await HandleGetCharactersByAccount(root),
                "create_character" => await HandleCreateCharacter(root),
                "save_character" => await HandleSaveCharacter(root),
                "set_online" => await HandleSetOnline(root),
                "get_guild" => await HandleGetGuild(root),
                "create_guild" => await HandleCreateGuild(root),
                "get_server_config" => await HandleGetServerConfig(),
                "get_exp_brackets" => await HandleGetExpBrackets(),
                "get_mob_templates" => await HandleGetMobTemplates(),
                "get_dungeons" => await HandleGetDungeons(),
                "get_level_xp" => await HandleGetLevelXp(),
                _ => "{\"error\":\"unknown_action\"}"
            };
        }
        catch (Exception ex)
        {
            Log($"ERROR: {ex.Message}");
            return $"{{\"error\":\"{ex.Message.Replace("\"", "'")}\"}}";
        }
    }

    // ==================== HANDLERS ====================

    private async Task<string> HandleGetAccount(JsonElement root)
    {
        var netId = root.GetProperty("netid").GetUInt32();
        var acct = await DbHelper.GetAccountAsync(netId);
        if (acct == null) return "{\"error\":\"not_found\"}";
        return JsonSerializer.Serialize(acct);
    }

    private async Task<string> HandleCreateAccount(JsonElement root)
    {
        var netId = root.GetProperty("netid").GetUInt32();
        var username = root.GetProperty("username").GetString() ?? "";
        var password = root.TryGetProperty("password", out var pw) ? pw.GetString() ?? "" : "";
        bool ok = await DbHelper.CreateAccountAsync(netId, username, password);
        return ok ? "{\"ok\":true}" : "{\"error\":\"exists\"}";
    }

    private async Task<string> HandleGetCharacter(JsonElement root)
    {
        var netId = root.GetProperty("netid").GetUInt32();
        var character = await DbHelper.GetCharacterAsync(netId);
        if (character == null) return "{\"error\":\"not_found\"}";
        return JsonSerializer.Serialize(character);
    }

    private async Task<string> HandleGetCharacterByName(JsonElement root)
    {
        var name = root.GetProperty("name").GetString() ?? "";
        var character = await DbHelper.GetCharacterByNameAsync(name);
        if (character == null) return "{\"error\":\"not_found\"}";
        return JsonSerializer.Serialize(character);
    }

    private async Task<string> HandleGetCharactersByAccount(JsonElement root)
    {
        var netId = root.GetProperty("netid").GetUInt32();
        var chars = await DbHelper.GetCharactersByAccountAsync(netId);
        return JsonSerializer.Serialize(chars);
    }

    private async Task<string> HandleCreateCharacter(JsonElement root)
    {
        var character = new Character
        {
            AccountNetId = root.GetProperty("account_netid").GetUInt32(),
            Slot = root.GetProperty("slot").GetInt32(),
            Name = root.GetProperty("name").GetString() ?? "",
            CharClass = root.TryGetProperty("char_class", out var c) ? c.GetString() ?? "Warrior" : "Warrior"
        };
        bool ok = await DbHelper.CreateCharacterAsync(character);
        return ok ? "{\"ok\":true}" : "{\"error\":\"create_failed\"}";
    }

    private async Task<string> HandleSaveCharacter(JsonElement root)
    {
        var character = new Character
        {
            Id = root.GetProperty("id").GetInt32(),
            Level = root.GetProperty("level").GetInt32(),
            Xp = root.GetProperty("xp").GetInt64(),
            Hp = root.GetProperty("hp").GetInt32(),
            MaxHp = root.GetProperty("max_hp").GetInt32(),
            Mp = root.GetProperty("mp").GetInt32(),
            MaxMp = root.GetProperty("max_mp").GetInt32(),
            Attack = root.GetProperty("attack").GetInt32(),
            Defense = root.GetProperty("defense").GetInt32(),
            X = (ushort)root.GetProperty("pos_x").GetInt32(),
            Y = (ushort)root.GetProperty("pos_y").GetInt32(),
            MapId = root.GetProperty("map_id").GetInt32(),
            Fame = root.GetProperty("fame").GetInt32(),
            Gold = root.GetProperty("gold").GetInt32(),
            KillCount = root.GetProperty("kill_count").GetInt32(),
            DeathCount = root.GetProperty("death_count").GetInt32()
        };
        bool ok = await DbHelper.SaveCharacterAsync(character);
        return ok ? "{\"ok\":true}" : "{\"error\":\"save_failed\"}";
    }

    private async Task<string> HandleSetOnline(JsonElement root)
    {
        var netId = root.GetProperty("netid").GetUInt32();
        var online = root.GetProperty("online").GetBoolean();
        await DbHelper.SetOnlineAsync(netId, online);
        return "{\"ok\":true}";
    }

    private async Task<string> HandleGetGuild(JsonElement root)
    {
        var guildId = root.GetProperty("guild_id").GetInt32();
        var guild = await DbHelper.GetGuildAsync(guildId);
        if (guild == null) return "{\"error\":\"not_found\"}";
        return JsonSerializer.Serialize(guild);
    }

    private async Task<string> HandleCreateGuild(JsonElement root)
    {
        var name = root.GetProperty("name").GetString() ?? "";
        var leaderNetId = root.GetProperty("leader_netid").GetUInt32();
        bool ok = await DbHelper.CreateGuildAsync(name, leaderNetId);
        return ok ? "{\"ok\":true}" : "{\"error\":\"exists\"}";
    }

    private async Task<string> HandleGetServerConfig()
    {
        var config = await DbHelper.GetServerConfigAsync();
        return JsonSerializer.Serialize(config);
    }

    private async Task<string> HandleGetExpBrackets()
    {
        var brackets = await DbHelper.GetExpBracketsAsync();
        return JsonSerializer.Serialize(brackets);
    }

    private async Task<string> HandleGetMobTemplates()
    {
        var mobs = await DbHelper.GetMobTemplatesAsync();
        return JsonSerializer.Serialize(mobs);
    }

    private async Task<string> HandleGetDungeons()
    {
        var dungeons = await DbHelper.GetDungeonsAsync();
        return JsonSerializer.Serialize(dungeons);
    }

    private async Task<string> HandleGetLevelXp()
    {
        var path = System.IO.Path.Combine(AppContext.BaseDirectory, "Data", "level_xp_table.txt");
        if (!System.IO.File.Exists(path))
            return "{\"error\":\"no_data\",\"entries\":[]}";
        var entries = DbHelper.LoadLevelXpFromTxt(path);
        return JsonSerializer.Serialize(entries);
    }

    private void Log(string msg) => OnLog?.Invoke(msg);
}
