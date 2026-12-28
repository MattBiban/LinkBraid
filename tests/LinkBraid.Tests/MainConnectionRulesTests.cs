using LinkBraid.Core;
using LinkBraid.Core.MainConnection;

namespace LinkBraid.Tests;

public class MainConnectionRulesTests
{
    private readonly MainConnectionRules _rules = new();
    private readonly Dictionary<int, MainCandidate> _lines = [];
    private readonly HashSet<Guid> _ticked = [];
    private MainChoice _choice = MainChoice.LowestPing;
    private bool _gaming;
    private int _windowsDefault = 1;
    private int _second;
    private readonly List<(int Second, MainChange Change, int Main)> _changes = [];

    private void Set(int number, double ping, bool usable = true)
    {
        _lines[number] = new(Sample.Id(number), usable, ping);
        _ticked.Add(Sample.Id(number));
    }

    private int Main => _rules.Current is { } id ? id.ToByteArray()[0] : 0;

    private void Run(int seconds)
    {
        for (var i = 0; i < seconds; i++, _second++)
        {
            var decision = _rules.Update(TimeSpan.FromSeconds(_second), [.. _lines.Values], _ticked.Contains, _choice, _gaming, Sample.Id(_windowsDefault));
            if (decision.Change != MainChange.None) _changes.Add((_second, decision.Change, Main));
        }
    }

    [Fact]
    public void Nothing_ticked_means_no_main_connection()
    {
        Run(3);
        Assert.Equal(0, Main);
        Assert.Empty(_changes);
    }

    [Theory]
    [InlineData(false)] // Auto starts with the line Windows uses
    [InlineData(true)] // chosen by name
    public void At_start_it_waits_for_the_right_line_instead_of_taking_the_first_one_that_answers(bool byName)
    {
        _choice = byName ? MainChoice.Always(Sample.Id(1)) : MainChoice.LowestPing;
        Set(2, 9);
        _lines[1] = new(Sample.Id(1), false, null, IsChecking: true);
        _ticked.Add(Sample.Id(1));
        Run(2);
        Assert.Equal(0, Main);
        Set(1, 12);
        Run(1);
        Assert.Equal([(2, MainChange.Started, 1)], _changes);
    }

    [Fact]
    public void At_start_it_does_not_wait_for_a_line_without_internet()
    {
        _choice = MainChoice.Always(Sample.Id(1));
        Set(2, 9);
        Set(1, 12, usable: false);
        Run(1);
        Assert.Equal(2, Main);
    }

    [Fact]
    public void It_starts_with_the_line_Windows_already_uses_so_nothing_changes_needlessly()
    {
        Set(1, 12);
        Set(2, 9);
        Run(60);
        Assert.Equal(1, Main);
    }

    [Fact]
    public void Lowest_ping_switches_after_ten_seconds_of_being_five_ms_better()
    {
        Set(1, 30);
        Set(2, 9);
        Run(10);
        Assert.Equal(1, Main);
        Run(2);
        Assert.Equal(2, Main);
        Assert.Equal(MainChange.BetterPing, _changes[^1].Change);
    }

    [Fact]
    public void A_short_improvement_is_ignored()
    {
        Set(1, 30);
        Set(2, 9);
        Run(8);
        Set(2, 28);
        Run(2);
        Set(2, 9);
        Run(9);
        Assert.Equal(1, Main);
    }

    [Fact]
    public void Automatic_switches_are_at_least_thirty_seconds_apart()
    {
        Set(1, 30);
        Set(2, 9);
        Run(12);
        Set(1, 4);
        Set(2, 60);
        Run(29);
        Assert.Equal(2, Main);
        Run(3);
        Assert.Equal(1, Main);
        Assert.True(_changes[^1].Second - _changes[^2].Second >= 30);
    }

    [Fact]
    public void While_a_speed_test_fills_the_lines_ping_never_causes_a_switch()
    {
        Set(1, 20);
        Set(2, 5);
        _rules.IgnorePing = true;
        Run(40);
        Assert.Equal(1, Main);
        _rules.IgnorePing = false; // the ten seconds start now
        Run(9);
        Assert.Equal(1, Main);
        Run(5);
        Assert.Equal(2, Main);
    }

    [Fact]
    public void Highest_ping_uses_the_slowest_line_and_leaves_the_others_free()
    {
        _choice = MainChoice.HighestPing;
        Set(1, 4);
        Set(2, 9);
        Set(3, 41);
        Run(12);
        Assert.Equal(3, Main);
    }

    [Fact]
    public void My_own_choice_is_never_changed_for_ping_reasons()
    {
        _choice = MainChoice.Always(Sample.Id(2));
        Set(1, 4);
        Set(2, 200);
        Run(120);
        Assert.Equal(2, Main);
    }

    [Fact]
    public void Choosing_by_hand_works_at_once()
    {
        Set(1, 4);
        Set(2, 9);
        Run(5);
        _choice = MainChoice.Always(Sample.Id(2));
        Run(1);
        Assert.Equal((2, MainChange.Chosen), (Main, _changes[^1].Change));
        _choice = MainChoice.LowestPing;
        Run(1);
        Assert.Equal(1, Main);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void When_another_line_drops_nothing_about_the_main_line_changes(bool gaming)
    {
        _gaming = gaming;
        Set(1, 4);
        Set(2, 9);
        Set(3, 41);
        Run(5);
        _changes.Clear();
        Set(2, 9, usable: false);
        Run(20);
        _lines.Remove(3);
        Run(20);
        Assert.Equal(1, Main);
        Assert.Empty(_changes);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_dead_main_line_is_replaced_at_once_by_the_best_left(bool gaming)
    {
        Set(1, 4);
        Set(2, 41);
        Set(3, 9);
        Run(5);
        _gaming = gaming;
        Set(1, 4, usable: false);
        Run(1);
        Assert.Equal((3, MainChange.Dropped), (Main, _changes[^1].Change));
    }

    [Fact]
    public void With_highest_ping_the_best_left_is_the_slowest()
    {
        _choice = MainChoice.HighestPing;
        _windowsDefault = 3;
        Set(1, 4);
        Set(2, 9);
        Set(3, 41);
        Run(2);
        Set(3, 41, usable: false);
        Run(1);
        Assert.Equal(2, Main);
    }

    [Fact]
    public void It_switches_back_after_the_main_line_was_healthy_for_thirty_seconds()
    {
        Set(1, 4);
        Set(2, 6);
        Run(5);
        Set(1, 4, usable: false);
        Run(5);
        Set(1, 4);
        Run(30);
        Assert.Equal(2, Main);
        Run(1);
        Assert.Equal((1, MainChange.CameBack), (Main, _changes[^1].Change));
    }

    [Fact]
    public void Another_drop_while_waiting_starts_the_thirty_seconds_again()
    {
        Set(1, 4);
        Set(2, 6);
        Run(5);
        Set(1, 4, usable: false);
        Run(5);
        Set(1, 4);
        Run(20);
        Set(1, 4, usable: false);
        Run(1);
        Set(1, 4);
        Run(20);
        Assert.Equal(2, Main);
        Run(11);
        Assert.Equal(1, Main);
    }

    [Fact]
    public void My_chosen_phone_becomes_main_again_after_it_was_unplugged()
    {
        _choice = MainChoice.Always(Sample.Id(3));
        Set(1, 4);
        Set(3, 41);
        Run(3);
        Assert.Equal(3, Main);
        _lines.Remove(3);
        Run(60);
        Assert.Equal(1, Main);
        Set(3, 41);
        Run(31);
        Assert.Equal(3, Main);
    }

    [Fact]
    public void In_gaming_mode_ping_never_causes_a_switch()
    {
        Set(1, 90);
        Set(2, 9);
        Run(1);
        _gaming = true;
        Run(120);
        Assert.Equal(1, Main);
    }

    [Fact]
    public void In_gaming_mode_coming_back_is_offered_not_done()
    {
        Set(1, 4);
        Set(2, 9);
        Run(5);
        _gaming = true;
        Set(1, 4, usable: false);
        Run(3);
        Set(1, 4);
        Run(29);
        Assert.False(_rules.CanSwitchBack);
        Run(60);
        Assert.Equal(2, Main);
        Assert.True(_rules.CanSwitchBack);
        _rules.SwitchBack();
        Run(1);
        Assert.Equal(1, Main);
        Assert.False(_rules.CanSwitchBack);
    }

    [Fact]
    public void Gaming_mode_can_lock_the_steadiest_line()
    {
        Set(1, 4);
        Set(2, 6);
        Run(5);
        _gaming = true;
        _rules.LockOn(Sample.Id(2));
        Run(60);
        Assert.Equal(2, Main);
    }

    [Fact]
    public void Unticking_the_main_line_moves_on_without_waiting_for_it()
    {
        Set(1, 4);
        Set(2, 9);
        Run(5);
        _lines.Remove(1);
        _ticked.Remove(Sample.Id(1));
        Run(1);
        Assert.Equal(2, Main);
        Assert.Null(_rules.WaitingFor);
    }

    [Fact]
    public void With_every_line_down_the_main_line_stays_where_it_was()
    {
        Set(1, 4);
        Set(2, 9);
        Run(5);
        Set(1, 4, usable: false);
        Set(2, 9, usable: false);
        Run(5);
        Assert.Equal(1, Main);
    }

    [Fact]
    public void An_auto_choice_does_not_return_to_a_line_that_got_clearly_worse()
    {
        Set(1, 4);
        Set(2, 9);
        Run(5);
        Set(1, 4, usable: false);
        Run(5);
        Set(1, 80);
        Run(60);
        Assert.Equal(2, Main);
    }
}
