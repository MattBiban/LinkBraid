using LinkBraid.App;
using LinkBraid.Core;
using LinkBraid.Core.Adapters;
using LinkBraid.Core.Health;
using LinkBraid.Core.SpeedTesting;

namespace LinkBraid.Tests;

public sealed class SpeedTestViewTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("LinkBraid ").FullName;
    private readonly FakeSpeedProgram _ookla = new();
    private readonly SettingsStore _settings;
    private readonly List<string> _questions = [];
    private readonly List<bool> _busy = [];
    private bool _yes = true;
    private EngineState _state = new() { Lines = [Line(1), Line(2), Line(3) with { IsTicked = false }], MainLine = Sample.Id(1) };

    public SpeedTestViewTests()
    {
        _settings = new(Path.Combine(_folder, "settings.json"));
        _settings.Update(s => s with { AcceptedOoklaTerms = true });
    }

    public void Dispose() => Directory.Delete(_folder, true);

    private static Line Line(int number, AdapterKind kind = AdapterKind.Ethernet) => new()
    {
        Adapter = Sample.Adapter(number, kind), Name = $"Line {number}", State = LineState.Online, IsUsable = true, IsTicked = true,
    };

    private SpeedTestViewModel View() => new(_ookla, _settings, () => _state)
    {
        Confirm = question =>
        {
            _questions.Add(question);
            return _yes;
        },
        TellBusy = _busy.Add,
    };

    [Fact]
    public async Task Tests_every_ticked_line_at_the_same_time_and_adds_them_up()
    {
        _ookla.Hold = new();
        var view = View();
        var test = view.StartOrStopCommand.ExecuteAsync(null);
        Assert.Equal(2, _ookla.Started.Count); // both are running, neither has ended
        Assert.Contains("--ip=10.0.0.1", _ookla.Started[0]);
        Assert.Contains("--ip=10.0.0.2", _ookla.Started[1]);
        Assert.Equal((true, "Stop"), (view.IsRunning, view.ButtonText));
        _ookla.Hold.SetResult();
        await test;

        Assert.Equal((false, "Start test"), (view.IsRunning, view.ButtonText));
        Assert.Equal([("Line 1", "16", "8.0", "4 ms", "Wave, Harbour"), ("Line 2", "16", "8.0", "4 ms", "Wave, Harbour")],
            view.Rows.Select(r => (r.Name, r.Down, r.Up, r.Ping, r.Note)));
        Assert.Equal((true, "32", "16"), (view.HasTotal, view.TotalDown, view.TotalUp));
        Assert.Contains("one line", view.Status); // never promises that a single download reaches the total
        Assert.Contains("depends on the server", view.Status);
    }

    [Fact]
    public async Task Nothing_runs_before_Ooklas_terms_are_accepted()
    {
        _settings.Update(s => s with { AcceptedOoklaTerms = false });
        _ookla.IsReady = false;
        var view = View();
        Assert.Equal((true, "Accept"), (view.NeedsTerms, view.ButtonText));
        await view.FindServersCommand.ExecuteAsync(null);
        Assert.Equal((0, 0), (_ookla.Gets, _ookla.Started.Count));
    }

    [Fact]
    public async Task Accepting_gets_the_servers_and_leaves_the_start_to_the_user()
    {
        _settings.Update(s => s with { AcceptedOoklaTerms = false });
        _ookla.IsReady = false;
        _ookla.Says = Servers;
        var view = View();
        await view.StartOrStopCommand.ExecuteAsync(null);
        Assert.True(_settings.Current.AcceptedOoklaTerms);
        Assert.Equal(1, _ookla.Gets);
        Assert.Contains("--servers", _ookla.Started.Single()); // and no test
        Assert.Equal((false, true, "Start test"), (view.NeedsTerms, view.CanChooseServer, view.ButtonText));
        Assert.Equal(["Nearest server", "Alfa, Port"], view.Servers.Select(s => s.Name));
        Assert.Contains("Choose a server", view.Status);
        Assert.Empty(view.Rows);

        view.Server = view.Servers[1];
        await view.StartOrStopCommand.ExecuteAsync(null);
        Assert.Equal(3, _ookla.Started.Count);
        Assert.All(_ookla.Started.Skip(1), a => Assert.Contains("--server-id=9", a));
    }

    [Fact]
    public async Task Accepting_without_internet_says_so_and_the_list_can_be_tried_again()
    {
        _settings.Update(s => s with { AcceptedOoklaTerms = false });
        (_ookla.IsReady, _ookla.CanGet) = (false, false);
        _ookla.Says = Servers;
        var view = View();
        await view.StartOrStopCommand.ExecuteAsync(null);
        Assert.Contains("could not be downloaded", view.Status);
        _ookla.CanGet = true;
        await view.FindServersCommand.ExecuteAsync(null);
        Assert.Equal(2, view.Servers.Count);
        Assert.Contains("Choose a server", view.Status);
    }

    [Fact]
    public async Task While_the_servers_load_nothing_starts_twice()
    {
        _settings.Update(s => s with { AcceptedOoklaTerms = false });
        _ookla.Says = Servers;
        _ookla.Hold = new();
        var view = View();
        var accepting = view.StartOrStopCommand.ExecuteAsync(null);
        Assert.False(view.StartOrStopCommand.CanExecute(null));
        var opening = view.FindServersCommand.ExecuteAsync(null);
        _ookla.Hold.SetResult();
        await Task.WhenAll(accepting, opening);
        Assert.Single(_ookla.Started);
        Assert.Equal(2, view.Servers.Count);
        Assert.True(view.StartOrStopCommand.CanExecute(null));
    }

    [Fact]
    public async Task A_list_that_does_not_load_is_explained_and_can_be_tried_again()
    {
        _ookla.Says = _ => [];
        var view = View();
        await view.FindServersCommand.ExecuteAsync(null);
        Assert.Contains("did not load", view.Status);
        _ookla.Says = Servers;
        await view.FindServersCommand.ExecuteAsync(null);
        Assert.Equal(2, view.Servers.Count);
    }

    [Fact]
    public async Task Opening_the_list_after_a_test_keeps_its_result()
    {
        _ookla.Says = Servers;
        var view = View();
        await view.StartOrStopCommand.ExecuteAsync(null);
        var status = view.Status;
        await view.FindServersCommand.ExecuteAsync(null);
        Assert.Equal((2, status), (view.Rows.Count, view.Status));
    }

    private static string[] Servers(string arguments) => arguments.Contains("--servers")
        ? ["{\"type\":\"serverList\",\"servers\":[{\"id\":9,\"name\":\"Alfa\",\"location\":\"Port\"}]}"] : [FakeSpeedProgram.Result];

    [Fact]
    public async Task Says_so_when_Ooklas_program_cannot_be_downloaded()
    {
        (_ookla.IsReady, _ookla.CanGet) = (false, false);
        var view = View();
        await view.StartOrStopCommand.ExecuteAsync(null);
        Assert.Contains("could not be downloaded", view.Status);
        Assert.Empty(view.Rows);
        Assert.False(view.IsRunning);
    }

    [Fact]
    public async Task Stop_ends_the_test()
    {
        _ookla.Hold = new();
        var view = View();
        var test = view.StartOrStopCommand.ExecuteAsync(null);
        await view.StartOrStopCommand.ExecuteAsync(null);
        await test;
        Assert.Equal((false, "Test stopped."), (view.IsRunning, view.Status));
        Assert.Empty(view.Rows);
    }

    [Fact]
    public async Task A_line_without_a_result_does_not_spoil_the_others()
    {
        _ookla.Says = arguments => arguments.Contains("10.0.0.2") ? [] : [FakeSpeedProgram.Result];
        var view = View();
        await view.StartOrStopCommand.ExecuteAsync(null);
        Assert.Equal(("–", "–", "No result"), (view.Rows[1].Down, view.Rows[1].Ping, view.Rows[1].Note));
        Assert.Equal("16", view.TotalDown);
        Assert.Equal(1, view.Share);
    }

    [Fact]
    public async Task Without_ticked_lines_the_main_line_is_tested()
    {
        _state = _state with { Lines = [.. _state.Lines.Select(l => l with { IsTicked = false })], MainLine = Sample.Id(2) };
        var view = View();
        await view.StartOrStopCommand.ExecuteAsync(null);
        Assert.Equal("Line 2", view.Rows.Single().Name);
        Assert.False(view.HasTotal);
        Assert.Contains("Tick", view.Status);
    }

    [Fact]
    public async Task A_VPN_is_left_out_because_it_runs_over_another_line()
    {
        _state = _state with { Lines = [Line(1), Line(2, AdapterKind.Vpn)] };
        var view = View();
        await view.StartOrStopCommand.ExecuteAsync(null);
        Assert.Equal("Line 1", view.Rows.Single().Name);
    }

    [Fact]
    public async Task Without_any_internet_nothing_starts()
    {
        _state = new();
        var view = View();
        await view.StartOrStopCommand.ExecuteAsync(null);
        Assert.Empty(_ookla.Started);
        Assert.Contains("No line", view.Status);
    }

    [Fact]
    public async Task Asks_first_in_Gaming_mode_and_before_using_mobile_data()
    {
        _yes = false;
        _state = _state with { IsGaming = true };
        await View().StartOrStopCommand.ExecuteAsync(null);
        Assert.Contains("ping", _questions.Single());
        _state = _state with { IsGaming = false, Lines = [Line(1), Line(2, AdapterKind.Phone)] };
        await View().StartOrStopCommand.ExecuteAsync(null);
        Assert.Contains("Line 2 may use mobile data", _questions[1]);
        Assert.Empty(_ookla.Started);
    }

    [Fact]
    public async Task Servers_are_only_asked_for_once_and_the_chosen_one_is_used()
    {
        _ookla.Says = Servers;
        var view = View();
        await view.FindServersCommand.ExecuteAsync(null);
        await view.FindServersCommand.ExecuteAsync(null);
        Assert.Single(_ookla.Started);
        Assert.Equal(["Nearest server", "Alfa, Port"], view.Servers.Select(s => s.Name));
        Assert.Equal("Alfa, Port", view.Servers[1].ToString()); // what a screen reader says
        view.Server = view.Servers[1];
        await view.StartOrStopCommand.ExecuteAsync(null);
        Assert.All(_ookla.Started.Skip(1), a => Assert.Contains("--server-id=9", a));
    }

    [Fact]
    public async Task The_engine_knows_when_a_test_fills_the_lines()
    {
        await View().StartOrStopCommand.ExecuteAsync(null);
        Assert.Equal([true, false], _busy);
    }
}
