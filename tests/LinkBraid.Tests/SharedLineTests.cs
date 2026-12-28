using LinkBraid.Core;

namespace LinkBraid.Tests;

public class SharedLineTests
{
    [Fact]
    public void Lines_are_matched_by_router_or_by_public_address()
    {
        var shared = SharedLineCheck.Match(
        [
            new(Sample.Id(1), "AA", "203.0.113.1"), new(Sample.Id(2), "AA", null), new(Sample.Id(3), "BB", "203.0.113.1"),
            new(Sample.Id(4), "CC", "203.0.113.9"), new(Sample.Id(5), null, null), new(Sample.Id(6), null, null),
        ]);
        Assert.Equal([(Sample.Id(1), Sample.Id(2)), (Sample.Id(1), Sample.Id(3))], shared);
    }

    [Fact]
    public async Task Checks_that_overlap_look_up_each_line_once()
    {
        var lookups = new List<Guid>();
        var answer = new TaskCompletionSource();
        var check = new SharedLineCheck(async adapter =>
        {
            lock (lookups) lookups.Add(adapter.Id);
            await answer.Task;
            return new SharedLineCheck.Identity(adapter.Id, "same router", "5.5.5.5");
        });
        var first = check.CheckAsync([Sample.Adapter(1)]);
        var second = check.CheckAsync([Sample.Adapter(1), Sample.Adapter(2)]);
        answer.SetResult();
        Assert.Empty(await first);
        Assert.Equal([(Sample.Id(1), Sample.Id(2))], await second);
        Assert.Equal([Sample.Id(1), Sample.Id(2)], lookups);
    }

    [Fact]
    public async Task A_line_that_gave_no_answer_is_asked_again()
    {
        var works = false;
        var check = new SharedLineCheck(a => Task.FromResult(new SharedLineCheck.Identity(a.Id, null, works ? "5.5.5.5" : null)));
        Assert.Empty(await check.CheckAsync([Sample.Adapter(1), Sample.Adapter(2)]));
        works = true;
        Assert.Single(await check.CheckAsync([Sample.Adapter(1), Sample.Adapter(2)]));
    }
}
