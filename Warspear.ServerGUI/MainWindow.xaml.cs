using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using GS = Warspear.GameServer.Core.GameServer;
using Warspear.Mocks;

namespace Warspear.ServerGUI;

public partial class MainWindow : Window
{
    private GS? _gameServer;
    private MockMaster? _master1, _master2;
    private MockAuth? _auth;
    private MockMux? _mux;
    private MockConfig? _config;
    private readonly List<(DateTime time, string source, string message)> _logs = new();

    public MainWindow()
    {
        InitializeComponent();
        Loaded += MainWindow_Loaded;
        Closing += MainWindow_Closing;
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        Log("System", "Warspear Server Manager iniciado");
        Log("System", "MySQL: ws_genesis (accounts) + warspear (characters)");
        Log("System", "Portas: GameServer=15103, Master=15104/15129, Auth=9444, Mux=9443, Config=8443");
        
        // Auto-start all services
        await Task.Delay(1000);
        StartAll();
    }

    private void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        StopAll();
    }

    private void BtnStartAll_Click(object sender, RoutedEventArgs e)
    {
        StartAll();
    }

    private void BtnStopAll_Click(object sender, RoutedEventArgs e)
    {
        StopAll();
    }

    private void StartAll()
    {
        try
        {
            // GameServer
            _gameServer = new GS(15103);
            _gameServer.OnLog += (msg) => Dispatcher.Invoke(() => Log("GameServer", msg));
            Task.Run(() => _gameServer.StartAsync());

            // Mocks
            _master1 = new MockMaster(15104);
            _master1.OnLog += (msg) => Dispatcher.Invoke(() => Log("Master1", msg));
            Task.Run(() => _master1.StartAsync());

            _master2 = new MockMaster(15129);
            _master2.OnLog += (msg) => Dispatcher.Invoke(() => Log("Master2", msg));
            Task.Run(() => _master2.StartAsync());

            _auth = new MockAuth(9444);
            _auth.OnLog += (msg) => Dispatcher.Invoke(() => Log("Auth", msg));
            Task.Run(() => _auth.StartAsync());

            _mux = new MockMux(9443, 9444);
            _mux.OnLog += (msg) => Dispatcher.Invoke(() => Log("Mux", msg));
            Task.Run(() => _mux.StartAsync());

            _config = new MockConfig(8443);
            _config.OnLog += (msg) => Dispatcher.Invoke(() => Log("Config", msg));
            Task.Run(() => _config.StartAsync());

            UpdateUI(running: true);
            Log("System", "Todos os serviços iniciados com sucesso");
        }
        catch (Exception ex)
        {
            Log("Error", $"Falha ao iniciar: {ex.Message}");
        }
    }

    private void StopAll()
    {
        _gameServer?.Stop();
        _master1?.Stop();
        _master2?.Stop();
        _auth?.Stop();
        _mux?.Stop();
        _config?.Stop();

        _gameServer = null;
        _master1 = _master2 = null;
        _auth = null;
        _mux = null;
        _config = null;

        UpdateUI(running: false);
        Log("System", "Todos os serviços parados");
    }

    private void BtnGameServer_Click(object sender, RoutedEventArgs e)
    {
        if (_gameServer == null)
        {
            _gameServer = new GS(15103);
            _gameServer.OnLog += (msg) => Dispatcher.Invoke(() => Log("GameServer", msg));
            Task.Run(() => _gameServer.StartAsync());
            ((Button)sender).Content = "■ GameServer";
            Log("System", "GameServer iniciado individualmente");
        }
        else
        {
            _gameServer.Stop();
            _gameServer = null;
            ((Button)sender).Content = "▶ GameServer";
            Log("System", "GameServer parado");
        }
    }

    private void BtnMock_Click(object sender, RoutedEventArgs e)
    {
        var tag = ((Button)sender).Tag?.ToString();
        Log("System", $"Mock {tag} toggle clicked (implemente individual se necessário)");
    }

    private void UpdateUI(bool running)
    {
        BtnStartAll.IsEnabled = !running;
        BtnStopAll.IsEnabled = running;
        BtnGameServer.IsEnabled = running;
        BtnMaster1.IsEnabled = running;
        BtnMaster2.IsEnabled = running;
        BtnAuth.IsEnabled = running;
        BtnMux.IsEnabled = running;
        BtnConfig.IsEnabled = running;

        StatusText.Text = running ? "● RODANDO" : "● PARADO";
        StatusText.Foreground = running ? 
            (SolidColorBrush)FindResource("LogGreen") : 
            (SolidColorBrush)FindResource("LogRed");

        if (_gameServer != null)
        {
            PlayerCountText.Text = $"Players: {_gameServer.PlayerCount}";
        }
    }

    private void Log(string source, string message)
    {
        var entry = ($"[{DateTime.Now:HH:mm:ss}] [{source}] {message}");
        _logs.Add((DateTime.Now, source, message));
        
        if (_logs.Count > 1000) _logs.RemoveAt(0);

        var color = source switch
        {
            "Error" => (SolidColorBrush)FindResource("LogRed"),
            "GameServer" => (SolidColorBrush)FindResource("LogGreen"),
            "Auth" or "Master1" or "Master2" => (SolidColorBrush)FindResource("LogYellow"),
            _ => (SolidColorBrush)FindResource("TextLight")
        };

        LogText.Inlines.Add(new Run(entry + "\n") { Foreground = color });
        
        // Auto-scroll using ScrollViewer
        var scrollViewer = FindVisualParent<ScrollViewer>(LogText);
        scrollViewer?.ScrollToEnd();
    }

    private static T? FindVisualParent<T>(DependencyObject child) where T : DependencyObject
    {
        var parent = VisualTreeHelper.GetParent(child);
        while (parent != null)
        {
            if (parent is T t) return t;
            parent = VisualTreeHelper.GetParent(parent);
        }
        return null;
    }

    private void FilterCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // TODO: implement filter
    }

    private void BtnClearLogs_Click(object sender, RoutedEventArgs e)
    {
        LogText.Inlines.Clear();
        _logs.Clear();
    }

    private void BtnCopyLog_Click(object sender, RoutedEventArgs e)
    {
        var fullLog = string.Join(Environment.NewLine, _logs.Select(l => $"[{l.time:HH:mm:ss}] [{l.source}] {l.message}"));
        Clipboard.SetText(fullLog);
        
        // Feedback visual
        var btn = (Button)sender;
        var originalContent = btn.Content;
        btn.Content = "✓ COPIADO!";
        btn.Background = (SolidColorBrush)FindResource("BtnGreenColor");
        
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        timer.Tick += (s, e) =>
        {
            btn.Content = originalContent;
            btn.Background = (SolidColorBrush)FindResource("BtnGoldColor");
            timer.Stop();
        };
        timer.Start();
    }
}