namespace LinkBraid.Core.MainConnection;

/// <summary>A ticked line that could be the main connection.</summary>
/// <param name="IsChecking">Just connected or the app just started, so nobody knows yet whether it works.</param>
public sealed record MainCandidate(Guid Id, bool IsUsable, double? PingMs, bool IsChecking = false);

public enum MainChange { None, Started, Chosen, BetterPing, Dropped, CameBack }

public readonly record struct MainDecision(MainChange Change, Guid? Previous);

/// <summary>
/// Decides which line games and calls should use. Switching can disconnect a game, so it only happens for a good reason:
/// the user chose a line, the main line died, or in an Auto mode another line has been clearly better for a while.
/// </summary>
public sealed class MainConnectionRules
{
    private const double ClearlyBetterMs = 5;
    private static readonly TimeSpan BetterFor = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan BetweenSwitches = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan HealthyBeforeReturn = TimeSpan.FromSeconds(30);

    private readonly Dictionary<Guid, TimeSpan> _betterSince = [];
    private MainChoice? _lastChoice;
    private TimeSpan? _switchedAt;
    private TimeSpan? _healthySince;
    private Guid? _lockOn;
    private bool _switchBack;

    public Guid? Current { get; private set; }

    /// <summary>The real main line while it is down and another one stands in for it.</summary>
    public Guid? WaitingFor { get; private set; }

    /// <summary>In Gaming mode the return is offered as a button, because the game may be on the other line by now.</summary>
    public bool CanSwitchBack { get; private set; }

    /// <summary>A speed test fills the lines, so for now their ping is no reason to switch.</summary>
    public bool IgnorePing { get; set; }

    public void SwitchBack() => _switchBack = true;

    /// <summary>Makes a line main at the next update, for the result of the steadiness test.</summary>
    public void LockOn(Guid line) => _lockOn = line;

    /// <param name="lines">Ticked lines that are plugged in.</param>
    /// <param name="isTicked">Also answers for lines that are unplugged.</param>
    /// <param name="windowsDefault">The line Windows sends new traffic to now.</param>
    public MainDecision Update(TimeSpan now, IReadOnlyList<MainCandidate> lines, Func<Guid, bool> isTicked, MainChoice choice, bool gaming, Guid? windowsDefault)
    {
        var usable = lines.Where(l => l.IsUsable).ToList();
        var isNewChoice = _lastChoice is not null && _lastChoice != choice;
        var isStart = _lastChoice is null;
        _lastChoice = choice;
        if (WaitingFor is { } waiting && !isTicked(waiting)) StopWaiting();

        // At start the right line may answer a moment later than another one. A check ends within seconds, so wait for it.
        var starting = choice.Mode == MainMode.ByName ? choice.Line : windowsDefault;
        if (Current is null && !isNewChoice && lines.Any(l => l.Id == starting && l.IsChecking)) return default;

        if (isNewChoice || Current is not { } current || !isTicked(current))
        {
            if (usable.Count == 0)
            {
                if (Current is { } gone && !isTicked(gone)) Current = null;
                if (isNewChoice || isStart) StopWaiting();
                return default;
            }

            StopWaiting();
            var wanted = choice.Mode == MainMode.ByName ? choice.Line
                : !isNewChoice && usable.Any(l => l.Id == windowsDefault) ? windowsDefault
                : Best(usable, choice).Id;
            if (usable.All(l => l.Id != wanted))
            {
                if (isTicked(wanted!.Value)) WaitingFor = wanted;
                wanted = Best(usable, choice).Id;
            }

            return SwitchTo(wanted!.Value, isNewChoice ? MainChange.Chosen : MainChange.Started, now);
        }

        if (_lockOn is { } steady)
        {
            _lockOn = null;
            if (usable.Any(l => l.Id == steady)) return SwitchTo(steady, MainChange.Chosen, now);
        }

        if (usable.Find(l => l.Id == current) is not { } main)
        {
            if (usable.Count == 0) return default;
            WaitingFor ??= current;
            _healthySince = null;
            return SwitchTo(Best(usable, choice).Id, MainChange.Dropped, now);
        }

        if (Return(now, usable, main, choice, gaming) is { } returned) return returned;
        return choice.Mode == MainMode.ByName || gaming ? default : FollowPing(now, usable, main, choice);
    }

    private MainDecision? Return(TimeSpan now, List<MainCandidate> usable, MainCandidate main, MainChoice choice, bool gaming)
    {
        if (WaitingFor is not { } original) return null;
        if (usable.Find(l => l.Id == original) is not { } candidate)
        {
            _healthySince = null;
            CanSwitchBack = _switchBack = false;
            return null;
        }

        _healthySince ??= now;
        var isReady = now - _healthySince >= HealthyBeforeReturn;
        CanSwitchBack = gaming && isReady;
        if (!isReady || gaming && !_switchBack) return null;
        StopWaiting();
        // An Auto choice would leave a line that got clearly worse again right away.
        if (!gaming && choice.Mode != MainMode.ByName && Advantage(main, candidate, choice) >= ClearlyBetterMs) return null;
        return SwitchTo(original, MainChange.CameBack, now);
    }

    private MainDecision FollowPing(TimeSpan now, List<MainCandidate> usable, MainCandidate main, MainChoice choice)
    {
        if (IgnorePing)
        {
            _betterSince.Clear();
            return default;
        }

        foreach (var line in usable)
        {
            if (line.Id != main.Id && Advantage(line, main, choice) >= ClearlyBetterMs) _betterSince.TryAdd(line.Id, now);
            else _betterSince.Remove(line.Id);
        }

        var ready = usable.Where(l => _betterSince.TryGetValue(l.Id, out var since) && now - since >= BetterFor).ToList();
        if (ready.Count == 0 || now - _switchedAt < BetweenSwitches) return default;
        return SwitchTo(Best(ready, choice).Id, MainChange.BetterPing, now);
    }

    private MainDecision SwitchTo(Guid line, MainChange change, TimeSpan now)
    {
        var previous = Current;
        _betterSince.Clear();
        if (previous == line) return default;
        Current = line;
        if (change != MainChange.Started) _switchedAt = now;
        return new(change, previous);
    }

    private void StopWaiting()
    {
        WaitingFor = null;
        _healthySince = null;
        CanSwitchBack = _switchBack = false;
    }

    private static MainCandidate Best(List<MainCandidate> lines, MainChoice choice) => choice.Mode == MainMode.HighestPing
        ? lines.MaxBy(l => l.PingMs ?? double.MinValue)!
        : lines.MinBy(l => l.PingMs ?? double.MaxValue)!;

    /// <summary>How many milliseconds the first line is better than the second for this choice.</summary>
    private static double Advantage(MainCandidate line, MainCandidate than, MainChoice choice) => (line.PingMs, than.PingMs) switch
    {
        ({ } a, { } b) => choice.Mode == MainMode.HighestPing ? a - b : b - a,
        _ => 0,
    };
}
