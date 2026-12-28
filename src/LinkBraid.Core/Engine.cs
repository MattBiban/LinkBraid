using LinkBraid.Core.Adapters;
using LinkBraid.Core.Combining;
using LinkBraid.Core.Health;
using LinkBraid.Core.MainConnection;
using LinkBraid.Core.Restoring;

namespace LinkBraid.Core;

/// <summary>Extra protection while the Windows proxy points at this app, for when the app is killed or the PC loses power.</summary>
public interface ISafetyNet
{
    void Arm();
    void Disarm();
}

/// <summary>Ties the parts together: gets the lines once a second, follows the rules, and says what the window should show.</summary>
public sealed class Engine(SettingsStore settings, SystemProxySwitch systemProxy, IMainSwitch mainSwitch, ISafetyNet? safetyNet = null)
{
    private const int PreferredPort = 47810;
    private const int LinesToCombine = 2;
    private static readonly TimeSpan CheckProxyEvery = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan LookForGamesEvery = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan RepeatSwitchAfter = TimeSpan.FromSeconds(5);

    private readonly Lock _lock = new();
    private readonly Combiner _combiner = new();
    private readonly MainConnectionRules _rules = new();
    private readonly HashSet<Guid> _wasUsable = [];
    private readonly Dictionary<Guid, string> _dropped = [];
    private IReadOnlyList<Line> _lines = [];
    private TimeSpan _now;
    private TimeSpan _proxyCheckedAt;
    private (Guid Line, TimeSpan At)? _asked;
    private bool _isCombining, _isGaming, _isTesting, _proxyTakenOver, _needsPermission;
    private GamingWatch? _watch;
    private string? _gamingWarning;
    private IReadOnlyList<(string Program, Line Line)> _leftBehind = [];
    private TimeSpan? _lookedForGamesAt;

    /// <summary>Raised after every update, on whatever thread caused it.</summary>
    public event Action<EngineState>? Changed;

    public EngineState State { get; private set; } = new();

    /// <summary>Tests which line has the steadiest ping. Also returns that line's normal ping.</summary>
    public Func<IReadOnlyList<Line>, CancellationToken, Task<(Guid? Line, double NormalPing)>>? FindSteadiest { get; init; }

    /// <summary>Tells games from other programs, so they stay on the main line, and shows in Gaming mode when one is still on another. Null leaves both out.</summary>
    public IOpenPrograms? Programs { get; init => _combiner.Programs = field = value; }

    /// <summary>Pairs of lines that lead to the same internet line.</summary>
    public IReadOnlyList<(Guid First, Guid Second)> SharedLines { get; set; } = [];

    /// <summary>A ping target that never answers, so ping is measured to the default one.</summary>
    public string? SilentTarget { get; set; }

    /// <summary>While a speed test fills the lines, ping never changes the main line.</summary>
    public bool IsSpeedTesting { get; set; }

    /// <summary>The line that proxy traffic stays off in Gaming mode.</summary>
    public Guid? KeptClear => _isGaming ? WindowsLine(_lines, null)?.Id : null;

    public void Update(TimeSpan now, IReadOnlyList<Line> lines)
    {
        EngineState state;
        lock (_lock)
        {
            var current = settings.Current;
            _now = now;
            _lines = lines = [.. lines.Select(l => l with { IsTicked = current.Ticked.Contains(l.Id) })];

            var candidates = lines.Where(l => l.IsTicked).Select(l => new MainCandidate(l.Id, l.IsUsable, l.PingMs, l.State == LineState.Checking)).ToList();
            _rules.IgnorePing = IsSpeedTesting;
            var decision = _rules.Update(now, candidates, current.Ticked.Contains, current.Main, _isGaming, WindowsLine(lines, null)?.Id);
            if (decision.Change != MainChange.None && _isGaming) Watch(null);

            _combiner.Update(lines, current, KeptClear, GamesLine(lines)?.Id);
            CheckCombining(now, current);
            FollowMain();
            TrackDrops(current);
            CheckGaming();
            LookForGames();
            State = state = Describe(current);
        }

        Changed?.Invoke(state);
    }

    public Task SetCombiningAsync(bool on)
    {
        lock (_lock)
        {
            _proxyTakenOver = false;
            if (on && !_isCombining && CountReady() >= LinesToCombine)
            {
                var port = _combiner.Start(PreferredPort);
                safetyNet?.Arm();
                systemProxy.TurnOn(port);
                _isCombining = true;
            }
            else if (!on) StopCombining();
        }

        Refresh();
        return Task.CompletedTask;
    }

    /// <summary>The user picked a main connection, so asking for administrator rights is expected now.</summary>
    public async Task ChooseMainAsync(MainChoice choice)
    {
        settings.Update(s => s with { Main = choice, Ticked = choice.Line is { } line ? s.Ticked.Add(line) : s.Ticked });
        Refresh();
        if (_needsPermission) await AllowSwitchingAsync();
    }

    public async Task SetGamingAsync(bool on)
    {
        List<Line> ready;
        lock (_lock)
        {
            _isGaming = on;
            _watch = null;
            _gamingWarning = null;
            ready = [.. _lines.Where(l => l.IsTicked && l.IsUsable)];
            _isTesting = on && ready.Count > 1 && settings.Current.Main.Mode == MainMode.LowestPing && FindSteadiest is not null;
            if (on && !_isTesting) Watch(null);
        }

        Refresh();
        if (!_isTesting) return;

        var (steadiest, normal) = await FindSteadiest!(ready, CancellationToken.None);
        lock (_lock)
        {
            _isTesting = false;
            if (!_isGaming) return;
            if (steadiest is { } line) _rules.LockOn(line);
        }

        Refresh();
        lock (_lock) Watch(_rules.Current == steadiest ? normal : null);
        if (_needsPermission) await AllowSwitchingAsync();
    }

    public async Task AllowSwitchingAsync()
    {
        if (await mainSwitch.StartAsync()) _asked = null;
        Refresh();
    }

    public void SwitchBack()
    {
        lock (_lock) _rules.SwitchBack();
        Refresh();
    }

    /// <summary>Puts every Windows setting back. Browsing is restored first, before anything that could take time.</summary>
    public async Task StopAsync()
    {
        lock (_lock) StopCombining();
        await mainSwitch.DisposeAsync();
        await _combiner.StopAsync();
    }

    /// <summary>Applies changed settings at once instead of at the next reading.</summary>
    public void Refresh() => Update(_now, _lines);

    private int CountReady() => _lines.Count(l => l.IsTicked && l.IsOnline);

    /// <summary>Only the Windows setting changes. Downloads that are still running through the proxy may finish.</summary>
    private void StopCombining()
    {
        systemProxy.TurnOff();
        safetyNet?.Disarm();
        _isCombining = false;
    }

    private void CheckCombining(TimeSpan now, AppSettings current)
    {
        if (!_isCombining) return;
        if (current.Ticked.Count < LinesToCombine) StopCombining();
        else if (now - _proxyCheckedAt >= CheckProxyEvery)
        {
            _proxyCheckedAt = now;
            if (systemProxy.IsOn) return;
            StopCombining();
            _proxyTakenOver = true;
        }
    }

    /// <summary>The line with the cheapest default route. A VPN comes first when it is active, so it is only looked at when asked for.</summary>
    private static Line? WindowsLine(IEnumerable<Line> lines, Guid? wanted) =>
        lines.Where(l => l.Adapter.CanHaveInternet && (l.Id == wanted || !l.Adapter.RunsOverAnotherLine)).MinBy(l => l.Adapter.DefaultRouteCost);

    /// <summary>Where Windows sends games and calls now. With a VPN on, that is the VPN.</summary>
    private static Line? GamesLine(IEnumerable<Line> lines) => lines.Where(l => l.Adapter.CanHaveInternet).MinBy(l => l.Adapter.DefaultRouteCost);

    private void FollowMain()
    {
        _needsPermission = false;
        if (_rules.Current is not { } wanted)
        {
            if (_asked is null) return;
            _asked = null;
            _ = mainSwitch.RestoreAsync();
            return;
        }

        if (_lines.FirstOrDefault(l => l.Id == wanted) is not { Adapter.CanHaveInternet: true } || WindowsLine(_lines, wanted)?.Id == wanted) return;
        if (!mainSwitch.IsRunning)
        {
            _needsPermission = !IsBackByItself();
            return;
        }

        if (_asked is { } asked && asked.Line == wanted && _now - asked.At < RepeatSwitchAfter) return;
        _asked = (wanted, _now);
        _ = mainSwitch.SetMainAsync(wanted);
    }

    /// <summary>
    /// The main line came back and Windows already uses it again. Asking to leave it now, only to return within half a minute, would help nobody.
    /// In Gaming mode the game may be on the other line, so there the question stays.
    /// </summary>
    private bool IsBackByItself() =>
        !_isGaming && WindowsLine(_lines, null) is { State: LineState.Online or LineState.Checking } line && line.Id == _rules.WaitingFor;

    private void TrackDrops(AppSettings current)
    {
        foreach (var line in _lines.Where(l => l.IsTicked && l.IsUsable))
        {
            _wasUsable.Add(line.Id);
            _dropped.Remove(line.Id);
        }

        foreach (var id in _wasUsable.Where(id => !_lines.Any(l => l.Id == id && l.IsUsable)).ToList())
        {
            _wasUsable.Remove(id);
            _dropped[id] = NameOf(id) ?? State.Lines.FirstOrDefault(l => l.Id == id)?.Name ?? "A connection";
        }

        foreach (var id in _dropped.Keys.Where(id => !current.Ticked.Contains(id)).ToList()) _dropped.Remove(id);
    }

    private void Watch(double? normalPing)
    {
        if (normalPing is null) normalPing = _lines.FirstOrDefault(l => l.Id == _rules.Current)?.PingMs;
        _watch = normalPing is { } ping ? new GamingWatch(ping) : null;
    }

    private void CheckGaming()
    {
        if (_isGaming && _watch is null && !_isTesting) Watch(null);
        _gamingWarning = _isGaming && _lines.FirstOrDefault(l => l.Id == _rules.Current) is { IsUsable: true } main
            ? _watch?.Update(_now, main.Name, main.PingMs, main.LostProbes)
            : null;
    }

    /// <summary>Only in Gaming mode. With a VPN on, its own connection runs over another line, and that is as it should be.</summary>
    private void LookForGames()
    {
        if (!_isGaming || Programs is null || GamesLine(_lines) is not { Adapter.RunsOverAnotherLine: false } main)
        {
            (_leftBehind, _lookedForGamesAt) = ([], null);
            return;
        }

        if (_lookedForGamesAt is { } before && _now - before < LookForGamesEvery) return;
        _lookedForGamesAt = _now;
        _leftBehind = LeftBehind.Find(Programs.Read(), _lines, main.Id, _combiner.Carried, Programs.NameOf);
    }

    private string? NameOf(Guid? id) => _lines.FirstOrDefault(l => l.Id == id)?.Name;

    private EngineState Describe(AppSettings current)
    {
        var main = GamesLine(_lines);
        var ready = CountReady();
        return new EngineState
        {
            Lines = _lines,
            IsCombining = _isCombining,
            CanCombine = _isCombining || ready >= LinesToCombine,
            CombineHint = CombineHint(current, ready),
            IsGaming = _isGaming,
            CanGame = _isGaming || _lines.Any(l => l.IsTicked && l.IsUsable),
            GamingHint = GamingHint(main),
            MainLine = main?.Id,
            MainStatus = main is null ? "" : $"Games and calls use {main.Name} now.",
            Connections = _isCombining ? _lines.Where(l => l.IsTicked).ToDictionary(l => l.Id, l => _combiner.Chooser.OpenOn(l.Id)) : new Dictionary<Guid, int>(),
            Notices = [.. Notices(main)],
        };
    }

    private string CombineHint(AppSettings current, int ready)
    {
        if (_isCombining)
        {
            var used = _lines.Where(l => l.IsTicked && l.IsUsable).ToList();
            if (used.Any(l => l.Id != KeptClear)) used.RemoveAll(l => l.Id == KeptClear);
            return used.Count == 0 ? "None of your ticked connections is online" : $"New connections are shared across {Join(used)}";
        }

        if (ready >= LinesToCombine) return $"Share browsing and downloads across {Join(_lines.Where(l => l.IsTicked && l.IsOnline))}";
        return current.Ticked.Count >= LinesToCombine ? "Fewer than two ticked connections are online" : "Tick at least two connections";
    }

    private string GamingHint(Line? main)
    {
        if (_isTesting) return "Testing which line is steadiest. This takes 15 seconds.";
        if (!_isGaming) return _lines.Any(l => l.IsTicked) ? "Keeps your ping steady while the other lines carry everything else" : "Tick at least one connection";
        if (main is null) return "Waiting for a connection";
        var others = _lines.Where(l => l.IsTicked && l.IsUsable && l.Id != main.Id).ToList();
        if (others.Count == 0) return $"{main.Name} is locked. There is no other line to move downloads to.";
        return _isCombining
            ? $"{main.Name} is locked for your game. Browsing and downloads use {Join(others)}."
            : $"{main.Name} is locked for your game. Turn on Combine to move browsing and downloads off it.";
    }

    private IEnumerable<Notice> Notices(Line? main)
    {
        var wanted = NameOf(_rules.Current);
        foreach (var (id, name) in _dropped)
        {
            if (id == _rules.WaitingFor) yield return new($"drop {id}", NoticeKind.Warning, $"{name} dropped. Games and calls move to {wanted}. A running game may need to reconnect.");
            else if (main is not null && main.Id != id) yield return new($"drop {id}", NoticeKind.Warning, $"{name} dropped. {main.Name} is still your main connection.");
            else yield return new($"drop {id}", NoticeKind.Warning, $"{name} dropped.");
        }

        if (_rules.CanSwitchBack && NameOf(_rules.WaitingFor) is { } original)
            yield return new("switch back", NoticeKind.Info, $"{original} works again. Switching back can disconnect a running game.", NoticeAction.SwitchBack);
        if (_needsPermission)
            yield return new($"permission {_rules.Current}", NoticeKind.Info, $"{wanted} should be your main connection now. Windows needs your permission to switch.", NoticeAction.AllowSwitching);
        foreach (var (program, line) in _leftBehind.Where(l => main is not null && l.Line.Id != main.Id))
            yield return new($"left {program} {line.Id}", NoticeKind.Info, $"{program} is still on {line.Name}. Restart it, or log out and in, to move it to {main!.Name}.");
        if (_gamingWarning is not null) yield return new("gaming", NoticeKind.Warning, _gamingWarning);
        if (_proxyTakenOver) yield return new("proxy", NoticeKind.Warning, "Another program changed the Windows proxy setting, so Combine was turned off.");
        if (SilentTarget is not null) yield return new($"target {SilentTarget}", NoticeKind.Info, $"{SilentTarget} does not answer ping, so ping is measured to 1.1.1.1 instead.");

        foreach (var (first, second) in SharedLines)
        {
            if (_lines.FirstOrDefault(l => l.Id == first) is { IsOnline: true } a && _lines.FirstOrDefault(l => l.Id == second) is { IsOnline: true } b)
                yield return new($"shared {first} {second}", NoticeKind.Info, $"{a.Name} and {b.Name} seem to share one internet line, so combining them adds no speed.");
        }

        if (_lines.Where(l => l.IsOnline && !l.Adapter.RunsOverAnotherLine).Take(2).ToList() is not [var only]) yield break;
        var wifi = _lines.Where(l => l.Adapter is { Kind: AdapterKind.WiFi, State: AdapterState.Disconnected }).MinBy(l => l.Adapter.WindowsName, StringComparer.Ordinal);
        yield return wifi is not null && only.Adapter.Kind != AdapterKind.WiFi && !_dropped.ContainsKey(wifi.Id)
            ? new("wifi", NoticeKind.Info, $"{wifi.Name} is not connected. Connect it to combine it with {only.Name}.", NoticeAction.ConnectWiFi)
            : new("one line", NoticeKind.Info, $"Only {only.Name} is online. Combining needs at least two connections.");
    }

    private static string Join(IEnumerable<Line> lines) => lines.Select(l => l.Name).ToList() switch
    {
        [.. var most, var last] when most.Count > 0 => $"{string.Join(", ", most)} and {last}",
        var names => string.Join("", names),
    };
}
