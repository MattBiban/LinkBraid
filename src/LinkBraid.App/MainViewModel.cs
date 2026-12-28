using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LinkBraid.Core;
using LinkBraid.Core.Adapters;
using LinkBraid.Core.Health;
using LinkBraid.Core.Updating;

namespace LinkBraid.App;

/// <param name="confirm">Shows a question and returns true when the user wants to go on.</param>
public sealed partial class MainViewModel(SettingsStore settings, Func<string, bool> confirm, Engine? engine = null) : ObservableObject
{
    private static readonly MainOptionViewModel[] AutoOptions =
        [new(MainChoice.LowestPing, "Auto: lowest ping"), new(MainChoice.HighestPing, "Auto: highest ping")];

    private readonly HashSet<string> _dismissed = [];
    private EngineState _state = new();
    private bool _isShowing; // changes made while showing a state come from the engine, not from the user

    public ObservableCollection<LineCardViewModel> Cards { get; } = [];
    public ObservableCollection<OtherAdapterViewModel> Others { get; } = [];
    public ObservableCollection<MessageViewModel> Messages { get; } = [];
    public ObservableCollection<MainOptionViewModel> MainOptions { get; } = [.. AutoOptions];
    public GraphViewModel Graph { get; } = new(settings);

    /// <summary>Connects a WiFi adapter. Set by the app.</summary>
    public Action? ConnectWiFi { get; init; }

    /// <summary>Adds a message when a newer version is out. Set by the app.</summary>
    public UpdatesViewModel? Updates
    {
        get;
        init
        {
            field = value;
            value?.Changed += () => ShowMessages(_state.Notices);
        }
    }

    /// <summary>Set by the app.</summary>
    public SpeedTestViewModel? SpeedTest { get; init; }

    /// <summary>For example "v1.2.0".</summary>
    public string Version { get; } = $"v{Updater.ThisVersion}";

    [ObservableProperty] public partial string OthersHeader { get; set; } = "Other adapters";
    [ObservableProperty] public partial string TotalDown { get; set; } = "0";
    [ObservableProperty] public partial string TotalUp { get; set; } = "0";

    /// <summary>The big button. Greyed out until at least two lines are ticked.</summary>
    [ObservableProperty] public partial bool IsCombining { get; set; }
    [ObservableProperty] public partial bool CanCombine { get; set; }
    [ObservableProperty] public partial string CombineHint { get; set; } = "Tick at least two connections";

    [ObservableProperty] public partial bool IsGaming { get; set; }
    [ObservableProperty] public partial bool CanGame { get; set; }
    [ObservableProperty] public partial string GamingHint { get; set; } = "";

    [ObservableProperty] public partial MainOptionViewModel? SelectedMain { get; set; }

    /// <summary>For example "Games and calls use Ethernet now."</summary>
    [ObservableProperty] public partial string MainStatus { get; set; } = "";

    /// <summary>Shown in place of the cards. Empty while there are cards.</summary>
    [ObservableProperty] public partial string EmptyMessage { get; set; } = "Looking for your connections";

    public void Show(IReadOnlyList<Line> lines) => Show(new EngineState { Lines = lines });

    public void Show(EngineState state)
    {
        _state = state;
        _isShowing = true;
        try
        {
            Graph.Add(state.Lines);
            ShowCards([.. state.Lines.Where(l => l.IsOnline).OrderByDescending(l => l.Id == state.MainLine).ThenBy(CardOrder).ThenBy(l => l.Adapter.Index)]);
            ShowOthers([.. state.Lines.Where(l => !l.IsOnline && !IsUnplugged(l.Adapter)).OrderBy(l => l.Adapter.Kind == AdapterKind.BuiltIn).ThenBy(CardOrder).ThenBy(l => l.Adapter.Index)
                .Select(l => new OtherAdapterViewModel(l.Name, l.Adapter.Description, l.Reason))]);
            ShowTotals(state.Lines);
            ShowMainOptions(state.Lines);
            ShowMessages(state.Notices);

            IsCombining = state.IsCombining;
            CanCombine = state.CanCombine;
            CombineHint = state.CombineHint;
            IsGaming = state.IsGaming;
            CanGame = state.CanGame;
            GamingHint = state.GamingHint;
            MainStatus = state.MainStatus;
        }
        finally
        {
            _isShowing = false;
        }
    }

    internal bool SetMerged(Line line, bool merged)
    {
        if (merged && Text.NoteBeforeMerging(line) is { } note && !confirm($"{note}\n\nMerge it anyway?")) return false;
        settings.Update(s => s with { Ticked = merged ? s.Ticked.Add(line.Id) : s.Ticked.Remove(line.Id) });
        engine?.Refresh();
        return true;
    }

    internal void SetAsMain(Line line) => SelectedMain = MainOptions.FirstOrDefault(o => o.Choice.Line == line.Id);

    internal void Rename(Line line, string name) =>
        settings.Update(s => s with { Names = name.Length == 0 || name == line.Name && !s.Names.ContainsKey(line.Id) ? s.Names.Remove(line.Id) : s.Names.SetItem(line.Id, name) });

    partial void OnIsCombiningChanged(bool value)
    {
        if (!_isShowing) _ = engine?.SetCombiningAsync(value);
    }

    partial void OnIsGamingChanged(bool value)
    {
        if (!_isShowing) _ = engine?.SetGamingAsync(value);
    }

    partial void OnSelectedMainChanged(MainOptionViewModel? oldValue, MainOptionViewModel? newValue)
    {
        if (_isShowing || newValue is null || newValue.Choice == settings.Current.Main) return;
        var staysTheSame = newValue.Choice.Line is { } line && line == _state.MainLine;
        if (staysTheSame || confirm("Changing the main connection can disconnect a running game or call.\n\nChange it now?"))
        {
            _ = engine?.ChooseMainAsync(newValue.Choice);
            return;
        }

        _isShowing = true;
        SelectedMain = oldValue;
        _isShowing = false;
    }

    /// <summary>Windows remembers phones and USB adapters that are not there any more. They come back by themselves when plugged in.</summary>
    private static bool IsUnplugged(Adapter adapter) => adapter switch
    {
        { Kind: AdapterKind.Phone } => adapter.State != AdapterState.Connected,
        { IsUsb: true } => adapter.State == AdapterState.NotPresent,
        _ => false,
    };

    private static int CardOrder(Line line) => (int)line.Adapter.Kind;

    private void ShowCards(List<Line> online)
    {
        for (var i = Cards.Count - 1; i >= 0; i--)
        {
            if (online.All(l => l.Id != Cards[i].Id)) Cards.RemoveAt(i);
        }

        for (var i = 0; i < online.Count; i++)
        {
            var line = online[i];
            var at = Cards.ToList().FindIndex(c => c.Id == line.Id);
            if (at < 0) Cards.Insert(i, new LineCardViewModel(line, this));
            else if (at != i) Cards.Move(at, i);

            var card = Cards[i];
            card.Line = line;
            card.Colour = Graph.ColourOf(line.Id);
            card.IsMain = line.Id == _state.MainLine;
            card.Connections = _state.Connections.TryGetValue(line.Id, out var count) ? $"{count} {(count == 1 ? "connection" : "connections")}" : "";
        }
    }

    private void ShowOthers(List<OtherAdapterViewModel> others)
    {
        if (Others.SequenceEqual(others)) return;
        Others.Clear();
        foreach (var other in others) Others.Add(other);
        OthersHeader = others.Count == 0 ? "Other adapters (0)" : $"Other adapters ({others.Count}): {string.Join(", ", others.Select(o => o.Name))}";
    }

    private void ShowTotals(IReadOnlyList<Line> lines)
    {
        // A VPN's traffic also passes through the line it runs over, so counting both would double it.
        var real = lines.Where(l => !l.Adapter.RunsOverAnotherLine).ToList();
        TotalDown = Text.Mbps(real.Sum(l => l.DownBps));
        TotalUp = Text.Mbps(real.Sum(l => l.UpBps));
        EmptyMessage = Cards.Count > 0 ? ""
            : lines.Any(l => l.State == LineState.Checking) ? "Checking your connections"
            : "No working internet connection. Plug in a cable, connect to WiFi, or plug in a phone.";
    }

    private void ShowMainOptions(IReadOnlyList<Line> lines)
    {
        var choice = settings.Current.Main;
        var options = AutoOptions.Concat(lines.Where(l => l.IsOnline).OrderBy(CardOrder).ThenBy(l => l.Adapter.Index)
            .Select(l => new MainOptionViewModel(MainChoice.Always(l.Id), l.Name))).ToList();
        if (options.All(o => o.Choice != choice))
        {
            var name = lines.FirstOrDefault(l => l.Id == choice.Line)?.Name
                ?? MainOptions.FirstOrDefault(o => o.Choice == choice)?.Name.Replace(NotConnected, "")
                ?? settings.Current.Names.GetValueOrDefault(choice.Line ?? default)
                ?? "Your chosen connection";
            options.Add(new(choice, name + NotConnected));
        }

        if (!MainOptions.SequenceEqual(options))
        {
            MainOptions.Clear();
            foreach (var option in options) MainOptions.Add(option);
        }

        SelectedMain = MainOptions.First(o => o.Choice == choice);
    }

    private const string NotConnected = " (not connected)";

    private void ShowMessages(IReadOnlyList<Notice> current)
    {
        List<Notice> notices = Updates?.Notice is { } update ? [.. current, update] : [.. current];
        _dismissed.IntersectWith(notices.Select(n => n.Key));
        var wanted = notices.Where(n => !_dismissed.Contains(n.Key)).ToList();
        foreach (var old in Messages.Where(m => !wanted.Any(n => n.Key == m.Key && n.Text == m.Text)).ToList()) Messages.Remove(old);
        for (var i = 0; i < wanted.Count; i++)
        {
            var at = Messages.ToList().FindIndex(m => m.Key == wanted[i].Key);
            if (at < 0) Messages.Insert(i, Message(wanted[i]));
            else if (at != i) Messages.Move(at, i);
        }
    }

    private MessageViewModel Message(Notice notice)
    {
        var (text, action) = notice.Action switch
        {
            NoticeAction.AllowSwitching => ("Allow", () => _ = engine?.AllowSwitchingAsync()),
            NoticeAction.SwitchBack => ("Switch back", () => engine?.SwitchBack()),
            NoticeAction.ConnectWiFi => ("Connect WiFi", ConnectWiFi),
            NoticeAction.Update => (Updates!.ActionText, () => Updates.ActCommand.Execute(null)),
            _ => ((string?)null, (Action?)null),
        };
        return new MessageViewModel(
            notice.Key,
            notice.Kind == NoticeKind.Warning ? MessageKind.Warning : MessageKind.Info,
            notice.Text,
            text,
            action is null ? null : new RelayCommand(action),
            new RelayCommand(() =>
            {
                _dismissed.Add(notice.Key);
                Messages.Remove(Messages.First(m => m.Key == notice.Key));
            }));
    }
}
