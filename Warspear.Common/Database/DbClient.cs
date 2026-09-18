using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace Warspear.Common.Database;

public class DbClient : IDisposable
{
    private TcpClient? _client;
    private NetworkStream? _stream;
    private readonly string _host;
    private readonly int _port;
    private readonly object _sendLock = new();
    private bool _connected;

    public bool IsConnected => _connected && _client?.Connected == true;

    public DbClient(string host = "127.0.0.1", int port = 8050)
    {
        _host = host;
        _port = port;
    }

    public async Task<bool> ConnectAsync()
    {
        try
        {
            _client = new TcpClient();
            _client.SendTimeout = 3000;
            _client.ReceiveTimeout = 3000;
            var connectTask = _client.ConnectAsync(_host, _port);
            if (await Task.WhenAny(connectTask, Task.Delay(3000)) != connectTask)
            {
                _client.Close();
                _connected = false;
                return false;
            }
            await connectTask;
            _stream = _client.GetStream();
            _connected = true;
            return true;
        }
        catch
        {
            _connected = false;
            return false;
        }
    }

    public void Disconnect()
    {
        _connected = false;
        _stream?.Close();
        _client?.Close();
        _stream = null;
        _client = null;
    }

    public async Task<JsonElement?> SendRequestAsync(string action, Dictionary<string, object>? parameters = null)
    {
        if (!IsConnected) return null;

        try
        {
            var request = new Dictionary<string, object> { ["action"] = action };
            if (parameters != null)
            {
                foreach (var kv in parameters)
                    request[kv.Key] = kv.Value;
            }

            var json = JsonSerializer.Serialize(request);
            var reqBytes = Encoding.UTF8.GetBytes(json);

            byte[] respBytes;
            lock (_sendLock)
            {
                _stream!.Write(reqBytes, 0, reqBytes.Length);
                _stream.Flush();
            }

            var buf = new byte[8192];
            var readTask = _stream!.ReadAsync(buf, 0, buf.Length);
            if (await Task.WhenAny(readTask, Task.Delay(5000)) != readTask)
            {
                _connected = false;
                return null;
            }
            int read = await readTask;
            if (read == 0) return null;
            respBytes = buf[..read];

            var respJson = Encoding.UTF8.GetString(respBytes);
            var doc = JsonDocument.Parse(respJson);
            return doc.RootElement.Clone();
        }
        catch
        {
            _connected = false;
            return null;
        }
    }

    public async Task<Character?> GetCharacterAsync(uint netId)
    {
        var resp = await SendRequestAsync("get_character", new() { ["netid"] = netId });
        if (resp == null || resp.Value.TryGetProperty("error", out _)) return null;

        var root = resp.Value;
        return new Character
        {
            Id = root.GetProperty("id").GetInt32(),
            AccountNetId = root.GetProperty("account_netid").GetUInt32(),
            Slot = root.GetProperty("slot").GetInt32(),
            Name = root.GetProperty("name").GetString() ?? "",
            CharClass = root.GetProperty("char_class").GetString() ?? "Warrior",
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
            GuildId = root.TryGetProperty("guild_id", out var gid) && gid.ValueKind != JsonValueKind.Null ? gid.GetInt32() : null,
            Fame = root.GetProperty("fame").GetInt32(),
            Gold = root.GetProperty("gold").GetInt32(),
            KillCount = root.GetProperty("kill_count").GetInt32(),
            DeathCount = root.GetProperty("death_count").GetInt32()
        };
    }

    public async Task<bool> CreateCharacterAsync(Character character)
    {
        var resp = await SendRequestAsync("create_character", new()
        {
            ["account_netid"] = character.AccountNetId,
            ["slot"] = character.Slot,
            ["name"] = character.Name,
            ["char_class"] = character.CharClass
        });
        return resp != null && !resp.Value.TryGetProperty("error", out _);
    }

    public async Task<bool> SaveCharacterAsync(Character character)
    {
        var resp = await SendRequestAsync("save_character", new()
        {
            ["id"] = character.Id,
            ["level"] = character.Level,
            ["xp"] = character.Xp,
            ["hp"] = character.Hp,
            ["max_hp"] = character.MaxHp,
            ["mp"] = character.Mp,
            ["max_mp"] = character.MaxMp,
            ["attack"] = character.Attack,
            ["defense"] = character.Defense,
            ["pos_x"] = (int)character.X,
            ["pos_y"] = (int)character.Y,
            ["map_id"] = character.MapId,
            ["fame"] = character.Fame,
            ["gold"] = character.Gold,
            ["kill_count"] = character.KillCount,
            ["death_count"] = character.DeathCount
        });
        return resp != null && !resp.Value.TryGetProperty("error", out _);
    }

    public async Task<bool> SetOnlineAsync(uint netId, bool online)
    {
        var resp = await SendRequestAsync("set_online", new() { ["netid"] = netId, ["online"] = online });
        return resp != null && !resp.Value.TryGetProperty("error", out _);
    }

    public async Task<bool> CreateAccountAsync(uint netId, string username, string password = "")
    {
        var resp = await SendRequestAsync("create_account", new()
        {
            ["netid"] = netId,
            ["username"] = username,
            ["password"] = password
        });
        return resp != null && !resp.Value.TryGetProperty("error", out _);
    }

    public async Task<Guild?> GetGuildAsync(int guildId)
    {
        var resp = await SendRequestAsync("get_guild", new() { ["guild_id"] = guildId });
        if (resp == null || resp.Value.TryGetProperty("error", out _)) return null;

        var root = resp.Value;
        return new Guild
        {
            Id = root.GetProperty("id").GetInt32(),
            Name = root.GetProperty("name").GetString() ?? "",
            LeaderNetId = root.GetProperty("leader_netid").GetUInt32(),
            Level = root.GetProperty("level").GetInt32(),
            Fame = root.GetProperty("fame").GetInt32(),
            Gold = root.GetProperty("gold").GetInt64(),
            MaxMembers = root.GetProperty("max_members").GetInt32()
        };
    }

    public async Task<bool> CreateGuildAsync(string name, uint leaderNetId)
    {
        var resp = await SendRequestAsync("create_guild", new() { ["name"] = name, ["leader_netid"] = leaderNetId });
        return resp != null && !resp.Value.TryGetProperty("error", out _);
    }

    public void Dispose()
    {
        Disconnect();
        GC.SuppressFinalize(this);
    }
}
