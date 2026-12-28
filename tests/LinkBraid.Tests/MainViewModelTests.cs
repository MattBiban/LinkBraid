using LinkBraid.App;
using LinkBraid.Core;
using LinkBraid.Core.Adapters;
using LinkBraid.Core.Health;

namespace LinkBraid.Tests;

public sealed class MainViewModelTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("LinkBraid ").FullName;
    private readonly SettingsStore _settings;
    private readonly List<string> _questions = [];
    private bool _answer = true;
    private readonly MainViewModel _window;

    public MainViewModelTests()
    {
        _settings = new SettingsStore(Path.Combine(_folder, "settings.json"));
        _window = new MainViewModel(_settings, question =>
        {
            _questions.Add(question);
            return _answer;
        });
    }

    public void Dispose() => Directory.Delete(_folder, true);

    private static Line Online(int number, AdapterKind kind = AdapterKind.Ethernet) => new()
    {
        Adapter = Sample.Adapter(number, kind), Name = $"Line {number}", State = LineState.Online, IsUsable = true, PingMs = 4, LossPercent = 0,
    };

    private static Line Offline(int number) => new()
    {
        Adapter = Sample.Adapter(number) with { State = AdapterState.Disconnected }, Name = $"Line {number}",
    };

    [Fact]
    public void Lines_with_internet_get_a_card_and_the_rest_are_listed_with_a_reason()
    {
        _window.Show([Online(1), Offline(2)]);
        Assert.Equal(["Line 1"], _window.Cards.Select(c => c.Name));
        Assert.Equal([("Line 2", "Disconnected")], _window.Others.Select(o => (o.Name, o.Reason)));
        Assert.Equal("Other adapters (1): Line 2", _window.OthersHeader);
    }

    [Fact]
    public void A_card_stays_the_same_object_while_its_numbers_change_so_keyboard_focus_is_kept()
    {
        _window.Show([Online(1), Online(2)]);
        var card = _window.Cards[1];
        _window.Show([Online(1), Online(2) with { PingMs = 9.4, LossPercent = 1.6, DownBps = 24_300_000, UpBps = 3_140_000 }]);
        Assert.Same(card, _window.Cards[1]);
        Assert.Equal(("9 ms", "2%", "24", "3.1"), (card.Ping, card.Loss, card.Down, card.Up));
    }

    [Fact]
    public void A_line_that_drops_leaves_its_card_and_comes_back_in_the_same_place()
    {
        _window.Show([Online(1), Online(2), Online(3)]);
        _window.Show([Online(1), Offline(2), Online(3)]);
        Assert.Equal(["Line 1", "Line 3"], _window.Cards.Select(c => c.Name));
        _window.Show([Online(1), Online(2), Online(3)]);
        Assert.Equal(["Line 1", "Line 2", "Line 3"], _window.Cards.Select(c => c.Name));
        Assert.Empty(_window.Others);
    }

    [Fact]
    public void Ticking_merge_is_remembered()
    {
        _window.Show([Online(1)]);
        Assert.False(_window.Cards[0].IsMerged);
        _window.Cards[0].IsMerged = true;
        Assert.Contains(Sample.Id(1), _settings.Current.Ticked);
        Assert.Empty(_questions);
        _window.Cards[0].IsMerged = false;
        Assert.Empty(_settings.Current.Ticked);
    }

    [Theory]
    [InlineData(AdapterKind.Vpn)]
    [InlineData(AdapterKind.Virtual)]
    [InlineData(AdapterKind.Bluetooth)]
    public void Ticking_an_unusual_adapter_shows_a_note_first(AdapterKind kind)
    {
        _answer = false;
        _window.Show([Online(1, kind)]);
        _window.Cards[0].IsMerged = true;
        Assert.Single(_questions);
        Assert.False(_window.Cards[0].IsMerged);
        Assert.Empty(_settings.Current.Ticked);

        _answer = true;
        _window.Cards[0].IsMerged = true;
        Assert.True(_window.Cards[0].IsMerged);
    }

    [Fact]
    public void Renaming_is_remembered_and_an_empty_name_goes_back_to_the_automatic_one()
    {
        _window.Show([Online(1)]);
        var card = _window.Cards[0];
        card.StartRenameCommand.Execute(null);
        card.NewName = "  Home cable ";
        card.SaveNameCommand.Execute(null);
        Assert.Equal("Home cable", _settings.Current.Names[Sample.Id(1)]);
        Assert.False(card.IsRenaming);

        card.StartRenameCommand.Execute(null);
        card.NewName = " ";
        card.SaveNameCommand.Execute(null);
        Assert.Empty(_settings.Current.Names);
    }

    [Fact]
    public void The_total_does_not_count_a_vpn_twice()
    {
        _window.Show([Online(1) with { DownBps = 20_000_000 }, Online(2, AdapterKind.Vpn) with { DownBps = 20_000_000 }]);
        Assert.Equal("20", _window.TotalDown);
    }

    [Fact]
    public void Phones_and_metered_lines_carry_a_mobile_data_note()
    {
        _window.Show([Online(1), Online(2, AdapterKind.Phone)]);
        Assert.Equal([false, true], _window.Cards.Select(c => c.MayUseMobileData));
    }
}

public sealed class GraphChoiceTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("LinkBraid ").FullName;

    public void Dispose() => Directory.Delete(_folder, true);

    [Fact]
    public void What_the_graph_shows_is_remembered()
    {
        var path = Path.Combine(_folder, "settings.json");
        var line = new Line { Adapter = Sample.Adapter(1), Name = "Line 1", State = LineState.Online };
        var window = new MainViewModel(new SettingsStore(path), _ => true);
        window.Show([line]);
        window.Graph.Metric = GraphMetric.Upload;
        window.Graph.Minutes = 5;
        window.Graph.ShowTotal = false;
        window.Graph.Lines[0].IsShown = false;

        var again = new SettingsStore(path).Current.Graph;
        Assert.Equal((GraphMetric.Upload, 5, false), (again.Metric, again.Minutes, again.ShowTotal));
        Assert.Equal([Sample.Id(1)], again.Hidden);
    }
}

public sealed class UnpluggedTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("LinkBraid ").FullName;

    public void Dispose() => Directory.Delete(_folder, true);

    [Theory]
    [InlineData(AdapterKind.Phone, AdapterState.Disconnected)]
    [InlineData(AdapterKind.Phone, AdapterState.NotPresent)]
    [InlineData(AdapterKind.UsbEthernet, AdapterState.NotPresent)]
    public void A_phone_or_usb_adapter_that_is_not_plugged_in_is_not_shown_anywhere(AdapterKind kind, AdapterState state)
    {
        var window = new MainViewModel(new SettingsStore(Path.Combine(_folder, "settings.json")), _ => true);
        window.Show([new Line { Adapter = Sample.Adapter(1, kind) with { IsUsb = true, State = state }, Name = "Phone (USB)" }]);
        Assert.Empty(window.Cards);
        Assert.Empty(window.Others);
        Assert.DoesNotContain(window.MainOptions, o => o.Name.Contains("Phone"));
    }
}
