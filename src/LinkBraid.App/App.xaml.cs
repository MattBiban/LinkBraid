using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Threading;
using LinkBraid.Core;
using LinkBraid.Core.Adapters;
using LinkBraid.Core.Health;
using LinkBraid.Core.MainConnection;
using LinkBraid.Core.Restoring;
using LinkBraid.Core.SpeedTesting;
using LinkBraid.Core.Updating;
using LinkBraid.Core.Windows;

namespace LinkBraid.App;

public partial class App : Application
{
    private readonly string[] _args;
    private readonly EventWaitHandle? _showRequested, _quitRequested;
    private readonly CancellationTokenSource _stopping = new();
    private readonly SharedLineCheck _sharedLines = new();
    private readonly HashSet<string> _toldInTray = [];
    private string _onlineBefore = "";
    private SettingsStore _settings = null!;
    private SystemProxySwitch _systemProxy = null!;
    private LineProber? _prober;
    private Engine _engine = null!;
    private MainViewModel _view = null!;
    private MainWindow _window = null!;
    private TrayIcon? _tray;
    private UpdatesViewModel _updates = null!;
    private SpeedTestViewModel _speedTest = null!;
    private string? _updateToldInTray;
    private bool _isQuitting;

    /// <param name="showRequested">Set by a second start of the app. Null for sample data, which never touches Windows.</param>
    /// <param name="quitRequested">Set by the setup before it replaces or removes the app.</param>
    public App(string[] args, EventWaitHandle? showRequested = null, EventWaitHandle? quitRequested = null)
    {
        _args = args;
        _showRequested = showRequested;
        _quitRequested = quitRequested;
    }

    private bool IsSample => _showRequested is null;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        if (!IsSample) Program.RestoreEverything();

        var folder = IsSample ? Path.Combine(Path.GetTempPath(), "LinkBraid sample") : SettingsStore.DefaultFolder;
        _settings = new SettingsStore(Path.Combine(folder, "settings.json"));
        ThemeColours.Use(_settings.Current.Look);
        var restore = new RestoreFile(IsSample ? Path.Combine(folder, "restore.json") : Program.RestorePath);
        var sample = IsSample ? new SampleLines(_args is [_, var number] && int.TryParse(number, out var count) ? count : 3) : null;
        _systemProxy = new SystemProxySwitch(sample is null ? new WindowsProxy() : new PretendProxy(), restore);
        CreateEngine(sample, restore);
        CreateWindow(folder);

        AppDomain.CurrentDomain.UnhandledException += (_, _) => _systemProxy.TurnOff();
        SessionEnding += (_, _) => StopEngine();
        WhenSet(_showRequested, ShowWindow, once: false);
        WhenSet(_quitRequested, Quit, once: true);
        if (!_args.Contains(Program.Tray)) ShowWindow();
    }

    private void WhenSet(EventWaitHandle? signal, Action action, bool once)
    {
        if (signal is not null) ThreadPool.RegisterWaitForSingleObject(signal, (_, _) => Dispatcher.BeginInvoke(action), null, Timeout.Infinite, once);
    }

    private void CreateEngine(SampleLines? sample, RestoreFile restore)
    {
        var icmp = new IcmpPinger();
        var source = sample ?? (IAdapterSource)new WindowsAdapterSource();
        _prober = sample is null ? new LineProber(icmp, new TcpPinger()) : null;
        IMainSwitch mainSwitch = sample is null
            ? new HelperClient(restore, new WindowsInterfaceMetrics(), new WindowsAdapterSource().Read, StartHelper)
            : new PretendMainSwitch(sample);
        _engine = new Engine(_settings, _systemProxy, mainSwitch, IsSample ? null : new SafetyNet())
        {
            Programs = IsSample ? null : new OpenPrograms(),
            FindSteadiest = _prober is null ? null : async (lines, cancel) =>
            {
                var pings = await SteadyTest.RunAsync(lines.Select(l => l.Adapter), icmp, _prober.TargetInUse, cancel);
                var best = SteadyTest.Pick(pings);
                return (best, best is { } id ? PingStats.Median(pings[id].OfType<double>()) : 0);
            },
        };

        var monitor = new AdapterMonitor(source, sample ?? (ILineProber)_prober!, () => _settings.Current);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        monitor.Updated += lines =>
        {
            _engine.SilentTarget = _prober is { TargetIsSilent: true } ? _settings.Current.PingTarget : null;
            _engine.Update(clock.Elapsed, lines);
        };
        if (!IsSample)
        {
            monitor.Updated += CheckSharedLines;
            monitor.Updated += RememberNetworks;
            _ = UsePingTargetAsync(_settings.Current.PingTarget);
        }

        _ = Task.Run(() => monitor.RunAsync(_stopping.Token));
    }

    private void CreateWindow(string folder)
    {
        _window = new MainWindow();
        _updates = new UpdatesViewModel(new Updater(Path.Combine(folder, "update")), _settings)
        {
            Disturbs = () => _engine.State is { IsCombining: true } or { IsGaming: true },
            Confirm = _window.Confirm,
        };
        _speedTest = new SpeedTestViewModel(IsSample ? new PretendSpeedProgram() : new OoklaProgram(Path.Combine(folder, "speedtest")), _settings, () => _engine.State)
        {
            Confirm = _window.Confirm,
            TellBusy = busy => _engine.IsSpeedTesting = busy,
            ColourOf = line => _view.Graph.ColourOf(line),
        };
        _view = new MainViewModel(_settings, _window.Confirm, _engine) { ConnectWiFi = ConnectWiFi, Updates = _updates, SpeedTest = _speedTest };
        _window.DataContext = _view;
        _window.OpenSettings = () => new SettingsWindow { Owner = _window, DataContext = new SettingsViewModel(_settings, UsePingTargetAsync) { UseLook = ThemeColours.Use, Updates = _updates } }.ShowDialog();
        _window.Closing += (_, e) =>
        {
            if (_isQuitting) return;
            e.Cancel = true;
            // Later, because Quit closes the window itself, and that is an error while it is still busy with this close.
            if (IsSample) Dispatcher.BeginInvoke(Quit);
            else _window.Hide();
        };
        if (!IsSample)
        {
            _tray = new TrayIcon(_view, ShowWindow, Quit);
            LookForUpdates();
        }

        // Not InvokeAsync: that would hide an error in a task nobody looks at, and the window would silently stop updating.
        _engine.Changed += state => Dispatcher.BeginInvoke(() =>
        {
            _view.Show(state);
            TellInTray(state);
        });
    }

    private void LookForUpdates()
    {
        _updates.Changed += () =>
        {
            if (_window.IsVisible || _updates.Notice is not { Action: NoticeAction.Update } update || _updateToldInTray == update.Key) return;
            _updateToldInTray = update.Key;
            _tray?.Tell($"{update.Text} Open LinkBraid to update.");
        };
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        timer.Tick += (_, _) => _ = _updates.TickAsync(clock.Elapsed);
        timer.Start();
    }

    private void ShowWindow()
    {
        _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    /// <summary>Warnings must not go unseen while the window is closed. Each one is told once.</summary>
    private void TellInTray(EngineState state)
    {
        var warnings = state.Notices.Where(n => n.Kind == NoticeKind.Warning || n.Action is NoticeAction.AllowSwitching or NoticeAction.SwitchBack).ToList();
        _toldInTray.IntersectWith(warnings.Select(n => n.Key));
        foreach (var notice in warnings.Where(n => _toldInTray.Add(n.Key)))
        {
            if (!_window.IsVisible) _tray?.Tell(notice.Text);
        }
    }

    private static bool StartHelper(string pipe)
    {
        using var helper = Program.StartSelf([Program.Helper, pipe, Environment.ProcessId.ToString()], asAdministrator: true);
        return helper is not null;
    }

    /// <summary>Returns what is wrong with the target, or nothing when it is in use now.</summary>
    private async Task<string> UsePingTargetAsync(string target)
    {
        try
        {
            var address = IPAddress.TryParse(target, out var literal) ? literal : (await Dns.GetHostAddressesAsync(target, AddressFamily.InterNetwork)).FirstOrDefault();
            if (address is not { AddressFamily: AddressFamily.InterNetwork }) return "Use an IPv4 address or a server name.";
            _prober?.Target = address;
            return "";
        }
        catch (Exception e) when (e is SocketException or ArgumentException)
        {
            return $"{target} could not be found.";
        }
    }

    private async void CheckSharedLines(IReadOnlyList<Line> lines)
    {
        var online = lines.Where(l => l.IsOnline).Select(l => l.Adapter).ToList();
        var now = string.Join(' ', online.Select(a => $"{a.Id}{a.Address}"));
        if (Interlocked.Exchange(ref _onlineBefore, now) == now) return;
        try
        {
            _engine.SharedLines = await _sharedLines.CheckAsync(online);
        }
        catch (Exception e)
        {
            System.Diagnostics.Trace.TraceError($"Comparing the lines failed: {e}");
        }
    }

    private void RememberNetworks(IReadOnlyList<Line> lines)
    {
        foreach (var wifi in lines.Where(l => l.IsOnline && l.Adapter is { Kind: AdapterKind.WiFi, NetworkName: not null }).Select(l => l.Adapter))
        {
            if (_settings.Current.LastNetworks.GetValueOrDefault(wifi.Id) != wifi.NetworkName)
                _settings.Update(s => s with { LastNetworks = s.LastNetworks.SetItem(wifi.Id, wifi.NetworkName!) });
        }
    }

    private void ConnectWiFi()
    {
        var wifi = _engine.State.Lines.Where(l => l.Adapter is { Kind: AdapterKind.WiFi, State: AdapterState.Disconnected }).MinBy(l => l.Adapter.WindowsName, StringComparer.Ordinal);
        if (wifi is not null) WiFi.Connect(wifi.Id, _settings.Current.LastNetworks.GetValueOrDefault(wifi.Id));
    }

    private void Quit()
    {
        if (_isQuitting) return;
        _isQuitting = true;
        _speedTest.Stop();
        _tray?.Dispose();
        _window.Close();
        StopEngine();
        Shutdown();
    }

    /// <summary>Runs on another thread, because the window's thread waits for it here.</summary>
    private void StopEngine()
    {
        _stopping.Cancel();
        Task.Run(_engine.StopAsync).Wait(TimeSpan.FromSeconds(8));
    }
}
