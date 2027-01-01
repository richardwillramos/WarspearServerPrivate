using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace Warspear.Mocks;

/// <summary>
/// Mock Auth Server (port 9444) - HTTP server SIMPLES.
/// Endpoint: POST /api_login  body: email=<e>&password=<p>
/// Response: JSON {ok, netid, name} or {ok, error}
/// Chama PHP API em wsgenesis/api_login.php
/// </summary>
public sealed class MockAuth
{
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    public event Action<string>? OnLog;

    public MockAuth(int port = 9444)
    {
        _listener = new TcpListener(IPAddress.Any, port);
        _listener.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
    }

    public async Task StartAsync()
    {
        _listener.Start();
        Log($"MockAuth HTTP started on port 9444");
        File.AppendAllText("mockauth.log", $"[{DateTime.Now:HH:mm:ss}] MockAuth HTTP started on port 9444\n");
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
                File.AppendAllText("mockauth.log", $"[{DateTime.Now:HH:mm:ss}] Waiting for connection...\n");
                var client = await _listener.AcceptTcpClientAsync(ct);
                File.AppendAllText("mockauth.log", $"[{DateTime.Now:HH:mm:ss}] Accepted connection from {client.Client.RemoteEndPoint}\n");
                var task = HandleClientAsync(client, ct);
                task.ContinueWith(t => {
                    if (t.IsFaulted)
                        File.AppendAllText("mockauth.log", $"[{DateTime.Now:HH:mm:ss}] HandleClientAsync error: {t.Exception}\n");
                });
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
            File.AppendAllText("mockauth.log", $"[{DateTime.Now:HH:mm:ss}] Client connected\n");
            
            // Read until we have complete HTTP request (headers + body)
            int contentLength = -1;
            bool headersComplete = false;
            
            while (!ct.IsCancellationRequested)
            {
                int read = await stream.ReadAsync(buffer, 0, buffer.Length, ct);
                if (read == 0) break;
                
                var chunk = Encoding.ASCII.GetString(buffer, 0, read);
                requestBuilder.Append(chunk);
                
                var requestSoFar = requestBuilder.ToString();
                
                // Check if headers are complete
                if (!headersComplete)
                {
                    int headerEnd = requestSoFar.IndexOf("\r\n\r\n");
                    if (headerEnd >= 0)
                    {
                        headersComplete = true;
                        
                        // Parse Content-Length
                        var headerLines = requestSoFar.Substring(0, headerEnd).Split('\n');
                        foreach (var line in headerLines)
                        {
                            if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                            {
                                var clParts = line.Split(':');
                                if (clParts.Length == 2 && int.TryParse(clParts[1].Trim(), out int cl))
                                    contentLength = cl;
                            }
                        }
                    }
                }
                
                // Check if we have the complete body
                if (headersComplete)
                {
                    int bodyStart = requestSoFar.IndexOf("\r\n\r\n");
                    if (bodyStart >= 0)
                    {
                        int bodyLength = requestSoFar.Length - (bodyStart + 4);
                        if (contentLength >= 0 && bodyLength < contentLength)
                            continue; // Wait for more data
                    }
                    break; // We have complete request
                }
            }
            
            if (requestBuilder.Length == 0) return;
            
            var request = requestBuilder.ToString();
            File.AppendAllText("mockauth.log", $"[{DateTime.Now:HH:mm:ss}] Raw request: {request.Substring(0, Math.Min(200, request.Length))}\n");

            // Parse HTTP request - SIMPLES
            var lines = request.Split('\n');
            if (lines.Length == 0) return;

            var firstLine = lines[0].Trim();
            var parts = firstLine.Split(' ');
            if (parts.Length < 2) return;

            string method = parts[0];
            string path = parts[1].Trim();

            // Remove query string
            if (path.Contains('?')) path = path.Substring(0, path.IndexOf('?'));
            if (!path.StartsWith("/")) path = "/" + path;

            File.AppendAllText("mockauth.log", $"[{DateTime.Now:HH:mm:ss}] HTTP {method} path='{path}'\n");

            // MATCH SIMPLES
            bool isApiLogin = path.Equals("/api_login", StringComparison.OrdinalIgnoreCase);
            bool isConfigIni = path.Equals("/ws_config_3.ini", StringComparison.OrdinalIgnoreCase);

            if (method == "GET" && isConfigIni)
            {
                // Serve config file
                string configXml = @"<?xml version=""1.0"" encoding=""utf-8""?>
<config>
    <server name=""Warspear Local"" ip=""127.0.0.1"" port=""15103"" />
    <master ip=""127.0.0.1"" port=""15104"" />
    <master-prot ip=""127.0.0.1"" port=""15129"" />
    <auth ip=""127.0.0.1"" port=""9444"" />
    <cdn url=""http://127.0.0.1:8040/wsgenesis/"" />
</config>";

                var response = "HTTP/1.1 200 OK\r\n" +
                               "Content-Type: application/xml; charset=utf-8\r\n" +
                               $"Content-Length: {configXml.Length}\r\n" +
                               "Connection: close\r\n\r\n" +
                               configXml;
                await stream.WriteAsync(Encoding.ASCII.GetBytes(response), ct);
                Log($"Config served: {path}");
            }
            else if (method == "POST" && path.Equals("/api_login", StringComparison.OrdinalIgnoreCase))
            {
                // Extract body
                int bodyStart = request.IndexOf("\r\n\r\n");
                if (bodyStart >= 0)
                {
                    string body = request.Substring(bodyStart + 4);
                    var dict = ParseFormData(body);
                    string email = dict.GetValueOrDefault("email", "");
                    string password = dict.GetValueOrDefault("password", "");

                    var (success, netid, name, error) = await AuthenticateAsync(email, password);

                    string json;
                    if (success)
                        json = JsonSerializer.Serialize(new { ok = true, netid, name });
                    else
                        json = JsonSerializer.Serialize(new { ok = false, error });

                    var response = "HTTP/1.1 200 OK\r\n" +
                                   "Content-Type: application/json; charset=utf-8\r\n" +
                                   $"Content-Length: {json.Length}\r\n" +
                                   "Connection: close\r\n\r\n" +
                                   json;
                    await stream.WriteAsync(Encoding.ASCII.GetBytes(response), ct);
                    Log($"Auth: email={email} success={success} netid={netid} {(success ? "" : "error=" + error)}");
                }
            }
            else
            {
                // 404
                var notFound = "HTTP/1.1 404 Not Found\r\nContent-Type: application/json; charset=utf-8\r\n" +
                               $"Content-Length: {Encoding.ASCII.GetByteCount($"{{\"error\":\"not_implemented\",\"path\":\"{path}\"}}")}\r\n" +
                               "Connection: close\r\n\r\n" +
                               $"{{\"error\":\"not_implemented\",\"path\":\"{path}\"}}";
                await stream.WriteAsync(Encoding.ASCII.GetBytes(notFound), ct);
            }
        }
        catch (Exception ex)
        {
            Log($"Auth error: {ex.Message}");
            File.AppendAllText("mockauth.log", $"[{DateTime.Now:HH:mm:ss}] ERROR: {ex}\n");
        }
        finally
        {
            client.Close();
        }
    }

    private Dictionary<string, string> ParseFormData(string body)
    {
        var dict = new Dictionary<string, string>();
        var pairs = body.Split('&');
        foreach (var pair in pairs)
        {
            var kv = pair.Split('=');
            if (kv.Length == 2)
            {
                dict[Uri.UnescapeDataString(kv[0])] = Uri.UnescapeDataString(kv[1]);
            }
        }
        return dict;
    }

    private async Task<(bool ok, uint netid, string name, string error)> AuthenticateAsync(string email, string password)
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
            var content = new FormUrlEncodedContent(new[]
            {
                new KeyValuePair<string, string>("email", email),
                new KeyValuePair<string, string>("password", password)
            });

            var resp = await http.PostAsync("http://localhost:8040/wsgenesis/api_login.php", content);
            var json = await resp.Content.ReadAsStringAsync();
            
            var doc = JsonDocument.Parse(json);
            bool ok = doc.RootElement.GetProperty("ok").GetBoolean();
            
            if (ok)
            {
                uint netid = (uint)doc.RootElement.GetProperty("netid").GetInt32();
                string name = doc.RootElement.GetProperty("name").GetString() ?? "";
                return (true, netid, name, "");
            }
            else
            {
                string error = doc.RootElement.GetProperty("error").GetString() ?? "Erro desconhecido";
                return (false, 0, "", error);
            }
        }
        catch (Exception ex)
        {
            File.AppendAllText("mockauth.log", $"[{DateTime.Now:HH:mm:ss}] API ERROR: {ex}\n");
            return (false, 0, "", $"Erro de conexão: {ex.Message}");
        }
    }

    private void Log(string msg) => OnLog?.Invoke($"[{DateTime.Now:HH:mm:ss}] {msg}");
}