using LinkBraid.Core;
using LinkBraid.Core.Combining;
using LinkBraid.Core.Health;

namespace LinkBraid.Tests;

public sealed class CombinerTests : IAsyncDisposable
{
    private readonly List<Guid> _closed = [];
    private readonly Combiner _combiner;

    public CombinerTests()
    {
        _combiner = new Combiner();
        _combiner.LineClosed += _closed.Add;
    }

    public async ValueTask DisposeAsync() => await _combiner.StopAsync();

    private static Line Line(int number, bool usable = true, bool ticked = true) => new()
    {
        Adapter = Sample.Adapter(number), Name = $"Line {number}", State = usable ? LineState.Online : LineState.NoInternet, IsUsable = usable, IsTicked = ticked,
    };

    [Fact]
    public void Games_are_told_the_main_line_whether_or_not_it_is_kept_clear()
    {
        _combiner.Update([Line(1), Line(2)], new AppSettings(), null, Sample.Id(2));
        Assert.Equal((Sample.Id(2), null), (_combiner.Chooser.Main, _combiner.Chooser.KeepClear));
    }

    [Fact]
    public void Only_ticked_lines_are_used()
    {
        _combiner.Update([Line(1), Line(2, ticked: false), Line(3)], new AppSettings(), null);
        Assert.Equal([Sample.Id(1), Sample.Id(3)], _combiner.Chooser.Lines.Select(l => l.Id));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void A_drop_closes_that_line_once_and_nothing_else(int count)
    {
        var lines = Enumerable.Range(1, count).Select(n => Line(n)).ToArray();
        _combiner.Update(lines, new AppSettings(), null);
        Assert.Empty(_closed);
        lines[1] = Line(2, usable: false);
        _combiner.Update(lines, new AppSettings(), null);
        _combiner.Update(lines, new AppSettings(), null);
        Assert.Equal([Sample.Id(2)], _closed);
    }

    [Fact]
    public void A_line_that_is_pulled_out_completely_is_closed_too()
    {
        _combiner.Update([Line(1), Line(2)], new AppSettings(), null);
        _combiner.Update([Line(1)], new AppSettings(), null);
        Assert.Equal([Sample.Id(2)], _closed);
    }

    [Fact]
    public void Unticking_a_working_line_lets_its_open_connections_finish()
    {
        _combiner.Update([Line(1), Line(2)], new AppSettings(), null);
        _combiner.Update([Line(1), Line(2, ticked: false)], new AppSettings(), null);
        Assert.Empty(_closed);
    }

    [Fact]
    public async Task It_can_be_started_again_after_stopping()
    {
        var first = _combiner.Start(0);
        Assert.True(first > 0);
        await _combiner.StopAsync();
        Assert.False(_combiner.IsRunning);
        Assert.True(_combiner.Start(first) > 0);
    }
}
