using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;

namespace Warspear.Common.Protocol;

/// <summary>
/// Estados da conexao (port de wsserver/core/state.py).
/// </summary>
public enum ConnState
{
    Connected,       // TCP accept, nada trocado
    Handshake,       // troca inicial em andamento
    Authenticated,   // identidade aceita (IDENT recebido)
    InWorld,         // dentro do jogo (bootstrap enviado)
    Closed           // fim
}

/// <summary>
/// Registro de handlers por opcode (port de wsserver/core/registry.py).
/// </summary>
public delegate ValueTask HandlerDelegate(ConnectionContext ctx, byte[] payload);

public sealed class Registry
{
    private readonly ConcurrentDictionary<int, HandlerDelegate> _handlers = new();

    public void Register(int pid, HandlerDelegate handler)
    {
        _handlers[pid] = handler;
    }

    public bool TryGet(int pid, out HandlerDelegate? handler)
    {
        return _handlers.TryGetValue(pid, out handler);
    }

    public async ValueTask<bool> DispatchAsync(ConnectionContext ctx, int pid, byte[] payload)
    {
        if (_handlers.TryGetValue(pid, out var handler))
        {
            await handler(ctx, payload);
            return true;
        }
        return false;
    }
}

/// <summary>
/// Contexto passado aos handlers (definido aqui para evitar dependencia circular).
/// </summary>
public sealed class ConnectionContext
{
    public required Socket Socket { get; init; }
    public required EndPoint RemoteEndPoint { get; init; }
    public ConnState State { get; set; } = ConnState.Connected;
    public uint Identity { get; set; }
    public string? Name { get; set; }
    public string? Lang { get; set; }
    public byte[]? CreatedRecord { get; set; }
    public uint CreatedNetId { get; set; }
    public bool HasSentBootstrap { get; set; }
    public object? Server { get; set; }

    public string Peer => RemoteEndPoint.ToString() ?? "unknown";
}