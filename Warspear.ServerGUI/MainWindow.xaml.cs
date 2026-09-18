using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using Warspear.DBServer.Core;

namespace Warspear.ServerGUI;

public partial class MainWindow : Window
{
    [DllImport("kernel32.dll")]
    private static extern bool AllocConsole();

    [DllImport("kernel32.dll")]
    private static extern bool FreeConsole();

    private Warspear.GameServer.Core.GameServer? _gameServer;
    private DatabaseServer? _dbServer;
    private DateTime _startTime;
    private System.Timers.Timer? _statusTimer;

    public MainWindow()
    {
        InitializeComponent();
    }

    private async void BtnStart_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            AllocConsole();

            _dbServer = new DatabaseServer(8050);
            _dbServer.OnLog += msg => Dispatcher.BeginInvoke(() => AppendLog(msg));
            await _dbServer.StartAsync();

            _gameServer = new Warspear.GameServer.Core.GameServer(15103);
            _gameServer.OnLog += msg => Dispatcher.BeginInvoke(() => AppendLog(msg));
            await _gameServer.StartAsync();

            _startTime = DateTime.Now;
            _statusTimer = new System.Timers.Timer(1000);
            _statusTimer.Elapsed += (_, _) => Dispatcher.Invoke(UpdateStatus);
            _statusTimer.Start();

            BtnStart.IsEnabled = false;
            BtnStop.IsEnabled = true;
            BtnRestart.IsEnabled = true;
            TxtStatus.Text = "Running";
            TxtStatus.Foreground = new SolidColorBrush(Colors.LimeGreen);

            AppendLog("Server started successfully!");
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Error starting: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void BtnStop_Click(object sender, RoutedEventArgs e)
    {
        _gameServer?.Stop();
        _dbServer?.Stop();
        _statusTimer?.Stop();
        FreeConsole();

        BtnStart.IsEnabled = true;
        BtnStop.IsEnabled = false;
        BtnRestart.IsEnabled = false;
        TxtStatus.Text = "Stopped";
        TxtStatus.Foreground = new SolidColorBrush(Colors.Red);
        TxtPlayers.Text = "Players: 0";

        AppendLog("Server stopped.");
    }

    private void BtnRestart_Click(object sender, RoutedEventArgs e)
    {
        AppendLog("Restarting server...");
        BtnStop_Click(sender, e);
        Thread.Sleep(1000);
        BtnStart_Click(sender, e);
    }

    protected override void OnClosed(EventArgs e)
    {
        _gameServer?.Stop();
        _dbServer?.Stop();
        _statusTimer?.Stop();
        FreeConsole();
        base.OnClosed(e);
    }

    private void UpdateStatus()
    {
        var uptime = DateTime.Now - _startTime;
        TxtUptime.Text = $"Uptime: {uptime:hh\\:mm\\:ss}";
        TxtPlayers.Text = $"Players: {_gameServer?.PlayerCount ?? 0}";
    }

    private void AppendLog(string msg)
    {
        var line = $"[{DateTime.Now:HH:mm:ss}] {msg}\n";
        LogBox.AppendText(line);
        LogScroll.ScrollToEnd();
    }
}
