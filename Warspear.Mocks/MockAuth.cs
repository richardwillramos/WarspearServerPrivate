using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace Warspear.Mocks;

/// <summary>
/// Mock Auth Server (port 9444).
/// Autentica contra ws_genesis.accounts (email/password) e retorna netid.
/// </summary>
public sealed class MockAuth
{
    private readonly TcpListener _listener;
    private readonly string _wsGenesisUrl;
    private readonly CancellationTokenSource _cts = new();
    public event Action<string>? OnLog;

    public MockAuth(int port = 9444, string wsGenesisUrl = "http://127.0.0.1/wsgenesis/api_login.php")
    {
        _listener = new TcpListener(IPAddress.Any, port);
        _listener.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        _wsGenesisUrl = wsGenesisUrl;
    }

    public async Task StartAsync()
    {
        _listener.Start();
        Log($"MockAuth started on port 9444 (ws_genesis: {_wsGenesisUrl})");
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

            // Parse HTTP POST
            if (request.Contains("POST"))
            {
                // Extract body
                int bodyStart = request.IndexOf("\r\n\r\n");
                if (bodyStart >= 0)
                {
                    string body = request.Substring(bodyStart + 4);
                    
                    // Parse form data
                    var dict = ParseFormData(body);
                    string email = dict.GetValueOrDefault("email", "");
                    string password = dict.GetValueOrDefault("password", "");

                    var (success, netid, name, error) = await AuthenticateAsync(email, password);

                    string json;
                    if (success)
                    {
                        json = JsonSerializer.Serialize(new { ok = true, netid, name });
                    }
                    else
                    {
                        json = JsonSerializer.Serialize(new { ok = false, error });
                    }

                    var response = "HTTP/1.1 200 OK\r\n" +
                                   "Content-Type: application/json; charset=utf-8\r\n" +
                                   $"Content-Length: {json.Length}\r\n" +
                                   "Connection: close\r\n\r\n" +
                                   json;
                    await stream.WriteAsync(Encoding.ASCII.GetBytes(response), ct);
                    Log($"Auth: email={email} success={success} netid={netid} {(success ? "" : "error=" + error)}");
                }
            }
        }
        catch (Exception ex)
        {
            Log($"Auth error: {ex.Message}");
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
            using var http = new HttpClient();
            var content = new FormUrlEncodedContent(new[]
            {
                new KeyValuePair<string, string>("email", email),
                new KeyValuePair<string, string>("password", password)
            });

            var resp = await http.PostAsync(_wsGenesisUrl, content, CancellationToken.None);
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
            return (false, 0, "", $"Erro de conexão: {ex.Message}");
        }
    }

    private void Log(string msg) => OnLog?.Invoke($"[{DateTime.Now:HH:mm:ss}] {msg}");
}