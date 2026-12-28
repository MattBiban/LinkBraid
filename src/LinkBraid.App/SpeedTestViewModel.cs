using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LinkBraid.Core;
using LinkBraid.Core.SpeedTesting;

namespace LinkBraid.App;

/// <summary>Ookla's speed test on every ticked line at the same time, so the total is what they really reach together.</summary>
public sealed partial class SpeedTestViewModel(ISpeedProgram program, SettingsStore settings, Func<EngineState> state) : ObservableObject
{
    private const string Choose = "Choose a server or keep the nearest one. The test uses every ticked line at the same time for about half a minute, so pause games and calls first.";
    private const string Searching = "Looking for servers near you…", NoProgram = "Speedtest could not be downloaded from Ookla. Check your internet connection and try again.";
    private const string ServersDiffer = "The result depends on the server, so compare a few.";
    private static readonly SpeedServer Nearest = new(0, "Nearest server");

    private readonly SpeedTester _tester = new(program);
    private CancellationTokenSource? _stop;

    internal Func<string, bool> Confirm { get; init; } = _ => true;

    /// <summary>Told when a test starts and ends, because ping says little while one fills the lines.</summary>
    internal Action<bool> TellBusy { get; init; } = _ => { };

    internal Func<Guid, int?> ColourOf { get; init; } = _ => null;

    public ObservableCollection<SpeedServer> Servers { get; } = [Nearest];
    public ObservableCollection<SpeedRowViewModel> Rows { get; } = [];

    [ObservableProperty] public partial SpeedServer Server { get; set; } = Nearest;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ButtonText), nameof(CanChooseServer))]
    public partial bool IsRunning { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartOrStopCommand))]
    private partial bool IsSearching { get; set; }

    [ObservableProperty] public partial string Status { get; set; } = settings.Current.AcceptedOoklaTerms ? Choose : "It tests every ticked line at the same time, with a server you choose.";
    [ObservableProperty] public partial string TotalDown { get; set; } = "–";
    [ObservableProperty] public partial string TotalUp { get; set; } = "–";
    [ObservableProperty] public partial bool HasTotal { get; set; }

    /// <summary>How much of the whole test is done, from 0 to 1.</summary>
    [ObservableProperty] public partial double Share { get; set; }

    /// <summary>Ookla's program is not downloaded or started before this is false.</summary>
    public bool NeedsTerms => !settings.Current.AcceptedOoklaTerms;

    public bool HasAccepted => !NeedsTerms;
    public bool CanChooseServer => HasAccepted && !IsRunning;
    public string ButtonText => IsRunning ? "Stop" : NeedsTerms ? "Accept" : "Start test";

    internal void Stop() => _stop?.Cancel();

    private bool CanStartOrStop => !IsSearching;

    [RelayCommand(AllowConcurrentExecutions = true, CanExecute = nameof(CanStartOrStop))] // the same button stops it
    private async Task StartOrStopAsync()
    {
        if (_stop is not null)
        {
            Stop();
            return;
        }

        if (NeedsTerms)
        {
            settings.Update(s => s with { AcceptedOoklaTerms = true });
            foreach (var name in new[] { nameof(NeedsTerms), nameof(HasAccepted), nameof(CanChooseServer), nameof(ButtonText) }) OnPropertyChanged(name);
            await FindServersCommand.ExecuteAsync(null); // the user chooses one of them, and then starts the test
            return;
        }

        var lines = LinesToTest();
        if (lines.Count == 0)
        {
            Status = "No line has working internet right now.";
            return;
        }

        if (Question(lines) is { Length: > 0 } question && !Confirm(question)) return;
        using var stop = _stop = new CancellationTokenSource();
        IsRunning = true;
        try
        {
            await TestAsync(lines, stop.Token);
        }
        catch (OperationCanceledException)
        {
            Clear();
            Status = "Test stopped.";
        }
        finally
        {
            _stop = null;
            IsRunning = false;
        }
    }

    /// <summary>Asks after the terms are accepted, and later when the list is opened for the first time.</summary>
    [RelayCommand]
    private async Task FindServersAsync()
    {
        if (NeedsTerms || IsSearching || Servers.Count > 1) return;
        IsSearching = true;
        var before = Status;
        Status = Searching;
        var isReady = program.IsReady || await program.GetAsync(default);
        if (isReady)
        {
            foreach (var server in await _tester.FindServersAsync(default)) Servers.Add(server);
        }

        IsSearching = false;
        Status = !isReady ? NoProgram
            : Servers.Count == 1 ? "The list of servers did not load. Open it to try again, or test with the nearest one."
            : Rows.Count > 0 ? before
            : Choose;
    }

    [RelayCommand]
    private static void OpenPage(string page) => Process.Start(new ProcessStartInfo(page) { UseShellExecute = true })?.Dispose();

    private async Task TestAsync(IReadOnlyList<Line> lines, CancellationToken cancel)
    {
        Clear();
        if (!program.IsReady)
        {
            Status = "Getting Speedtest from Ookla…";
            if (!await program.GetAsync(cancel))
            {
                Status = NoProgram;
                return;
            }
        }

        foreach (var line in lines) Rows.Add(new SpeedRowViewModel(line.Name, ColourOf(line.Id)));
        HasTotal = lines.Count > 1;
        Status = lines.Count > 1 ? $"Testing {lines.Count} lines at the same time" : $"Testing {lines[0].Name}";
        TellBusy(true);
        try
        {
            await Task.WhenAll(lines.Zip(Rows.ToList(), (line, row) => TestAsync(line, row, cancel)));
        }
        finally
        {
            TellBusy(false);
        }

        Status = Rows.All(r => r.Speed.Step == SpeedTestStep.Failed) ? "No result. Check your connections and try again."
            : HasTotal ? $"Several downloads at once can reach the total. A single one uses one line. {ServersDiffer}"
            : state().Lines.Count(l => l.IsUsable) > 1 ? $"Tick Merge on more lines to test them together. {ServersDiffer}"
            : ServersDiffer;
    }

    private async Task TestAsync(Line line, SpeedRowViewModel row, CancellationToken cancel)
    {
        Show(await _tester.TestAsync(line.Adapter.Address!, Server == Nearest ? null : Server.Id, Show, cancel));

        void Show(LineSpeed speed)
        {
            row.Speed = speed;
            Share = Rows.Average(r => r.Speed.Step == SpeedTestStep.Failed ? 1 : r.Speed.Share);
            TotalDown = Total(r => r.Speed.DownBps);
            TotalUp = Total(r => r.Speed.UpBps);
        }
    }

    private string Total(Func<SpeedRowViewModel, double?> speed) => Rows.Any(r => speed(r) is not null) ? Text.Mbps(Rows.Sum(speed) ?? 0) : "–";

    private void Clear()
    {
        Rows.Clear();
        HasTotal = false;
        (Share, TotalDown, TotalUp) = (0, "–", "–");
    }

    /// <summary>The ticked lines. A VPN runs over one of the others, so its speed would be counted twice.</summary>
    private IReadOnlyList<Line> LinesToTest()
    {
        var usable = state().Lines.Where(l => l.IsUsable && l.Adapter.Address is not null).ToList();
        var ticked = usable.Where(l => l.IsTicked && !l.Adapter.RunsOverAnotherLine).ToList();
        return ticked.Count > 0 ? ticked : [.. usable.OrderByDescending(l => l.Id == state().MainLine).Take(1)];
    }

    private string Question(IReadOnlyList<Line> lines)
    {
        List<string> reasons = [];
        if (state().IsGaming) reasons.Add("Gaming mode is on. A speed test fills every line for about half a minute, so your ping goes up.");
        var mobile = lines.Where(l => l.Adapter.MayUseMobileData).Select(l => l.Name).ToList();
        if (mobile.Count > 0) reasons.Add($"{string.Join(" and ", mobile)} may use mobile data. On a fast line, one test can use more than 1 GB.");
        return reasons.Count == 0 ? "" : string.Join("\n\n", [.. reasons, "Test now?"]);
    }
}

/// <summary>The test of one line.</summary>
public sealed partial class SpeedRowViewModel(string name, int? colour) : ObservableObject
{
    /// <summary>What a screen reader says for this item.</summary>
    public override string ToString() => $"{Name}: download {Down}, upload {Up} Mbps, ping {Ping}, {Note}";

    public string Name => name;
    public int? Colour => colour;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Down), nameof(Up), nameof(Ping), nameof(Note))]
    public partial LineSpeed Speed { get; set; } = new();

    public string Down => Speed.DownBps is { } bps ? Text.Mbps(bps) : "–";
    public string Up => Speed.UpBps is { } bps ? Text.Mbps(bps) : "–";
    public string Ping => Speed.PingMs is { } ping ? $"{Text.Number(ping)} ms" : "–";

    public string Note => Speed.Step switch
    {
        SpeedTestStep.Connecting => "Looking for a server…",
        SpeedTestStep.Download => "Testing download…",
        SpeedTestStep.Upload => "Testing upload…",
        SpeedTestStep.Done => Speed.Server,
        _ => "No result",
    };
}
