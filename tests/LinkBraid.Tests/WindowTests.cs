using LinkBraid.App;
using LinkBraid.Core;
using LinkBraid.Core.Adapters;
using LinkBraid.Core.Health;
using LinkBraid.Core.Restoring;

namespace LinkBraid.Tests;

/// <summary>The window's logic on top of the real engine, with pretend Windows settings.</summary>
public sealed class WindowTests : IAsyncLifetime
{
    private readonly string _folder = Directory.CreateTempSubdirectory("LinkBraid ").FullName;
    private readonly FakeSystemProxy _windows = new();
    private readonly FakeMainSwitch _switch = new();
    private readonly SettingsStore _settings;
    private readonly Engine _engine;
    private readonly MainViewModel _window;
    private readonly List<string> _questions = [];
    private bool _answer = true;
    private int _second;
    private Line[] _lines = [Line(1), Line(2)];

    public WindowTests()
    {
        _settings = new SettingsStore(Path.Combine(_folder, "settings.json"));
        _engine = new Engine(_settings, new SystemProxySwitch(_windows, new RestoreFile(Path.Combine(_folder, "restore.json"))), _switch);
        _window = new MainViewModel(_settings, question =>
        {
            _questions.Add(question);
            return _answer;
        }, _engine);
        _engine.Changed += _window.Show;
        Run();
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        await _engine.StopAsync();
        Directory.Delete(_folder, true);
    }

    private static Line Line(int number, bool usable = true) => new()
    {
        Adapter = Sample.Adapter(number) with { InterfaceMetric = (uint)number * 10 }, Name = $"Line {number}",
        State = usable ? LineState.Online : LineState.NoInternet, IsUsable = usable, PingMs = 5,
    };

    private void Run() => _engine.Update(TimeSpan.FromSeconds(_second++), _lines);

    private void TickBoth()
    {
        foreach (var card in _window.Cards.ToList()) card.IsMerged = true;
    }

    [Fact]
    public void Combine_is_greyed_out_until_two_lines_are_ticked()
    {
        Assert.False(_window.CanCombine);
        _window.Cards[0].IsMerged = true;
        Assert.Equal((false, "Tick at least two connections"), (_window.CanCombine, _window.CombineHint));
        _window.Cards[1].IsMerged = true;
        Assert.True(_window.CanCombine);
    }

    [Fact]
    public void The_button_turns_Combine_on_and_off()
    {
        TickBoth();
        _window.IsCombining = true;
        Assert.StartsWith("127.0.0.1", _windows.State.Server);
        Assert.Equal("0 connections", _window.Cards[0].Connections);
        _window.IsCombining = false;
        Assert.Null(_windows.State.Server);
        Assert.Equal("", _window.Cards[0].Connections);
    }

    [Fact]
    public void The_button_jumps_back_when_combining_is_not_possible()
    {
        _window.IsCombining = true;
        Assert.False(_window.IsCombining);
        Assert.Null(_windows.State.Server);
    }

    [Fact]
    public void The_main_card_comes_first_and_carries_the_badge()
    {
        _lines = [Line(1) with { Adapter = Line(1).Adapter with { InterfaceMetric = 90 } }, Line(2)];
        Run();
        Assert.Equal(["Line 2", "Line 1"], _window.Cards.Select(c => c.Name));
        Assert.Equal([true, false], _window.Cards.Select(c => c.IsMain));
        Assert.Equal("Games and calls use Line 2 now.", _window.MainStatus);
    }

    [Fact]
    public async Task Starting_the_app_does_not_ask_to_switch_while_the_chosen_line_is_still_being_checked()
    {
        TickBoth();
        _settings.Update(s => s with { Main = MainChoice.Always(Sample.Id(1)) });
        var engine = new Engine(_settings, new SystemProxySwitch(_windows, new RestoreFile(Path.Combine(_folder, "other.json"))), new FakeMainSwitch());
        engine.Update(TimeSpan.Zero, [Line(1, usable: false) with { State = LineState.Checking }, Line(2)]);
        engine.Update(TimeSpan.FromSeconds(1), [Line(1), Line(2)]);
        Assert.DoesNotContain(engine.State.Notices, n => n.Action is NoticeAction.AllowSwitching or NoticeAction.SwitchBack);
        Assert.Equal(Sample.Id(1), engine.KeptClear ?? engine.State.MainLine);
        await engine.StopAsync();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task When_the_main_line_comes_back_and_Windows_already_uses_it_there_is_nothing_to_ask(bool byName)
    {
        TickBoth();
        _settings.Update(s => s with { Main = byName ? MainChoice.Always(Sample.Id(1)) : MainChoice.LowestPing });
        var engine = new Engine(_settings, new SystemProxySwitch(_windows, new RestoreFile(Path.Combine(_folder, "other.json"))), new FakeMainSwitch());
        var asked = new List<string>();
        engine.Changed += state => asked.AddRange(state.Notices.Where(n => n.Action is NoticeAction.AllowSwitching).Select(n => n.Text));
        var pulled = Line(1) with { State = LineState.Offline, IsUsable = false, Adapter = Line(1).Adapter with { State = AdapterState.Disconnected } };
        engine.Update(TimeSpan.Zero, [Line(1), Line(2)]);
        engine.Update(TimeSpan.FromSeconds(1), [pulled, Line(2)]);
        for (var second = 2; second < 40; second++) engine.Update(TimeSpan.FromSeconds(second), [Line(1), Line(2)]);
        Assert.Empty(asked);
        Assert.Equal(Sample.Id(1), engine.State.MainLine);
        await engine.StopAsync();
    }

    [Fact]
    public async Task A_main_line_that_comes_back_without_internet_is_worth_a_question()
    {
        TickBoth();
        _settings.Update(s => s with { Main = MainChoice.Always(Sample.Id(1)) });
        var engine = new Engine(_settings, new SystemProxySwitch(_windows, new RestoreFile(Path.Combine(_folder, "other.json"))), new FakeMainSwitch());
        engine.Update(TimeSpan.Zero, [Line(1), Line(2)]);
        engine.Update(TimeSpan.FromSeconds(1), [Line(1, usable: false), Line(2)]);
        Assert.Contains(engine.State.Notices, n => n.Action is NoticeAction.AllowSwitching);
        await engine.StopAsync();
    }

    [Fact]
    public void Set_as_main_warns_about_a_running_game_then_ticks_and_switches()
    {
        _window.Cards[1].SetAsMainCommand.Execute(null);
        Assert.Contains("game", Assert.Single(_questions));
        Assert.Equal([Sample.Id(2)], _switch.Calls);
        Assert.True(_window.Cards.Single(c => c.Id == Sample.Id(2)).IsMerged);
        Assert.Equal("Line 2", _window.SelectedMain!.Name);
    }

    [Fact]
    public void Saying_no_to_the_warning_changes_nothing()
    {
        _answer = false;
        var before = _window.SelectedMain;
        _window.SelectedMain = _window.MainOptions.Single(o => o.Name == "Line 2");
        Assert.Empty(_switch.Calls);
        Assert.Equal(before, _window.SelectedMain);
        Assert.Equal(MainChoice.LowestPing, _settings.Current.Main);
    }

    [Fact]
    public void The_list_offers_both_auto_options_and_every_line_and_keeps_an_unplugged_choice()
    {
        Assert.Equal(["Auto: lowest ping", "Auto: highest ping", "Line 1", "Line 2"], _window.MainOptions.Select(o => o.Name));
        _window.Cards[1].SetAsMainCommand.Execute(null);
        _lines = [Line(1)];
        Run();
        Assert.Equal(["Auto: lowest ping", "Auto: highest ping", "Line 1", "Line 2 (not connected)"], _window.MainOptions.Select(o => o.Name));
        Assert.Equal(MainChoice.Always(Sample.Id(2)), _window.SelectedMain!.Choice);
        Assert.Equal(MainChoice.Always(Sample.Id(2)), _settings.Current.Main);
    }

    [Fact]
    public void A_dismissed_message_stays_away_until_it_happens_again()
    {
        TickBoth();
        _lines = [Line(1), Line(2, usable: false)];
        Run();
        var message = _window.Messages.Single(m => m.Text.Contains("dropped"));
        Assert.Equal(MessageKind.Warning, message.Kind);
        message.Dismiss.Execute(null);
        Run();
        Assert.DoesNotContain(_window.Messages, m => m.Text.Contains("dropped"));

        _lines = [Line(1), Line(2)];
        Run();
        _lines = [Line(1), Line(2, usable: false)];
        Run();
        Assert.Contains(_window.Messages, m => m.Text.Contains("dropped"));
    }

    [Fact]
    public void Messages_that_did_not_change_are_not_rebuilt_every_second()
    {
        TickBoth();
        _lines = [Line(1), Line(2, usable: false)];
        Run();
        var before = _window.Messages.ToList();
        Run();
        Assert.True(before.SequenceEqual(_window.Messages, ReferenceEqualityComparer.Instance));
    }

    [Fact]
    public void Gaming_mode_can_be_switched_from_the_window()
    {
        TickBoth();
        _settings.Update(s => s with { Main = MainChoice.Always(Sample.Id(1)) });
        Run();
        _window.IsGaming = true;
        Assert.True(_engine.State.IsGaming);
        Assert.Contains("Line 1 is locked", _window.GamingHint);
        _window.IsGaming = false;
        Assert.False(_engine.State.IsGaming);
    }

    [Fact]
    public async Task Settings_are_checked_and_saved()
    {
        var checks = new List<string>();
        var view = new SettingsViewModel(_settings, target =>
        {
            checks.Add(target);
            return Task.FromResult(target == "bad" ? "not found" : "");
        });
        view.PingTarget = "bad";
        await view.Checking;
        Assert.Equal(("not found", "1.1.1.1"), (view.PingTargetProblem, _settings.Current.PingTarget));
        view.PingTarget = " game.example.com ";
        await view.Checking;
        Assert.Equal(("", "game.example.com"), (view.PingTargetProblem, _settings.Current.PingTarget));

        view.KeepSitesTogether = false;
        view.KeepList = "bank.com\r\n\r\n shop.com ";
        Assert.False(_settings.Current.KeepSitesTogether);
        Assert.Equal(["bank.com", "shop.com"], _settings.Current.KeepOnOneLine);
    }
}

public class ScreenReaderTests
{
    [Fact]
    public void Items_in_lists_are_read_out_by_name_not_by_their_type()
    {
        var folder = Directory.CreateTempSubdirectory("LinkBraid ").FullName;
        try
        {
            var window = new MainViewModel(new SettingsStore(Path.Combine(folder, "settings.json")), _ => true);
            window.Show([new Line { Adapter = Sample.Adapter(1), Name = "Cable", State = LineState.Online }, new Line { Adapter = Sample.Adapter(2) with { State = AdapterState.Disconnected }, Name = "Wi-Fi" }]);
            Assert.Equal("Cable", window.Cards.Single().ToString());
            Assert.Equal("Cable", window.Graph.Lines.Single().ToString());
            Assert.Equal("Wi-Fi", window.Others.Single().ToString());
            Assert.Equal("Auto: lowest ping", window.MainOptions[0].ToString());
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }
}
