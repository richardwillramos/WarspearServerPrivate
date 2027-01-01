using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;

namespace Warspear.Launcher;

public partial class MainWindow : Window
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(10) };
    private const string ApiUrl = "http://localhost:9444/api_login"; // MockAuth HTTP endpoint
    private const string ClientExe = @"F:\WS\warspear.exe"; // Ajuste se necessário
    private const string ConfigUrl = "http://localhost:8443/ws_config_3.ini";

    public MainWindow()
    {
        InitializeComponent();
        Loaded += MainWindow_Loaded;
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            await CheckServersAsync();
        }
        catch (Exception ex)
        {
            // Log erro mas não crasha
            System.Diagnostics.Debug.WriteLine($"CheckServersAsync error: {ex}");
            Dispatcher.Invoke(() => 
            {
                StatusText.Text = "Erro ao verificar servidores";
                StatusText.Foreground = (SolidColorBrush)FindResource("LogRedColor");
            });
        }
    }

    private async Task CheckServersAsync()
    {
        bool gameOk = await PingPort("127.0.0.1", 15103);
        bool authOk = await PingPort("127.0.0.1", 9444);
        bool configOk = await PingPort("127.0.0.1", 8443);

        bool allOk = gameOk && authOk && configOk;

        // UI updates no Dispatcher
        await Dispatcher.InvokeAsync(() =>
        {
            try
            {
                var greenBrush = (SolidColorBrush)FindResource("BtnGreenColor");
                var dimBrush = (SolidColorBrush)FindResource("TextDim");
                var redBrush = (SolidColorBrush)FindResource("LogRedColor");

                StatusDot.Fill = allOk ? greenBrush : dimBrush;
                StatusText.Text = allOk ? "Todos os servidores online ✓" : "Alguns servidores offline";
                StatusText.Foreground = allOk ? greenBrush : dimBrush;
                LoginBtn.IsEnabled = allOk;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"UI update error: {ex}");
            }
        });
    }

    private async Task<bool> PingPort(string host, int port)
    {
        try
        {
            using var client = new TcpClient();
            var task = client.ConnectAsync(host, port);
            var completed = await Task.WhenAny(task, Task.Delay(2000));
            return completed == task && client.Connected;
        }
        catch { return false; }
    }

    private async void LoginBtn_Click(object sender, RoutedEventArgs e)
    {
        string email = EmailBox.Text.Trim();
        string pass = PassBox.Password;

        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(pass))
        {
            ShowMessage("Preencha e-mail e senha.", false);
            return;
        }

        LoginBtn.IsEnabled = false;
        LoginBtn.Content = "AUTENTICANDO...";
        ShowMessage("", false);
        LogDebug($"Login iniciado: email={email}");

        try
        {
            var form = new FormUrlEncodedContent(new[]
            {
                new KeyValuePair<string, string>("email", email),
                new KeyValuePair<string, string>("password", pass)
            });

            LogDebug($"POST {ApiUrl}...");
            var resp = await _http.PostAsync(ApiUrl, form);
            LogDebug($"Response status: {resp.StatusCode}");

            var json = await resp.Content.ReadAsStringAsync();
            LogDebug($"Response body: {json}");

            var doc = JsonDocument.Parse(json);

            bool ok = doc.RootElement.GetProperty("ok").GetBoolean();

            if (!ok)
            {
                string error = doc.RootElement.GetProperty("error").GetString() ?? "Erro desconhecido";
                ShowMessage($"Falha no login: {error}", false);
                return;
            }

            uint netid = (uint)doc.RootElement.GetProperty("netid").GetInt32();
            string name = doc.RootElement.GetProperty("name").GetString() ?? "";

            LogDebug($"Login OK: netid={netid}, name={name}");

            // Atualiza config do client
            await UpdateClientConfigAsync(netid, name);

            await Dispatcher.InvokeAsync(() =>
            {
                MyNetIdText.Text = netid.ToString();
                MyNameText.Text = name;
                ServerInfoText.Text = "127.0.0.1:15103";
                ConfigPanel.Visibility = Visibility.Visible;

                PlayBtn.Visibility = Visibility.Visible;
                PlayBtn.IsEnabled = true;
                LoginBtn.Content = "✓ LOGADO";
                LoginBtn.Background = GetBrush("BtnGreenColor", Brushes.Green);
            });
            
            // Auto-launch client after successful login
            await Dispatcher.InvokeAsync(async () =>
            {
                await Task.Delay(500); // Brief delay to ensure config is written
                if (File.Exists(ClientExe))
                {
                    try
                    {
                        var psi = new ProcessStartInfo
                        {
                            FileName = ClientExe,
                            WorkingDirectory = Path.GetDirectoryName(ClientExe),
                            UseShellExecute = true
                        };
                        Process.Start(psi);
                        LogDebug("Client auto-launched after login");
                    }
                    catch (Exception ex)
                    {
                        LogDebug($"Auto-launch failed: {ex.Message}");
                    }
                }
            });
            
            ShowMessage($"Login OK! NetID: {netid} | Nome: {name}", true);
        }
        catch (HttpRequestException)
        {
            ShowMessage("Erro de conexão com o servidor de autenticação.", false);
        }
        catch (JsonException)
        {
            ShowMessage("Resposta inválida do servidor.", false);
        }
        catch (Exception ex)
        {
            ShowMessage($"Erro: {ex.Message}", false);
        }
        finally
        {
            await Dispatcher.InvokeAsync(() =>
            {
                if (LoginBtn.Content.ToString() != "✓ LOGADO")
                    LoginBtn.IsEnabled = true;
            });
        }
    }

    private async Task UpdateClientConfigAsync(uint netid, string name)
    {
        try
        {
            // Log to file for debugging
            File.AppendAllText("launcher_debug.log", $"[{DateTime.Now:HH:mm:ss}] UpdateClientConfigAsync called: netid={netid}, name={name}\n");
            
            // Generate config locally instead of fetching from server
            string xml = $@"<?xml version=""1.0"" encoding=""utf-8""?>
<config>
    <server name=""Warspear Local"" ip=""127.0.0.1"" port=""15103"" />
    <master ip=""127.0.0.1"" port=""15104"" />
    <master-prot ip=""127.0.0.1"" port=""15129"" />
    <auth ip=""127.0.0.1"" port=""9444"" />
    <cdn url=""http://127.0.0.1:8040/ws_admin/cdn/"" />
    <netid>{netid}</netid>
</config>";
            
            // Salva em MÚLTIPLOS locais onde o client pode ler
            var paths = new List<string>
            {
                // AppData
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WarspearOnline", "ws_config.xml"),
                // Game directory
                Path.Combine(Path.GetDirectoryName(ClientExe) ?? "", "ws_config.xml"),
                // LocalAppData
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WarspearOnline", "ws_config.xml"),
            };
            
            foreach (var configPath in paths)
            {
                try
                {
                    File.AppendAllText("launcher_debug.log", $"[{DateTime.Now:HH:mm:ss}] Tentando salvar em: {configPath}\n");
                    Directory.CreateDirectory(Path.GetDirectoryName(configPath)!);
                    await File.WriteAllTextAsync(configPath, xml);
                    File.AppendAllText("launcher_debug.log", $"[{DateTime.Now:HH:mm:ss}] Config salvo em: {configPath}\n");
                    LogDebug($"Config salvo em: {configPath}");
                    
                    // Verifica se foi escrito corretamente
                    var written = await File.ReadAllTextAsync(configPath);
                    if (written.Contains($"<netid>{netid}</netid>"))
                        LogDebug($"VERIFICADO: {configPath} contém netid={netid}");
                    else
                        LogDebug($"ERRO: {configPath} NÃO contém netid={netid}!");
                }
                catch (Exception ex)
                {
                    File.AppendAllText("launcher_debug.log", $"[{DateTime.Now:HH:mm:ss}] Erro salvando em {configPath}: {ex}\n");
                    LogDebug($"Erro salvando em {configPath}: {ex.Message}");
                }
            }
            
            // Registry (muitos clients leem daqui)
            Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\WarspearOnline")
                ?.SetValue("netid", netid);
            Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\WarspearOnline")
                ?.SetValue("username", name);
            
            LogDebug($"Registry atualizado: netid={netid}, username={name}");
        }
        catch (Exception ex)
        {
            File.AppendAllText("launcher_debug.log", $"[{DateTime.Now:HH:mm:ss}] ERRO UpdateClientConfigAsync: {ex}\n");
            LogDebug($"Erro atualizando config: {ex.Message}");
            // Fallback: apenas registry
            Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\WarspearOnline")
                ?.SetValue("netid", netid);
        }
    }

    private void PlayBtn_Click(object sender, RoutedEventArgs e)
    {
        if (!File.Exists(ClientExe))
        {
            ShowMessage($"Client não encontrado: {ClientExe}", false);
            return;
        }

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = ClientExe,
                WorkingDirectory = Path.GetDirectoryName(ClientExe),
                UseShellExecute = true
            };
            Process.Start(psi);
            ShowMessage("Client iniciado!", true);
        }
        catch (Exception ex)
        {
            ShowMessage($"Erro ao iniciar client: {ex.Message}", false);
        }
    }

    private void ShowMessage(string msg, bool success)
    {
        Dispatcher.Invoke(() =>
        {
            try
            {
                MsgText.Text = msg;
                var greenBrush = (SolidColorBrush)FindResource("BtnGreenColor");
                var redBrush = (SolidColorBrush)FindResource("LogRedColor");
                MsgText.Foreground = success ? greenBrush : redBrush;
                MsgBorder.Visibility = Visibility.Visible;
            }
            catch
            {
                MsgText.Text = msg;
                MsgText.Foreground = success ? Brushes.LimeGreen : Brushes.Red;
                MsgBorder.Visibility = Visibility.Visible;
            }
        });
    }

    // Helper seguro para recursos
    private SolidColorBrush GetBrush(string key, SolidColorBrush fallback)
    {
        try { return (SolidColorBrush)FindResource(key); }
        catch { return fallback; }
    }

    private void LogDebug(string msg)
    {
        var entry = $"[DEBUG {DateTime.Now:HH:mm:ss.fff}] {msg}";
        System.Diagnostics.Debug.WriteLine(entry);
        Dispatcher.Invoke(() =>
        {
            MsgText.Text = entry;
            MsgText.Foreground = Brushes.Cyan;
            MsgBorder.Visibility = Visibility.Visible;
        });
    }
}