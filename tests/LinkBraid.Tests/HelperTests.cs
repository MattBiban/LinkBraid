using LinkBraid.Core.Adapters;
using LinkBraid.Core.MainConnection;
using LinkBraid.Core.Restoring;

namespace LinkBraid.Tests;

/// <summary>Runs the real pipe between the app side and the helper side, with pretend metrics and without administrator rights.</summary>
public sealed class HelperTests : IDisposable
{
    private sealed class FakeMetrics : IInterfaceMetrics
    {
        public Dictionary<ulong, (bool, uint)> Values { get; } = new() { [1] = (true, 25), [2] = (true, 45) };
        public (bool IsAutomatic, uint Metric)? Read(ulong luid) => Values.TryGetValue(luid, out var value) ? value : null;
        public void Write(ulong luid, bool isAutomatic, uint metric) => Values[luid] = (isAutomatic, isAutomatic ? (uint)luid * 20 + 5 : metric);
    }

    private readonly string _folder = Directory.CreateTempSubdirectory("Matty's LinkBraid ").FullName;
    private readonly FakeMetrics _windows = new();
    private readonly List<Adapter> _adapters = [Sample.Adapter(1) with { Luid = 1 }, Sample.Adapter(2) with { Luid = 2 }];
    private readonly RestoreFile _file;
    private Task _helper = Task.CompletedTask;

    public HelperTests() => _file = new RestoreFile(Path.Combine(_folder, "restore.json"));

    public void Dispose() => Directory.Delete(_folder, true);

    private HelperClient Client(bool accept = true) => new(_file, _windows, () => _adapters, pipe =>
    {
        if (accept) _helper = HelperHost.RunAsync(pipe, Environment.ProcessId, new MetricSwitcher(_windows, () => _adapters));
        return accept;
    });

    [Fact]
    public async Task It_switches_and_restores_over_the_pipe()
    {
        await using var client = Client();
        Assert.True(await client.StartAsync());
        Assert.True(await client.SetMainAsync(Sample.Id(2)));
        Assert.Equal((false, 10u), _windows.Values[2]);
        Assert.Equal(2, _file.Read().Metrics.Count); // saved before the change
        await client.RestoreAsync();
        Assert.Equal((true, 45u), _windows.Values[2]);
        Assert.True(_file.Read().IsEmpty);
    }

    [Fact]
    public async Task Switching_and_restoring_never_wait_for_the_window()
    {
        var limit = TimeSpan.FromSeconds(3);
        var client = Client();
        Assert.True(await BusyWindow.Run(client.StartAsync).WaitAsync(limit));
        Assert.True(await BusyWindow.Run(() => client.SetMainAsync(Sample.Id(2))).WaitAsync(limit));
        await BusyWindow.Run(() => client.DisposeAsync().AsTask()).WaitAsync(limit);
        Assert.Equal((true, 45u), _windows.Values[2]);
    }

    [Fact]
    public async Task If_the_app_disappears_the_helper_restores_and_ends()
    {
        for (var i = 0; i < 40; i++) // the pipe can break at different moments
        {
            var client = Client();
            await client.StartAsync();
            await client.SetMainAsync(Sample.Id(2));
            client.Abandon();
            await _helper.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal((true, 45u), _windows.Values[2]);
        }
    }

    [Fact]
    public async Task Saying_no_to_the_administrator_question_changes_nothing()
    {
        await using var client = Client(accept: false);
        Assert.False(await client.StartAsync());
        Assert.False(client.IsRunning);
        Assert.False(await client.SetMainAsync(Sample.Id(2)));
        Assert.Equal((true, 45u), _windows.Values[2]);
        Assert.True(_file.Read().IsEmpty);
    }

    [Fact]
    public async Task The_helper_refuses_a_pipe_of_another_program()
    {
        var pipe = $"LinkBraid.test.{Guid.NewGuid():N}";
        await using var server = new System.IO.Pipes.NamedPipeServerStream(pipe);
        var run = HelperHost.RunAsync(pipe, Environment.ProcessId + 1, new MetricSwitcher(_windows, () => _adapters));
        await run.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal((true, 45u), _windows.Values[2]);
    }
}
