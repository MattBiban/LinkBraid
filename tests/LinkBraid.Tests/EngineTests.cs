using System.Net;
using System.Net.Sockets;
using LinkBraid.Core;
using LinkBraid.Core.Adapters;
using LinkBraid.Core.Health;
using LinkBraid.Core.MainConnection;
using LinkBraid.Core.Restoring;

namespace LinkBraid.Tests;

public sealed class EngineTests : IAsyncLifetime
{
    private readonly string _folder = Directory.CreateTempSubdirectory("LinkBraid ").FullName;
    private readonly FakeSystemProxy _windows = new();
    private readonly FakeMainSwitch _switch = new();
    private readonly FakePrograms _programs = new();
    private readonly Dictionary<int, Line> _lines = [];
    private readonly SettingsStore _settings;
    private readonly Engine _engine;
    private int _second;

    public EngineTests()
    {
        _settings = new SettingsStore(Path.Combine(_folder, "settings.json"));
        _engine = new Engine(_settings, new SystemProxySwitch(_windows, new RestoreFile(Path.Combine(_folder, "restore.json"))), _switch)
        {
            Programs = _programs,
            FindSteadiest = (lines, _) => Task.FromResult<(Guid?, double)>((lines[^1].Id, lines[^1].PingMs ?? 0)),
        };
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        await _engine.StopAsync();
        Directory.Delete(_folder, true);
    }

    private void Set(int number, double ping = 5, bool usable = true, AdapterKind kind = AdapterKind.Ethernet, uint cost = 0) => _lines[number] = new Line
    {
        Adapter = Sample.Adapter(number, kind) with { InterfaceMetric = cost == 0 ? (uint)number * 10 + 15 : cost },
        Name = $"Line {number}", State = usable ? LineState.Online : LineState.NoInternet, IsUsable = usable, PingMs = ping,
    };

    private void Tick(params int[] numbers) => _settings.Update(s => s with { Ticked = [.. numbers.Select(Sample.Id)] });

    private EngineState Run(int seconds = 1)
    {
        for (var i = 0; i < seconds; i++)
            _engine.Update(TimeSpan.FromSeconds(_second++), [.. _lines.Values.Select(l => l with { IsTicked = _settings.Current.Ticked.Contains(l.Id) })]);
        return _engine.State;
    }

    private string Notices() => string.Join('\n', _engine.State.Notices.Select(n => n.Text));

    [Fact]
    public void Until_something_is_ticked_it_only_watches()
    {
        Set(1);
        Set(2, 1);
        Run(60);
        Assert.Equal((0, 0), (_switch.Questions, _switch.Calls.Count));
        Assert.Null(_windows.State.Server);
        Assert.False(_engine.State.CanCombine);
        Assert.Equal("Tick at least two connections", _engine.State.CombineHint);
    }

    [Fact]
    public async Task Combine_sets_the_Windows_proxy_and_turning_it_off_puts_it_back()
    {
        Set(1);
        Set(2);
        Tick(1, 2);
        Assert.True(Run().CanCombine);
        await _engine.SetCombiningAsync(true);
        Assert.StartsWith("127.0.0.1:", _windows.State.Server);
        Assert.True(_engine.State.IsCombining);
        await _engine.SetCombiningAsync(false);
        Assert.Equal(new ProxyState(1, null, null, null), _windows.State);
    }

    [Fact]
    public async Task Combine_stays_on_when_a_line_drops_and_quitting_restores()
    {
        Set(1);
        Set(2);
        Tick(1, 2);
        Run();
        await _engine.SetCombiningAsync(true);
        Set(2, usable: false);
        Assert.True(Run().IsCombining);
        Assert.Contains("Line 2 dropped. Line 1 is still your main connection.", Notices());
        Set(2);
        Run();
        Assert.DoesNotContain("dropped", Notices());
        await _engine.StopAsync();
        Assert.Null(_windows.State.Server);
    }

    [Fact]
    public async Task Unticking_down_to_one_line_turns_Combine_off()
    {
        Set(1);
        Set(2);
        Tick(1, 2);
        Run();
        await _engine.SetCombiningAsync(true);
        Tick(1);
        Run();
        Assert.False(_engine.State.IsCombining);
        Assert.Null(_windows.State.Server);
    }

    [Fact]
    public async Task If_another_program_takes_over_the_proxy_Combine_shows_off_and_says_why()
    {
        Set(1);
        Set(2);
        Tick(1, 2);
        Run();
        await _engine.SetCombiningAsync(true);
        _windows.State = new ProxyState(3, "other:1", null, null);
        Run(10);
        Assert.False(_engine.State.IsCombining);
        Assert.Equal("other:1", _windows.State.Server);
        Assert.Contains("Another program", Notices());
    }

    [Fact]
    public async Task Choosing_a_main_line_asks_for_permission_once_and_switches()
    {
        Set(1);
        Set(2);
        Tick(1, 2);
        Run();
        await _engine.ChooseMainAsync(MainChoice.Always(Sample.Id(2)));
        Run();
        Assert.Equal(1, _switch.Questions);
        Assert.Equal([Sample.Id(2)], _switch.Calls);
        Assert.Equal(MainChoice.Always(Sample.Id(2)), _settings.Current.Main);
    }

    [Fact]
    public async Task Set_as_main_also_ticks_the_line()
    {
        Set(1);
        Set(2);
        Tick(1);
        Run();
        await _engine.ChooseMainAsync(MainChoice.Always(Sample.Id(2)));
        Assert.Contains(Sample.Id(2), _settings.Current.Ticked);
    }

    [Fact]
    public async Task An_automatic_switch_offers_a_button_instead_of_a_surprise_administrator_question()
    {
        Set(1, 60);
        Set(2, 5);
        Tick(1, 2);
        Run(15);
        Assert.Equal(0, _switch.Questions);
        var notice = Assert.Single(_engine.State.Notices, n => n.Action == NoticeAction.AllowSwitching);
        Assert.Contains("Line 2", notice.Text);
        await _engine.AllowSwitchingAsync();
        Run();
        Assert.Equal([Sample.Id(2)], _switch.Calls);
        Assert.DoesNotContain(_engine.State.Notices, n => n.Action == NoticeAction.AllowSwitching);
    }

    [Fact]
    public void The_main_line_shown_is_the_one_Windows_really_uses()
    {
        Set(1, cost: 50);
        Set(2, cost: 20);
        Assert.Equal(Sample.Id(2), Run().MainLine);
        Assert.Equal("Games and calls use Line 2 now.", _engine.State.MainStatus);
    }

    [Fact]
    public async Task When_the_main_line_drops_the_message_says_what_is_used_now()
    {
        _switch.IsRunning = true;
        Set(1);
        Set(2);
        Tick(1, 2);
        Run(3);
        Set(1, usable: false);
        Run();
        await Task.Yield();
        Assert.Equal([Sample.Id(2)], _switch.Calls);
        Assert.Contains("Line 1 dropped. Games and calls move to Line 2. A running game may need to reconnect.", Notices());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task When_another_line_drops_no_metric_is_touched(bool gaming)
    {
        _switch.IsRunning = true;
        Set(1);
        Set(2);
        Set(3);
        Tick(1, 2, 3);
        _settings.Update(s => s with { Main = MainChoice.Always(Sample.Id(1)) });
        Run(3);
        if (gaming) await _engine.SetGamingAsync(true);
        Set(2, usable: false);
        Run(30);
        _lines.Remove(3);
        Run(30);
        Assert.Empty(_switch.Calls);
    }

    [Fact]
    public async Task Gaming_mode_locks_the_steadiest_line_and_keeps_it_clear()
    {
        _switch.IsRunning = true;
        Set(1, 5);
        Set(2, 7);
        Tick(1, 2);
        Run();
        await _engine.SetGamingAsync(true);
        Run();
        Assert.Equal([Sample.Id(2)], _switch.Calls);
        Set(1, cost: 90); // Windows has followed
        Run();
        Assert.Equal(Sample.Id(2), _engine.KeptClear);
        Assert.Contains("Line 2", _engine.State.GamingHint);
        await _engine.SetGamingAsync(false);
        Run();
        Assert.Null(_engine.KeptClear);
    }

    [Fact]
    public async Task Gaming_mode_with_my_own_choice_does_not_test_other_lines()
    {
        Set(1);
        Set(2);
        Tick(1, 2);
        _settings.Update(s => s with { Main = MainChoice.Always(Sample.Id(1)) });
        Run();
        await _engine.SetGamingAsync(true);
        Run(60);
        Assert.Equal(Sample.Id(1), _engine.State.MainLine);
        Assert.Empty(_switch.Calls);
    }

    [Fact]
    public async Task Combine_asks_whether_a_program_is_a_game()
    {
        Set(1);
        Set(2);
        Tick(1, 2);
        Run();
        await _engine.SetCombiningAsync(true);
        using var client = new TcpClient(AddressFamily.InterNetwork);
        await client.ConnectAsync(IPEndPoint.Parse(_windows.State.Server!));
        _programs.Open = [new(7, (IPEndPoint)client.Client.LocalEndPoint!, IPEndPoint.Parse(_windows.State.Server!))];
        await client.GetStream().WriteAsync("CONNECT 192.0.2.1:443 HTTP/1.1\r\n\r\n"u8.ToArray()); // an address that belongs to nobody
        await client.GetStream().ReadAsync(new byte[100]).AsTask().WaitAsync(TimeSpan.FromSeconds(15));
        Assert.Equal(1, _programs.Asked);
    }

    [Fact]
    public async Task Gaming_mode_says_when_a_running_game_is_still_on_another_line()
    {
        Set(1);
        Set(2);
        Tick(1, 2);
        _settings.Update(s => s with { Main = MainChoice.Always(Sample.Id(1)) });
        _programs.Open = [new(7, IPEndPoint.Parse("10.0.0.2:50000"), IPEndPoint.Parse("37.244.0.1:3724"))];
        Run(10);
        Assert.DoesNotContain("Game", Notices());
        await _engine.SetGamingAsync(true);
        Run(10);
        Assert.Contains("Game is still on Line 2. Restart it, or log out and in, to move it to Line 1.", Notices());
        _programs.Open = [new(7, IPEndPoint.Parse("10.0.0.1:50000"), IPEndPoint.Parse("37.244.0.1:3724"))];
        Run(10);
        Assert.DoesNotContain("Game", Notices());
        Assert.Empty(_switch.Calls);
    }

    [Fact]
    public async Task After_a_drop_in_Gaming_mode_switching_back_is_a_button()
    {
        _switch.IsRunning = true;
        Set(1);
        Set(2);
        Tick(1, 2);
        _settings.Update(s => s with { Main = MainChoice.Always(Sample.Id(1)) });
        Run();
        await _engine.SetGamingAsync(true);
        Set(1, usable: false);
        Run(3);
        Set(1);
        Run(40);
        Assert.Contains(_engine.State.Notices, n => n.Action == NoticeAction.SwitchBack);
        _engine.SwitchBack();
        Run(2);
        Assert.DoesNotContain(_engine.State.Notices, n => n.Action == NoticeAction.SwitchBack);
    }

    [Fact]
    public async Task Unticking_everything_puts_the_old_order_back()
    {
        Set(1);
        Set(2);
        Tick(1, 2);
        Run();
        await _engine.ChooseMainAsync(MainChoice.Always(Sample.Id(2)));
        Run();
        Tick();
        Run(3);
        Assert.Equal([Sample.Id(2), null], _switch.Calls);
    }

    [Fact]
    public void One_line_online_explains_that_two_are_needed()
    {
        Set(1);
        Run();
        Assert.Contains("Only Line 1 is online. Combining needs at least two connections.", Notices());
    }

    [Fact]
    public void WiFi_that_is_off_while_the_cable_is_in_can_be_connected()
    {
        Set(1);
        _lines[2] = new Line { Adapter = Sample.Adapter(2, AdapterKind.WiFi) with { State = AdapterState.Disconnected }, Name = "Wi-Fi" };
        Run();
        var notice = Assert.Single(_engine.State.Notices);
        Assert.Equal((NoticeAction.ConnectWiFi, "Wi-Fi is not connected. Connect it to combine it with Line 1."), (notice.Action, notice.Text));
    }

    [Fact]
    public void Two_connections_on_the_same_internet_line_are_named()
    {
        Set(1);
        Set(2, kind: AdapterKind.Phone);
        _engine.SharedLines = [(Sample.Id(1), Sample.Id(2))];
        Run();
        Assert.Contains("Line 1 and Line 2 seem to share one internet line, so combining them adds no speed.", Notices());
    }

    [Fact]
    public async Task Connections_are_counted_per_line_while_combining()
    {
        Set(1);
        Set(2);
        Tick(1, 2);
        Run();
        Assert.Empty(_engine.State.Connections);
        await _engine.SetCombiningAsync(true);
        Run();
        Assert.Equal([0, 0], _engine.State.Connections.Values);
    }
}
