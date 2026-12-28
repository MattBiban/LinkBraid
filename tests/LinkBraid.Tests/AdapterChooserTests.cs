using System.Net;
using LinkBraid.Core.Combining;

namespace LinkBraid.Tests;

public class AdapterChooserTests
{
    private readonly AdapterChooser _chooser = new();
    private TimeSpan _now = TimeSpan.FromHours(1);

    private static MergeLine Line(int number, bool healthy = true, double use = 0, double capacity = 0) =>
        new(Sample.Id(number), IPAddress.Parse($"10.0.0.{number}"), (uint)number, healthy, use, capacity);

    private void Lines(params MergeLine[] lines) => _chooser.Lines = lines;

    private int Choose(string host, int? failed = null) => Number(_chooser.Choose(host, _now, failed is { } f ? Sample.Id(f) : null));

    private int Game(string host, int? failed = null) => Number(_chooser.Choose(host, _now, failed is { } f ? Sample.Id(f) : null, onMain: true));

    private static int Number(Assignment? assignment) => assignment is null ? 0 : assignment.Line.Id.ToByteArray()[0];

    /// <summary>Opens one connection to each of many different sites and counts how many each line got.</summary>
    private Dictionary<int, int> Spread(int count) =>
        Enumerable.Range(0, count).Select(i => Choose($"site{i}.com")).CountBy(n => n).ToDictionary();

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void A_burst_is_shared_equally_until_there_is_speed_data(int count)
    {
        Lines([.. Enumerable.Range(1, count).Select(n => Line(n))]);
        var spread = Spread(count * 4);
        Assert.Equal(Enumerable.Repeat(4, count), spread.Values);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void A_line_that_is_down_gets_nothing(int count)
    {
        Lines([Line(1, healthy: false), .. Enumerable.Range(2, count - 1).Select(n => Line(n))]);
        Assert.DoesNotContain(1, Spread(20).Keys);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void A_game_stays_on_the_main_line_in_Gaming_mode_while_websites_use_the_others(int count)
    {
        Lines([.. Enumerable.Range(1, count).Select(n => Line(n))]);
        _chooser.Main = _chooser.KeepClear = Sample.Id(count);
        Assert.All(Enumerable.Range(0, 12), _ => Assert.Equal(count, Game("37.244.0.1")));
        Assert.DoesNotContain(count, Spread(20).Keys);
    }

    [Fact]
    public void A_game_stays_on_the_main_line_without_Gaming_mode_too_even_when_it_is_the_slow_one()
    {
        Lines(Line(1, use: 9e6, capacity: 10e6), Line(2, capacity: 90e6));
        _chooser.Main = Sample.Id(1);
        Assert.All(Enumerable.Range(0, 12), _ => Assert.Equal(1, Game("37.244.0.1")));
    }

    [Fact]
    public void A_game_moves_only_when_the_main_line_is_down_or_did_not_answer()
    {
        _chooser.Main = Sample.Id(1);
        Lines(Line(1), Line(2));
        Assert.Equal(2, Game("37.244.0.1", failed: 1));
        Lines(Line(1, healthy: false), Line(2));
        Assert.Equal(2, Game("37.244.0.1"));
        Lines(Line(1), Line(2));
        Assert.Equal(1, Game("37.244.0.1"));
    }

    [Fact]
    public void A_game_does_not_pull_the_website_of_its_maker_to_the_main_line()
    {
        Lines(Line(1, use: 9e6, capacity: 10e6), Line(2, capacity: 90e6));
        _chooser.Main = Sample.Id(1);
        Assert.Equal(1, Game("eu.game.com"));
        Assert.Equal(2, Choose("www.game.com"));
        Assert.Equal(1, Game("eu.game.com"));
    }

    [Fact]
    public void Without_a_healthy_line_there_is_no_choice()
    {
        Lines(Line(1, healthy: false), Line(2, healthy: false));
        Assert.Null(_chooser.Choose("a.com", _now));
        Lines();
        Assert.Null(_chooser.Choose("a.com", _now));
    }

    [Fact]
    public void Faster_lines_get_more_connections()
    {
        Lines(Line(1, capacity: 20e6), Line(2, capacity: 40e6), Line(3, capacity: 20e6));
        Assert.Equal((10, 20, 10), (Spread(40) is var s ? (s[1], s[2], s[3]) : default));
    }

    [Fact]
    public void A_busy_line_is_avoided()
    {
        Lines(Line(1, use: 38e6, capacity: 40e6), Line(2, use: 0, capacity: 24e6));
        Assert.Equal(2, Choose("a.com"));
    }

    [Fact]
    public void A_line_without_data_counts_as_good_as_the_best_so_it_gets_tried()
    {
        Lines(Line(1, capacity: 40e6), Line(2));
        Assert.Equal([5, 5], Spread(10).Values);
    }

    [Fact]
    public void A_line_that_only_carried_light_traffic_is_not_starved()
    {
        Lines(Line(1, capacity: 40e6), Line(2, capacity: 1e6));
        Assert.True(Spread(20)[2] >= 3);
    }

    [Fact]
    public void Connections_to_one_site_stay_on_one_line()
    {
        Lines(Line(1), Line(2), Line(3));
        var first = Choose("www.bank.com");
        Assert.Equal([first, first, first], new[] { Choose("login.bank.com"), Choose("cdn.bank.com"), Choose("www.bank.com") });
    }

    [Fact]
    public void A_site_is_remembered_for_ten_minutes_after_its_last_connection()
    {
        Lines(Line(1), Line(2));
        var bank = _chooser.Choose("bank.com", _now)!;
        _now += TimeSpan.FromMinutes(30); // still open
        Assert.Equal(Number(bank), Choose("bank.com"));
        _chooser.Closed(bank, _now);

        Lines(Line(1, use: 9e6, capacity: 10e6), Line(2, use: 9e6, capacity: 10e6));
        _now += TimeSpan.FromMinutes(9);
        Assert.Equal(Number(bank), Choose("bank.com"));
    }

    [Fact]
    public void After_ten_quiet_minutes_a_site_is_free_to_move()
    {
        Lines(Line(1), Line(2));
        var bank = _chooser.Choose("bank.com", _now)!;
        _chooser.Closed(bank, _now);
        _now += TimeSpan.FromMinutes(11);
        Lines(bank.Line with { UseBps = 9e6, CapacityBps = 10e6 }, Line(3 - Number(bank), capacity: 10e6));
        Assert.Equal(3 - Number(bank), Choose("bank.com"));
    }

    [Fact]
    public void The_fifth_connection_to_one_host_starts_spreading_so_big_downloads_use_every_line()
    {
        Lines(Line(1), Line(2), Line(3));
        var chosen = Enumerable.Range(0, 12).Select(_ => Choose("download.example.com")).ToList();
        Assert.Single(chosen.Take(4).Distinct());
        Assert.Equal(3, chosen.Distinct().Count());
        Assert.Equal(chosen[0], Choose("www.example.com")); // the site itself has not moved
    }

    [Fact]
    public void Sites_on_the_keep_list_are_never_spread()
    {
        _chooser.KeepOnOneLine = ["example.com"];
        Lines(Line(1), Line(2));
        Assert.Single(Enumerable.Range(0, 12).Select(_ => Choose("download.example.com")).Distinct());
    }

    [Fact]
    public void Keeping_sites_together_can_be_turned_off_except_for_the_list()
    {
        _chooser.KeepSitesTogether = false;
        _chooser.KeepOnOneLine = ["https://www.bank.com/login"];
        Lines(Line(1), Line(2));
        Assert.Equal(2, Enumerable.Range(0, 4).Select(_ => Choose("news.com")).Distinct().Count());
        Assert.Single(Enumerable.Range(0, 12).Select(_ => Choose("bank.com")).Distinct());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void When_a_line_drops_its_sites_move_and_stay_moved(int count)
    {
        var lines = Enumerable.Range(1, count).Select(n => Line(n)).ToArray();
        Lines(lines);
        var before = Choose("bank.com");
        Lines([.. lines.Select(l => l.Id == Sample.Id(before) ? l with { IsHealthy = false } : l)]);
        var after = Choose("bank.com");
        Assert.NotEqual(before, after);
        Lines(lines);
        Assert.Equal(after, Choose("bank.com"));
    }

    [Fact]
    public void A_retry_uses_another_line_and_the_site_follows()
    {
        Lines(Line(1), Line(2));
        var first = Choose("bank.com");
        Assert.Equal(3 - first, Choose("bank.com", failed: first));
        Assert.Equal(3 - first, Choose("bank.com"));
    }

    [Fact]
    public void A_retry_with_no_other_line_has_no_choice()
    {
        Lines(Line(1), Line(2, healthy: false));
        Assert.Null(_chooser.Choose("bank.com", _now, Sample.Id(1)));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Gaming_mode_keeps_the_main_line_clear(int count)
    {
        Lines([.. Enumerable.Range(1, count).Select(n => Line(n))]);
        _chooser.KeepClear = Sample.Id(1);
        Assert.DoesNotContain(1, Spread(20).Keys);
    }

    [Fact]
    public void Gaming_mode_uses_the_main_line_when_nothing_else_works()
    {
        Lines(Line(1), Line(2, healthy: false));
        _chooser.KeepClear = Sample.Id(1);
        Assert.Equal(1, Choose("a.com"));
    }

    [Fact]
    public void Gaming_mode_moves_new_connections_of_a_site_off_the_main_line()
    {
        Lines(Line(1), Line(2));
        var before = Choose("video.com");
        _chooser.KeepClear = Sample.Id(before);
        Assert.Equal(3 - before, Choose("video.com"));
    }

    [Fact]
    public void Open_connections_are_counted_per_line()
    {
        Lines(Line(1), Line(2));
        var a = _chooser.Choose("a.com", _now)!;
        var b = _chooser.Choose("b.com", _now)!;
        Assert.Equal((1, 1), (_chooser.OpenOn(a.Line.Id), _chooser.OpenOn(b.Line.Id)));
        _chooser.Closed(a, _now);
        Assert.Equal((0, 1), (_chooser.OpenOn(a.Line.Id), _chooser.OpenOn(b.Line.Id)));
    }
}
