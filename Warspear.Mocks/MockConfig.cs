using System.Net;
using System.Net.Sockets;
using System.Text;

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
        var requestBuilder = new StringBuilder();

        try
        {
            // Read complete HTTP request (until end of headers: \r\n\r\n)
            while (!ct.IsCancellationRequested)
            {
                int read = await stream.ReadAsync(buffer, 0, buffer.Length, ct);
                if (read == 0) break;

                var chunk = Encoding.ASCII.GetString(buffer, 0, read);
                requestBuilder.Append(chunk);
                var requestSoFar = requestBuilder.ToString();

                // Check if we have the complete headers (end marked by \r\n\r\n)
                int headersEnd = requestSoFar.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                if (headersEnd >= 0)
                {
                    // We have complete headers, now parse the request line
                    int firstLineEnd = requestSoFar.IndexOf('\n');
                    if (firstLineEnd >= 0)
                    {
                        var firstLine = requestSoFar.Substring(0, firstLineEnd).Trim();
                        var parts = firstLine.Split(' ');
                        if (parts.Length >= 2)
                        {
                            string method = parts[0];
                            string path = parts[1].Trim();

                            // Remove query string
                            if (path.Contains('?')) path = path.Substring(0, path.IndexOf('?'));
                            if (!path.StartsWith("/")) path = "/" + path;

                            Log($"HTTP {method} {path}");

                            if (method == "GET" && (path == "/ws_config_3.ini" || path == "/ws_config.xml" || path == "/config.warspear.online"))
                            {
                                string xml = GenerateConfigXml();
                                var response = "HTTP/1.1 200 OK\r\n" +
                                               "Content-Type: text/xml; charset=utf-8\r\n" +
                                               $"Content-Length: {Encoding.ASCII.GetByteCount(xml)}\r\n" +
                                               "Connection: close\r\n\r\n" +
                                               xml;
                                await stream.WriteAsync(Encoding.ASCII.GetBytes(response), ct);
                                Log($"Config served to {client.Client.RemoteEndPoint}");
                            }
                            else
                            {
                                // 404
                                var notFound = "HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n";
                                await stream.WriteAsync(Encoding.ASCII.GetBytes(notFound), ct);
                            }
                        }
                    }
                    break;
                }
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