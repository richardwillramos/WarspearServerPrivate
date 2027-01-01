using System.Data;
using MySqlConnector;

namespace Warspear.Common.Database;

/// <summary>
/// Store de contas/personagens no MySQL (port fiel de wsserver/core/accounts.py + chars.py).
///
/// Modelo (Python -> C#):
///   accounts   = conta do MASTER (account_id vem do C->S id=53 / session store)
///   characters = LINHA DO JOGO; netid e o id usado no protocolo (IDENT id=10, id=8,
///                bootstrap). Mobs usam 200000000+.
///
/// Schema v2 em schema_v2.sql (aplicado no banco warspear).
/// </summary>
public static class AccountStore
{
    // ------------------------------------------------------------------
    // next netid (faixa de jogadores 7.2M+; igual ao Python _next_netid)
    // ------------------------------------------------------------------
    private const int NETID_FIRST = 7277055; // logo apos o ultimo da captura oficial (7277054)

    private static async Task<int> NextNetIdAsync(MySqlConnection conn)
    {
        const string sql = "SELECT netid FROM characters";
        var taken = new HashSet<int>();
        using var cmd = new MySqlCommand(sql, conn);
        using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            taken.Add(reader.GetInt32(0));

        int netid = NETID_FIRST;
        while (taken.Contains(netid))
            netid++;
        return netid;
    }

    // ------------------------------------------------------------------
    // ACCOUNTS (tabela accounts)
    // ------------------------------------------------------------------

    public static async Task<AccountRow?> GetAccountAsync(uint accountId)
    {
        await using var conn = DbHelper.CreateConnection();
        await conn.OpenAsync();

        const string sql = @"SELECT account_id, username, password, email,
                                   created_at, last_login, banned, ban_reason
                            FROM accounts WHERE account_id = @id LIMIT 1";
        await using var cmd = new MySqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@id", accountId);

        await using var reader = await cmd.ExecuteReaderAsync();
        if (!await reader.ReadAsync())
            return null;

        return new AccountRow
        {
            AccountId = reader.GetUInt32("account_id"),
            Username = reader.GetString("username"),
            Password = reader.GetString("password"),
            Email = reader.GetString("email"),
            CreatedAt = reader.GetDateTime("created_at"),
            LastLogin = reader.GetDateTime("last_login"),
            Banned = reader.GetBoolean("banned"),
            BanReason = reader.GetString("ban_reason")
        };
    }

    /// <summary>Garante que a conta exista; cria se nao (nome generico).</summary>
    public static async Task<AccountRow> EnsureAccountAsync(uint accountId, string? username = null)
    {
        var acct = await GetAccountAsync(accountId);
        if (acct != null)
            return acct;

        username ??= $"Hero_{accountId & 0xFFFF:X4}";

        await using var conn = DbHelper.CreateConnection();
        await conn.OpenAsync();

        const string sql = @"INSERT INTO accounts
                             (account_id, username, password, email, created_at)
                             VALUES (@id, @name, '', '', NOW())";
        await using var cmd = new MySqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@id", accountId);
        cmd.Parameters.AddWithValue("@name", username);
        await cmd.ExecuteNonQueryAsync();

        return await GetAccountAsync(accountId) ?? throw new Exception($"falha ao criar conta {accountId}");
    }

    public static async Task SetAccountIdForNetIdAsync(uint netId, uint accountId)
    {
        await using var conn = DbHelper.CreateConnection();
        await conn.OpenAsync();

        // characters.netid -> account_id
        const string sql = "UPDATE characters SET account_id = @acct WHERE netid = @netid";
        await using var cmd = new MySqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@acct", accountId);
        cmd.Parameters.AddWithValue("@netid", netId);
        await cmd.ExecuteNonQueryAsync();
    }

    // ------------------------------------------------------------------
    // CHARACTERS (tabela characters) — LINHA DO JOGO
    // ------------------------------------------------------------------

    public static async Task<CharacterRow?> GetCharacterByNetIdAsync(uint netId)
    {
        await using var conn = DbHelper.CreateConnection();
        await conn.OpenAsync();

        const string sql = @"SELECT netid, account_id, name, class_id, level, xp, unk18,
                                   magic, appearance, promotion, map_id, x, y, gold, hp, mp, created_at
                            FROM characters WHERE netid = @netid LIMIT 1";
        await using var cmd = new MySqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@netid", netId);

        await using var reader = await cmd.ExecuteReaderAsync();
        if (!await reader.ReadAsync())
            return null;

        return ReadCharacter(reader);
    }

    public static async Task<CharacterRow?> GetCharacterByNameAsync(string name)
    {
        await using var conn = DbHelper.CreateConnection();
        await conn.OpenAsync();

        const string sql = @"SELECT netid, account_id, name, class_id, level, xp, unk18,
                                   magic, appearance, promotion, map_id, x, y, gold, hp, mp, created_at
                            FROM characters WHERE name = @name LIMIT 1";
        await using var cmd = new MySqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@name", name);

        await using var reader = await cmd.ExecuteReaderAsync();
        if (!await reader.ReadAsync())
            return null;

        return ReadCharacter(reader);
    }

    public static async Task<List<CharacterRow>> GetCharactersByAccountAsync(uint accountId)
    {
        var list = new List<CharacterRow>();
        await using var conn = DbHelper.CreateConnection();
        await conn.OpenAsync();

        const string sql = @"SELECT netid, account_id, name, class_id, level, xp, unk18,
                                   magic, appearance, promotion, map_id, x, y, gold, hp, mp, created_at
                            FROM characters WHERE account_id = @acct";
        await using var cmd = new MySqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@acct", accountId);

        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            list.Add(ReadCharacter(reader));

        return list;
    }

    /// <summary>Cria um personagem (C->S id=9) e devolve a row criada.</summary>
    public static async Task<CharacterRow> CreateCharacterAsync(
        string name,
        uint? accountId,          // vem do session_store (id=9 nao tem seed); NULL = sem vinculo
        int level = 1,
        int classId = 1,
        byte[]? appearance = null,
        byte[]? magic = null,
        int promotion = 0,
        int unk18 = 1)
    {
        await using var conn = DbHelper.CreateConnection();
        await conn.OpenAsync();

        int netId = await NextNetIdAsync(conn);
        var now = DateTime.Now;

        const string sql = @"INSERT INTO characters
                             (netid, account_id, name, class_id, level, xp, unk18,
                              magic, appearance, promotion, map_id, x, y, gold, hp, mp, created_at)
                             VALUES
                             (@netid, @acct, @name, @class, @level, 0, @unk18,
                              @magic, @app, @prom, 0, 0, 0, 0, 100, 100, @now)";
        await using var cmd = new MySqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@netid", netId);
        cmd.Parameters.AddWithValue("@acct", (object?)accountId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@name", name);
        cmd.Parameters.AddWithValue("@class", classId);
        cmd.Parameters.AddWithValue("@level", level);
        cmd.Parameters.AddWithValue("@unk18", unk18);
        cmd.Parameters.AddWithValue("@magic", (object?)magic ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@app", (object?)appearance ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@prom", promotion);
        cmd.Parameters.AddWithValue("@now", now);
        await cmd.ExecuteNonQueryAsync();

        return await GetCharacterByNetIdAsync((uint)netId)
               ?? throw new Exception($"falha ao criar personagem {name}");
    }

    public static async Task UpdateCharacterAsync(CharacterRow ch)
    {
        await using var conn = DbHelper.CreateConnection();
        await conn.OpenAsync();

        const string sql = @"UPDATE characters SET
                             level=@level, xp=@xp, unk18=@unk18,
                             magic=@magic, appearance=@app, promotion=@prom,
                             map_id=@map, x=@x, y=@y, gold=@gold, hp=@hp, mp=@mp
                             WHERE netid=@netid";
        await using var cmd = new MySqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@netid", ch.NetId);
        cmd.Parameters.AddWithValue("@level", ch.Level);
        cmd.Parameters.AddWithValue("@xp", ch.Xp);
        cmd.Parameters.AddWithValue("@unk18", ch.Unk18);
        cmd.Parameters.AddWithValue("@magic", (object?)ch.Magic ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@app", (object?)ch.Appearance ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@prom", ch.Promotion);
        cmd.Parameters.AddWithValue("@map", ch.MapId);
        cmd.Parameters.AddWithValue("@x", ch.X);
        cmd.Parameters.AddWithValue("@y", ch.Y);
        cmd.Parameters.AddWithValue("@gold", ch.Gold);
        cmd.Parameters.AddWithValue("@hp", ch.Hp);
        cmd.Parameters.AddWithValue("@mp", ch.Mp);
        await cmd.ExecuteNonQueryAsync();
    }

    private static CharacterRow ReadCharacter(MySqlDataReader r)
    {
        return new CharacterRow
        {
            NetId = r.GetUInt32("netid"),
            AccountId = r.IsDBNull(r.GetOrdinal("account_id")) ? null : r.GetUInt32("account_id"),
            Name = r.GetString("name"),
            ClassId = r.GetByte("class_id"),
            Level = r.GetInt32("level"),
            Xp = r.GetInt64("xp"),
            Unk18 = r.GetUInt16("unk18"),
            Magic = r.IsDBNull(r.GetOrdinal("magic")) ? null : (byte[])r["magic"],
            Appearance = r.IsDBNull(r.GetOrdinal("appearance")) ? null : (byte[])r["appearance"],
            Promotion = r.GetByte("promotion"),
            MapId = r.GetInt32("map_id"),
            X = r.GetInt32("x"),
            Y = r.GetInt32("y"),
            Gold = r.GetInt64("gold"),
            Hp = r.GetInt32("hp"),
            Mp = r.GetInt32("mp"),
            CreatedAt = r.GetDateTime("created_at")
        };
    }
}

/// <summary>Row da tabela accounts (conta do master).</summary>
public sealed class AccountRow
{
    public uint AccountId { get; set; }
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
    public string Email { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public DateTime LastLogin { get; set; }
    public bool Banned { get; set; }
    public string BanReason { get; set; } = "";
}

/// <summary>Row da tabela characters (linha do jogo = protocolo).</summary>
public sealed class CharacterRow
{
    public uint NetId { get; set; }
    public uint? AccountId { get; set; }
    public string Name { get; set; } = "";
    public byte ClassId { get; set; } = 1;
    public int Level { get; set; } = 1;
    public long Xp { get; set; }
    public ushort Unk18 { get; set; } = 1;
    public byte[]? Magic { get; set; }
    public byte[]? Appearance { get; set; }
    public byte Promotion { get; set; }
    public int MapId { get; set; }
    public int X { get; set; }
    public int Y { get; set; }
    public long Gold { get; set; }
    public int Hp { get; set; }
    public int Mp { get; set; }
    public DateTime CreatedAt { get; set; }
}