using MySqlConnector;

namespace Warspear.Common.Database;

public static class DbHelper
{
    private const string Host = "127.0.0.1";
    private const int Port = 3306;
    private const string User = "richard";
    private const string Password = "CAca@2combat";
    private const string Database = "warspear";

    public static string ConnectionString =>
        $"Host={Host};Port={Port};User={User};Password={Password};Database={Database};ConnectionTimeout=5";

    public static MySqlConnection CreateConnection() => new(ConnectionString);

    public static async Task InitializeDatabaseAsync()
    {
        using var conn = CreateConnection();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await conn.OpenAsync(cts.Token);
    }

    // ==================== ACCOUNTS ====================

    public static async Task<Account?> GetAccountAsync(uint netId)
    {
        using var conn = CreateConnection();
        await conn.OpenAsync();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT netid, username, password, created_at, last_login FROM accounts WHERE netid=@id LIMIT 1";
        cmd.Parameters.AddWithValue("@id", netId);
        using var reader = await cmd.ExecuteReaderAsync();
        if (!await reader.ReadAsync()) return null;
        return new Account
        {
            NetId = reader.GetUInt32("netid"),
            Name = reader.GetString("username"),
            Password = reader.GetString("password"),
            CreatedAt = reader.GetDateTime("created_at"),
            LastLogin = reader.GetDateTime("last_login")
        };
    }

    public static async Task<bool> CreateAccountAsync(uint netId, string username, string password = "")
    {
        using var conn = CreateConnection();
        await conn.OpenAsync();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "INSERT INTO accounts (netid, username, password) VALUES (@id, @name, @pw) ON DUPLICATE KEY UPDATE username=@name";
        cmd.Parameters.AddWithValue("@id", netId);
        cmd.Parameters.AddWithValue("@name", username);
        cmd.Parameters.AddWithValue("@pw", password);
        return await cmd.ExecuteNonQueryAsync() > 0;
    }

    public static async Task UpdateLastLoginAsync(uint netId)
    {
        using var conn = CreateConnection();
        await conn.OpenAsync();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE accounts SET last_login=NOW() WHERE netid=@id";
        cmd.Parameters.AddWithValue("@id", netId);
        await cmd.ExecuteNonQueryAsync();
    }

    // ==================== CHARACTERS ====================

    public static async Task<Character?> GetCharacterAsync(uint netId)
    {
        using var conn = CreateConnection();
        await conn.OpenAsync();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM characters WHERE account_netid=@id AND online=1 LIMIT 1";
        cmd.Parameters.AddWithValue("@id", netId);
        using var reader = await cmd.ExecuteReaderAsync();
        if (!await reader.ReadAsync()) return null;
        return ReadCharacter(reader);
    }

    public static async Task<Character?> GetCharacterByNameAsync(string name)
    {
        using var conn = CreateConnection();
        await conn.OpenAsync();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM characters WHERE name=@name LIMIT 1";
        cmd.Parameters.AddWithValue("@name", name);
        using var reader = await cmd.ExecuteReaderAsync();
        if (!await reader.ReadAsync()) return null;
        return ReadCharacter(reader);
    }

    public static async Task<List<Character>> GetCharactersByAccountAsync(uint netId)
    {
        var list = new List<Character>();
        using var conn = CreateConnection();
        await conn.OpenAsync();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM characters WHERE account_netid=@id";
        cmd.Parameters.AddWithValue("@id", netId);
        using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            list.Add(ReadCharacter(reader));
        return list;
    }

    public static async Task<bool> CreateCharacterAsync(Character character)
    {
        using var conn = CreateConnection();
        await conn.OpenAsync();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"INSERT INTO characters
            (account_netid, slot, name, char_class, level, xp, hp, max_hp, mp, max_mp, attack, defense, pos_x, pos_y, map_id)
            VALUES (@account, @slot, @name, @class, 1, 0, 100, 100, 50, 50, 10, 5, 300, 300, 0)";
        cmd.Parameters.AddWithValue("@account", character.AccountNetId);
        cmd.Parameters.AddWithValue("@slot", character.Slot);
        cmd.Parameters.AddWithValue("@name", character.Name);
        cmd.Parameters.AddWithValue("@class", character.CharClass);
        return await cmd.ExecuteNonQueryAsync() > 0;
    }

    public static async Task<bool> SaveCharacterAsync(Character character)
    {
        using var conn = CreateConnection();
        await conn.OpenAsync();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"UPDATE characters SET
            level=@level, xp=@xp, hp=@hp, max_hp=@maxhp, mp=@mp, max_mp=@maxmp,
            attack=@attack, defense=@defense, pos_x=@x, pos_y=@y, map_id=@map,
            fame=@fame, gold=@gold, kill_count=@kills, deaths=@deaths
            WHERE id=@id";
        cmd.Parameters.AddWithValue("@id", character.Id);
        cmd.Parameters.AddWithValue("@level", character.Level);
        cmd.Parameters.AddWithValue("@xp", character.Xp);
        cmd.Parameters.AddWithValue("@hp", character.Hp);
        cmd.Parameters.AddWithValue("@maxhp", character.MaxHp);
        cmd.Parameters.AddWithValue("@mp", character.Mp);
        cmd.Parameters.AddWithValue("@maxmp", character.MaxMp);
        cmd.Parameters.AddWithValue("@attack", character.Attack);
        cmd.Parameters.AddWithValue("@defense", character.Defense);
        cmd.Parameters.AddWithValue("@x", (int)character.X);
        cmd.Parameters.AddWithValue("@y", (int)character.Y);
        cmd.Parameters.AddWithValue("@map", character.MapId);
        cmd.Parameters.AddWithValue("@fame", character.Fame);
        cmd.Parameters.AddWithValue("@gold", character.Gold);
        cmd.Parameters.AddWithValue("@kills", character.KillCount);
        cmd.Parameters.AddWithValue("@deaths", character.DeathCount);
        return await cmd.ExecuteNonQueryAsync() > 0;
    }

    public static async Task SetOnlineAsync(uint netId, bool online)
    {
        using var conn = CreateConnection();
        await conn.OpenAsync();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE characters SET online=@online WHERE account_netid=@id";
        cmd.Parameters.AddWithValue("@id", netId);
        cmd.Parameters.AddWithValue("@online", online ? 1 : 0);
        await cmd.ExecuteNonQueryAsync();
    }

    // ==================== GUILDS ====================

    public static async Task<Guild?> GetGuildAsync(int guildId)
    {
        using var conn = CreateConnection();
        await conn.OpenAsync();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM guilds WHERE id=@id LIMIT 1";
        cmd.Parameters.AddWithValue("@id", guildId);
        using var reader = await cmd.ExecuteReaderAsync();
        if (!await reader.ReadAsync()) return null;
        return new Guild
        {
            Id = reader.GetInt32("id"),
            Name = reader.GetString("name"),
            LeaderNetId = reader.GetUInt32("leader_netid"),
            Level = reader.GetInt32("level"),
            Fame = reader.GetInt32("fame"),
            Gold = reader.GetInt64("gold"),
            MaxMembers = reader.GetInt32("max_members")
        };
    }

    public static async Task<bool> CreateGuildAsync(string name, uint leaderNetId)
    {
        using var conn = CreateConnection();
        await conn.OpenAsync();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "INSERT INTO guilds (name, leader_netid) VALUES (@name, @leader)";
        cmd.Parameters.AddWithValue("@name", name);
        cmd.Parameters.AddWithValue("@leader", leaderNetId);
        return await cmd.ExecuteNonQueryAsync() > 0;
    }

    // ==================== SERVER CONFIG ====================

    public static async Task<ServerConfig> GetServerConfigAsync()
    {
        using var conn = CreateConnection();
        await conn.OpenAsync();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM serverconfig WHERE id=1";
        using var reader = await cmd.ExecuteReaderAsync();
        if (!await reader.ReadAsync()) return new ServerConfig();
        return new ServerConfig
        {
            GlobalExpMultiplier = reader.GetDouble("global_exp_mult"),
            DoubleXpRate = reader.GetDouble("double_xp_rate"),
            PvPEnabled = reader.GetBoolean("pvp_enabled"),
            MaxLevel = reader.GetInt32("max_level"),
            EventStatus = reader.GetBoolean("event_status"),
            DropRate = reader.GetInt32("drop_rate"),
            Motd = reader.GetString("motd")
        };
    }

    public static async Task<List<ExpBracket>> GetExpBracketsAsync()
    {
        var list = new List<ExpBracket>();
        using var conn = CreateConnection();
        await conn.OpenAsync();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM expbase ORDER BY min_level";
        using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            list.Add(new ExpBracket
            {
                Id = reader.GetInt32("id"),
                MinLevel = reader.GetInt32("min_level"),
                MaxLevel = reader.GetInt32("max_level"),
                XpDivisor = reader.GetDouble("xp_divisor")
            });
        }
        return list;
    }

    public static async Task<List<MobTemplate>> GetMobTemplatesAsync()
    {
        var list = new List<MobTemplate>();
        using var conn = CreateConnection();
        await conn.OpenAsync();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM mob_templates";
        using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            list.Add(new MobTemplate
            {
                Id = reader.GetInt32("id"),
                Name = reader.GetString("name"),
                Level = reader.GetInt32("level"),
                Hp = reader.GetInt32("hp"),
                Attack = reader.GetInt32("attack"),
                XpReward = reader.GetInt32("xp_reward"),
                RespawnTime = reader.GetInt32("respawn_time"),
                MinX = reader.GetInt32("min_x"),
                MaxX = reader.GetInt32("max_x"),
                MinY = reader.GetInt32("min_y"),
                MaxY = reader.GetInt32("max_y"),
                MapId = reader.GetInt32("map_id")
            });
        }
        return list;
    }

    public static async Task<List<Dungeon>> GetDungeonsAsync()
    {
        var list = new List<Dungeon>();
        using var conn = CreateConnection();
        await conn.OpenAsync();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM dungeons";
        using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            list.Add(new Dungeon
            {
                Id = reader.GetInt32("id"),
                Name = reader.GetString("name"),
                MinLevel = reader.GetInt32("min_level"),
                MaxLevel = reader.GetInt32("max_level"),
                MapId = reader.GetInt32("map_id"),
                MaxPlayers = reader.GetInt32("max_players")
            });
        }
        return list;
    }

    // ==================== HELPERS ====================

    public static List<LevelXpEntry> LoadLevelXpFromTxt(string path)
    {
        var entries = new List<LevelXpEntry>();
        if (!File.Exists(path)) return entries;

        foreach (var rawLine in File.ReadLines(path))
        {
            var line = rawLine.Trim();
            if (string.IsNullOrEmpty(line) || line.StartsWith("#") || line.StartsWith("//"))
                continue;

            var parts = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2) continue;

            if (int.TryParse(parts[0], out int level) && long.TryParse(parts[1], out long xp))
            {
                entries.Add(new LevelXpEntry { Level = level, XpRequired = xp });
            }
        }

        return entries.OrderBy(e => e.Level).ToList();
    }

    public static async Task<List<LevelXpEntry>> LoadLevelXpFromDbAsync()
    {
        var entries = new List<LevelXpEntry>();
        using var conn = CreateConnection();
        await conn.OpenAsync();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT level, xp_required FROM level_xp ORDER BY level";
        using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            entries.Add(new LevelXpEntry
            {
                Level = reader.GetInt32("level"),
                XpRequired = reader.GetInt64("xp_required")
            });
        }
        return entries;
    }

    public static async Task SaveLevelXpToDbAsync(List<LevelXpEntry> entries)
    {
        using var conn = CreateConnection();
        await conn.OpenAsync();
        foreach (var entry in entries)
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "INSERT INTO level_xp (level, xp_required) VALUES (@lv, @xp) ON DUPLICATE KEY UPDATE xp_required=@xp";
            cmd.Parameters.AddWithValue("@lv", entry.Level);
            cmd.Parameters.AddWithValue("@xp", entry.XpRequired);
            await cmd.ExecuteNonQueryAsync();
        }
    }

    private static Character ReadCharacter(MySqlDataReader reader)
    {
        return new Character
        {
            Id = reader.GetInt32("id"),
            AccountNetId = reader.GetUInt32("account_netid"),
            Slot = reader.GetInt32("slot"),
            Name = reader.GetString("name"),
            CharClass = reader.GetString("char_class"),
            Level = reader.GetInt32("level"),
            Xp = reader.GetInt64("xp"),
            Hp = reader.GetInt32("hp"),
            MaxHp = reader.GetInt32("max_hp"),
            Mp = reader.GetInt32("mp"),
            MaxMp = reader.GetInt32("max_mp"),
            Attack = reader.GetInt32("attack"),
            Defense = reader.GetInt32("defense"),
            X = (ushort)reader.GetInt32("pos_x"),
            Y = (ushort)reader.GetInt32("pos_y"),
            MapId = reader.GetInt32("map_id"),
            Online = reader.GetBoolean("online"),
            GuildId = reader.IsDBNull(reader.GetOrdinal("guild_id")) ? null : reader.GetInt32("guild_id"),
            Fame = reader.GetInt32("fame"),
            Gold = reader.GetInt32("gold"),
            KillCount = reader.GetInt32("kill_count"),
            DeathCount = reader.GetInt32("death_count")
        };
    }
}
