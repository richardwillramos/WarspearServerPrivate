using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Warspear.Mocks;

/// <summary>
/// Mock Mux (port 9443) - multiplexa portproxy 443 -> 9443.
/// Encaminha conexões HTTPS para o MockAuth (9444) em HTTP.
/// </summary>
public sealed class MockMux
{
    private readonly TcpListener _listener;
    private readonly int _targetPort;
    private readonly CancellationTokenSource _cts = new();
    public event Action<string>? OnLog;

    public MockMux(int port = 9443, int targetPort = 9444)
    {
        _listener = new TcpListener(IPAddress.Any, port);
        _listener.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        _targetPort = targetPort;
    }

    public async Task StartAsync()
    {
        _listener.Start();
        Log($"MockMux started on port {_listener.LocalEndpoint} -> 127.0.0.1:{_targetPort}");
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
        var target = new TcpClient();
        try
        {
            await target.ConnectAsync("127.0.0.1", _targetPort, ct);
            
            var clientStream = client.GetStream();
            var targetStream = target.GetStream();

            // Bidirectional pipe
            var t1 = clientStream.CopyToAsync(targetStream, 8192, ct);
            var t2 = targetStream.CopyToAsync(clientStream, 8192, ct);
            await Task.WhenAny(t1, t2);
            
            Log($"Mux: proxied {client.Client.RemoteEndPoint} -> 127.0.0.1:{_targetPort}");
        }
        catch (Exception ex)
        {
            Log($"Mux error: {ex.Message}");
        }
        finally
        {
            client.Close();
            target.Close();
        }
    }

    private void Log(string msg) => OnLog?.Invoke($"[{DateTime.Now:HH:mm:ss}] {msg}");
}