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
    private const string ApiUrl = "http://localhost/wsgenesis/api_login.php";
    private const string ClientExe = @"F:\WS\warspear.exe"; // Ajuste se necessário
    private const string ConfigUrl = "http://localhost:8443/ws_config.xml";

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

        try
        {
            var form = new FormUrlEncodedContent(new[]
            {
                new KeyValuePair<string, string>("email", email),
                new KeyValuePair<string, string>("password", pass)
            });

            var resp = await _http.PostAsync(ApiUrl, form);
            var json = await resp.Content.ReadAsStringAsync();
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

            // Atualiza config do client
            await UpdateClientConfigAsync(netid, name);

            MyNetIdText.Text = netid.ToString();
            MyNameText.Text = name;
            ServerInfoText.Text = "127.0.0.1:15103";
            ConfigPanel.Visibility = Visibility.Visible;

            PlayBtn.Visibility = Visibility.Visible;
            PlayBtn.IsEnabled = true;
            LoginBtn.Content = "✓ LOGADO";
            LoginBtn.Background = (SolidColorBrush)FindResource("BtnGreen");
            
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
            if (LoginBtn.Content.ToString() != "✓ LOGADO")
                LoginBtn.IsEnabled = true;
        }
    }

    private async Task UpdateClientConfigAsync(uint netid, string name)
    {
        try
        {
            // Tenta baixar o ws_config.xml do mock config
            string xml = await _http.GetStringAsync(ConfigUrl);
            
            // Atualiza o netid no XML
            xml = System.Text.RegularExpressions.Regex.Replace(
                xml, @"<netid>\d+</netid>", $"<netid>{netid}</netid>");
            
            // Salva onde o client espera (ajuste conforme necessidade)
            // Opção 1: Arquivo local
            string configPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "WarspearOnline", "ws_config.xml");
            
            Directory.CreateDirectory(Path.GetDirectoryName(configPath)!);
            await File.WriteAllTextAsync(configPath, xml);
            
            // Opção 2: Registry (muitos clients leem daqui)
            Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\WarspearOnline")
                ?.SetValue("netid", netid);
        }
        catch
        {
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
        MsgText.Text = msg;
        MsgText.Foreground = success ? (SolidColorBrush)FindResource("BtnGreen") : (SolidColorBrush)FindResource("LogRed");
        MsgBorder.Visibility = Visibility.Visible;
    }
}