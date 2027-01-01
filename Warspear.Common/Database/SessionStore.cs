using System.Text.Json;

namespace Warspear.Common.Database;

/// <summary>
/// Vinculo IP -> account_id entre o mock_master e o GameServer.
///
/// Por que existe: o frame C->S id=9 (criacao de personagem) chega ao game
/// server *sem* o seed — o cliente manda so
/// ``[u16 level][u16 unk18][u8 class][u8 extra][u8 name_len][nome]``.
/// Quem conhece o ``account_id`` e o master, que o recebe no C->S id=53 (seed).
/// Os dois processos rodam na mesma maquina, entao o master grava aqui o
/// ultimo login por IP e o GameServer le no momento do id=9.
///
/// O lookup cai no login mais recente quando o IP nao bate (redirecionamento
/// local faz master e game server verem origens diferentes).
///
/// Port fiel de wsserver/core/session_store.py.
/// </summary>
public static class SessionStore
{
    private static readonly string FilePath =
        System.IO.Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "session_accounts.json");

    private static readonly JsonSerializerOptions Opts = new()
    {
        WriteIndented = true
    };

    private static Dictionary<string, SessionRecord>? _cache;

    private static Dictionary<string, SessionRecord> Load()
    {
        if (_cache != null)
            return _cache;

        try
        {
            if (File.Exists(FilePath))
            {
                var json = File.ReadAllText(FilePath);
                _cache = JsonSerializer.Deserialize<Dictionary<string, SessionRecord>>(json, Opts)
                       ?? new Dictionary<string, SessionRecord>();
            }
            else
            {
                _cache = new Dictionary<string, SessionRecord>();
            }
        }
        catch
        {
            _cache = new Dictionary<string, SessionRecord>();
        }
        return _cache;
    }

    private static void Save(Dictionary<string, SessionRecord> dict)
    {
        File.WriteAllText(FilePath, JsonSerializer.Serialize(dict, Opts));
    }

    /// <summary>Registra login (chamado pelo mock_master no id=53).</summary>
    public static void RecordLogin(string ip, uint accountId)
    {
        var dict = Load();
        dict[ip] = new SessionRecord
        {
            AccountId = accountId,
            Timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
        };
        Save(dict);
    }

    /// <summary>Consulta account_id por IP (chamado pelo GameServer no id=9).</summary>
    public static uint? LookupAccount(string ip)
    {
        var dict = Load();
        if (dict.TryGetValue(ip, out var rec))
            return rec.AccountId;

        // fallback: ultimo login qualquer (origem diferente)
        if (dict.Count > 0)
        {
            var latest = dict.Values.MaxBy(r => r.Timestamp);
            if (latest != null)
                return latest.AccountId;
        }
        return null;
    }
}

/// <summary>Registro interno do session store.</summary>
public sealed class SessionRecord
{
    public uint AccountId { get; set; }
    public long Timestamp { get; set; }
}