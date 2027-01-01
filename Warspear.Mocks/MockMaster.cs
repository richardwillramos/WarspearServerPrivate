using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Warspear.Common.Database;

namespace Warspear.Mocks;

/// <summary>
/// Mock Master Server (ports 15104, 15129).
/// Recebe C->S id=53 (seed) e grava IP -> account_id no session store.
/// </summary>
public sealed class MockMaster
{
    private readonly TcpListener _listener;
    private readonly int _port;
    private readonly CancellationTokenSource _cts = new();
    public event Action<string>? OnLog;

    public MockMaster(int port)
    {
        _port = port;
        _listener = new TcpListener(IPAddress.Any, port);
        _listener.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
    }

    public async Task StartAsync()
    {
        _listener.Start();
        Log($"MockMaster started on port {_port}");
        await AcceptLoopAsync(_cts.Token);
    }

    public void Stop()
    {
        _cts.Cancel();
        _listener.Stop();
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var client = await _listener.AcceptTcpClientAsync(ct);
                _ = HandleClientAsync(client, ct);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) { Log($"Accept error: {ex.Message}"); }
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken ct)
    {
        var stream = client.GetStream();
        var buffer = new byte[4096];
        var ip = ((IPEndPoint)client.Client.RemoteEndPoint!).Address.ToString();

        try
        {
            while (!ct.IsCancellationRequested && client.Connected)
            {
                int read = await stream.ReadAsync(buffer, 0, buffer.Length, ct);
                if (read == 0) break;

                // Frame varint [id][size][payload]
                int offset = 0;
                while (offset < read)
                {
                    // Read varint id
                    int pid = 0, shift = 0;
                    while (true)
                    {
                        if (offset >= read) break;
                        byte b = buffer[offset++];
                        pid |= (b & 0x7F) << shift;
                        if ((b & 0x80) == 0) break;
                        shift += 7;
                    }

                    // Read varint size
                    int size = 0; shift = 0;
                    while (true)
                    {
                        if (offset >= read) break;
                        byte b = buffer[offset++];
                        size |= (b & 0x7F) << shift;
                        if ((b & 0x80) == 0) break;
                        shift += 7;
                    }

                    if (offset + size > read) break;
                    var payload = buffer.AsSpan(offset, size).ToArray();
                    offset += size;

                    if (pid == 53) // Seed
                    {
                        await HandleSeedAsync(payload, ip);
                    }
                    else
                    {
                        Log($"Master[{_port}] <- id={pid} size={size}");
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Log($"Master[{_port}] error: {ex.Message}");
        }
        finally
        {
            client.Close();
        }
    }

    private async Task HandleSeedAsync(byte[] payload, string ip)
    {
        // id=53 payload: [u32 account_id][u32 netid]...
        if (payload.Length >= 4)
        {
            uint accountId = BinaryPrimitives.ReadUInt32LittleEndian(payload);
            SessionStore.RecordLogin(ip, accountId);
            Log($"Master[{_port}] id=53: ip={ip} account_id={accountId}");
        }
    }

    private void Log(string msg) => OnLog?.Invoke($"[{DateTime.Now:HH:mm:ss}] {msg}");
}