using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Warspear.Common.Database;

namespace Warspear.Mocks;

/// <summary>
/// Mock Config Server (port 8443).
/// Serve o ws_config.xml / config.warspear.online.
/// </summary>
public sealed class MockConfig
{
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    public event Action<string>? OnLog;

    public MockConfig(int port = 8443)
    {
        _listener = new TcpListener(IPAddress.Any, port);
        _listener.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
    }

    public async Task StartAsync()
    {
        _listener.Start();
        Log($"MockConfig started on port 8443");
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
        var buffer = new byte[8192];

        try
        {
            int read = await stream.ReadAsync(buffer, 0, buffer.Length, ct);
            if (read == 0) return;

            var request = Encoding.ASCII.GetString(buffer, 0, read);
            
            // HTTP GET /ws_config.xml or /config.warspear.online
            if (request.Contains("GET"))
            {
                var xml = GenerateConfigXml();
                var response = "HTTP/1.1 200 OK\r\n" +
                               "Content-Type: text/xml; charset=utf-8\r\n" +
                               $"Content-Length: {xml.Length}\r\n" +
                               "Connection: close\r\n\r\n" +
                               xml;
                await stream.WriteAsync(Encoding.ASCII.GetBytes(response), ct);
                Log($"Config served to {client.Client.RemoteEndPoint}");
            }
        }
        catch (Exception ex)
        {
            Log($"Config error: {ex.Message}");
        }
        finally
        {
            client.Close();
        }
    }

    private string GenerateConfigXml()
    {
        return @"<?xml version=""1.0"" encoding=""utf-8""?>
<config>
    <server name=""Warspear Local"" ip=""127.0.0.1"" port=""15103"" />
    <master ip=""127.0.0.1"" port=""15104"" />
    <master-prot ip=""127.0.0.1"" port=""15129"" />
    <auth ip=""127.0.0.1"" port=""9444"" />
    <cdn url=""http://127.0.0.1:8040/ws_admin/cdn/"" />
</config>";
    }

    private void Log(string msg) => OnLog?.Invoke($"[{DateTime.Now:HH:mm:ss}] {msg}");
}