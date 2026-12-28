using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using LinkBraid.App;
using LinkBraid.Core;
using LinkBraid.Core.Adapters;
using LinkBraid.Core.Health;
using LinkBraid.Core.Updating;

namespace LinkBraid.Tests;

/// <summary>Opens the real windows, outside the visible screen, and listens for everything WPF would otherwise only whisper to a debugger.</summary>
public class ScreenTests
{
    private sealed class Listener : TraceListener
    {
        public List<string> Problems { get; } = [];

        public override void Write(string? message)
        {
        }

        public override void WriteLine(string? message) => Problems.Add(message ?? "");
    }

    [Fact]
    public void Every_binding_in_both_windows_finds_its_value()
    {
        var folder = Directory.CreateTempSubdirectory("LinkBraid ").FullName;
        var listener = new Listener();
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                PresentationTraceSources.Refresh();
                PresentationTraceSources.DataBindingSource.Listeners.Add(listener);
                PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Warning;
                new App.App(["--sample", "1"], null).InitializeComponent();
                Open(new SettingsStore(Path.Combine(folder, "settings.json")));
            }
            catch (Exception e)
            {
                failure = e;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(20)), "The windows did not open in time.");
        Directory.Delete(folder, true);
        Assert.Null(failure);
        Assert.Empty(listener.Problems);
    }

    private static void Open(SettingsStore settings)
    {
        EngineState? shown = null;
        settings.Update(s => s with { AcceptedOoklaTerms = true });
        var speedTest = new SpeedTestViewModel(new FakeSpeedProgram(), settings, () => shown!);
        var view = new MainViewModel(settings, _ => true) { SpeedTest = speedTest };
        Line[] lines =
        [
            .. Enumerable.Range(1, 5).Select(n => new Line { Adapter = Sample.Adapter(n) with { IsMetered = n == 3 }, Name = $"Line {n}", State = LineState.Online, IsUsable = true, IsTicked = n < 4, PingMs = n * 3 }),
            new Line { Adapter = Sample.Adapter(6) with { State = AdapterState.Disconnected }, Name = "Line 6" },
        ];
        var state = new EngineState
        {
            Lines = lines, MainLine = Sample.Id(1), IsCombining = true, CanCombine = true, IsGaming = true, CanGame = true, CombineHint = "Hint", GamingHint = "Hint", MainStatus = "Status",
            Connections = new Dictionary<Guid, int> { [Sample.Id(1)] = 3 },
            Notices = [new("a", NoticeKind.Info, "A message", NoticeAction.SwitchBack), new("b", NoticeKind.Warning, "A warning")],
        };

        Show(new MainWindow { DataContext = view }, () =>
        {
            view.Show(shown = state);
            speedTest.StartOrStopCommand.Execute(null);
        });
        Assert.Equal(3, speedTest.Rows.Count);
        Show(new SettingsWindow { DataContext = new SettingsViewModel(settings, _ => Task.FromResult("A problem")) { Updates = new(new Updater(Path.GetTempPath()), settings) } }, () => { });
    }

    private static void Show(Window window, Action fill)
    {
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        (window.Left, window.Top, window.ShowActivated, window.ShowInTaskbar) = (-20000, 0, false, false);
        window.Show();
        fill();
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(500), DispatcherPriority.ApplicationIdle, (_, _) => frame.Continue = false, window.Dispatcher);
        Dispatcher.PushFrame(frame);
        timer.Stop();
        window.Close();
    }
}
