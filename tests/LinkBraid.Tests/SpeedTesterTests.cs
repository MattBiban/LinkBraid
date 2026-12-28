using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using LinkBraid.Core.SpeedTesting;

namespace LinkBraid.Tests;

/// <summary>Plays Ookla's program: says what the test tells it to say.</summary>
internal sealed class FakeSpeedProgram : ISpeedProgram
{
    public const string Start = """{"type":"testStart","isp":"Any","server":{"id":7,"name":"Wave","location":"Harbour"}}""";
    public const string Result = """{"type":"result","ping":{"latency":4.2},"download":{"bandwidth":2000000,"bytes":1},"upload":{"bandwidth":1000000,"bytes":1},"server":{"id":7,"name":"Wave","location":"Harbour"}}""";

    public List<string> Started { get; } = [];
    public Func<string, string[]> Says { get; set; } = _ => [Start, Result];

    /// <summary>Keeps every run from ending until the test is over or stopped.</summary>
    public TaskCompletionSource? Hold { get; set; }

    public bool CanStart { get; set; } = true;
    public bool IsReady { get; set; } = true;
    public bool CanGet { get; set; } = true;
    public int Gets { get; private set; }

    public Task<bool> GetAsync(CancellationToken cancel)
    {
        Gets++;
        return Task.FromResult(IsReady = CanGet);
    }

    public async IAsyncEnumerable<string> RunAsync(IReadOnlyList<string> arguments, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancel)
    {
        if (!CanStart) throw new System.ComponentModel.Win32Exception("Blocked");
        var all = string.Join(' ', arguments);
        Started.Add(all);
        foreach (var line in Says(all)) yield return line;
        if (Hold is not null) await Hold.Task.WaitAsync(cancel);
    }
}

public class SpeedTesterTests
{
    private static readonly IPAddress Address = IPAddress.Parse("10.0.0.2");
    private readonly FakeSpeedProgram _ookla = new();

    private async Task<(LineSpeed End, List<LineSpeed> Steps)> Test(int? server = null)
    {
        var steps = new List<LineSpeed>();
        return (await new SpeedTester(_ookla).TestAsync(Address, server, steps.Add, default), steps);
    }

    [Fact]
    public async Task A_test_runs_on_the_line_it_is_for()
    {
        await Test();
        Assert.Contains("--ip=10.0.0.2", _ookla.Started.Single());
        Assert.DoesNotContain("--server-id", _ookla.Started.Single());
        await Test(server: 7);
        Assert.Contains("--server-id=7", _ookla.Started[1]);
    }

    [Fact]
    public async Task Bytes_per_second_become_bits_and_the_steps_are_shown_while_they_run()
    {
        _ookla.Says = _ =>
        [
            FakeSpeedProgram.Start,
            """{"type":"ping","ping":{"latency":5.5,"progress":0.2}}""",
            """{"type":"download","download":{"bandwidth":1500000,"elapsed":4000,"progress":0.5}}""",
            """{"type":"upload","upload":{"bandwidth":500000,"elapsed":4000,"progress":0.5}}""",
            FakeSpeedProgram.Result,
        ];
        var (end, steps) = await Test();
        Assert.Equal(new LineSpeed(SpeedTestStep.Done, 1, 4.2, 16e6, 8e6, "Wave, Harbour"), end);
        Assert.Equal(new LineSpeed(SpeedTestStep.Download, 0.25, 5.5, 12e6, null, "Wave, Harbour"), steps[2]);
        Assert.Equal(new LineSpeed(SpeedTestStep.Upload, 0.75, 5.5, 12e6, 4e6, "Wave, Harbour"), steps[3]);
    }

    [Fact]
    public async Task The_wild_numbers_of_the_first_moment_are_not_shown()
    {
        _ookla.Says = _ => ["""{"type":"upload","upload":{"bandwidth":26602250,"elapsed":16,"progress":0.001}}""", FakeSpeedProgram.Result];
        var (_, steps) = await Test();
        Assert.Equal((SpeedTestStep.Upload, null), (steps[0].Step, steps[0].UpBps));
    }

    [Fact]
    public async Task Without_a_result_the_line_failed()
    {
        _ookla.Says = _ => [FakeSpeedProgram.Start, "not json", "[]", "null", """{"type":"log","message":"Network is unreachable","level":"error"}"""];
        Assert.Equal(SpeedTestStep.Failed, (await Test()).End.Step);
        _ookla.CanStart = false; // for example blocked by an antivirus program
        Assert.Equal(SpeedTestStep.Failed, (await Test()).End.Step);
    }

    [Fact]
    public async Task Stopping_ends_the_test_at_once()
    {
        _ookla.Hold = new();
        using var stop = new CancellationTokenSource();
        var test = new SpeedTester(_ookla).TestAsync(Address, null, _ => { }, stop.Token);
        Assert.False(test.IsCompleted);
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => test);
    }

    [Fact]
    public async Task A_program_that_hangs_is_given_up_on()
    {
        _ookla.Hold = new();
        _ookla.Says = _ => [FakeSpeedProgram.Start];
        var speed = await new SpeedTester(_ookla) { LongestTest = TimeSpan.FromMilliseconds(50) }.TestAsync(Address, null, _ => { }, default);
        Assert.Equal(SpeedTestStep.Failed, speed.Step);
    }

    [Fact]
    public async Task Servers_near_you_are_listed_with_their_place()
    {
        _ookla.Says = _ => ["""{"type":"serverList","servers":[{"id":7,"name":"Wave","location":"Harbour","country":"X"},{"id":9,"name":"Alfa","location":"Batroûn"}]}"""];
        Assert.Equal([new(7, "Wave, Harbour"), new(9, "Alfa, Batroûn")], await new SpeedTester(_ookla).FindServersAsync(default));
        Assert.Contains("--servers", _ookla.Started.Single());
        _ookla.Says = _ => [];
        Assert.Empty(await new SpeedTester(_ookla).FindServersAsync(default));
    }
}

/// <summary>Ookla's website is played by this class, so nothing here goes online.</summary>
public sealed class OoklaProgramTests : HttpMessageHandler
{
    private static readonly byte[] Exe = [.. Enumerable.Range(0, 50_000).Select(i => (byte)(i * 7))];
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"Matty's LinkBraid {Guid.NewGuid()}");
    private byte[]? _sent = Zip(("speedtest.md", [1]), ("speedtest.exe", Exe));
    private string? _asked;

    private static byte[] Zip(params (string Name, byte[] Content)[] files)
    {
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create))
        {
            foreach (var (name, content) in files)
            {
                using var entry = zip.CreateEntry(name).Open();
                entry.Write(content);
            }
        }

        return memory.ToArray();
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
    {
        _asked = request.RequestUri!.ToString();
        return _sent is null ? throw new HttpRequestException("No internet") : Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(_sent) });
    }

    protected override void Dispose(bool disposing)
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
        base.Dispose(disposing);
    }

    private OoklaProgram Program() => new(_folder, this) { Checksum = Convert.ToHexString(SHA256.HashData(Exe)) };

    [Fact]
    public async Task Comes_from_Ookla_and_is_kept()
    {
        Assert.False(Program().IsReady);
        Assert.True(await Program().GetAsync(default));
        Assert.StartsWith("https://install.speedtest.net/", _asked);
        Assert.True(Program().IsReady);
        Assert.Equal([Path.Combine(_folder, "speedtest.exe")], Directory.GetFiles(_folder));
    }

    [Fact]
    public async Task Anything_but_the_known_file_is_refused()
    {
        foreach (var sent in new[] { Zip(("speedtest.exe", [1, 2, 3])), Zip(("other.exe", Exe)), [1, 2, 3], new byte[20_000_000], null })
        {
            _sent = sent;
            Assert.False(await Program().GetAsync(default));
            Assert.False(Program().IsReady);
        }

        Assert.False(Directory.Exists(_folder) && Directory.GetFiles(_folder).Length > 0);
    }

    [Fact]
    public async Task A_file_that_was_changed_later_is_not_used()
    {
        await Program().GetAsync(default);
        File.WriteAllBytes(Path.Combine(_folder, "speedtest.exe"), [1]);
        Assert.False(Program().IsReady);
    }

    [Fact]
    public async Task What_a_program_writes_arrives_line_by_line_and_stopping_ends_it()
    {
        Directory.CreateDirectory(_folder);
        File.Copy(Path.Combine(Environment.SystemDirectory, "cmd.exe"), Path.Combine(_folder, "speedtest.exe"));
        var lines = new List<string>();
        await foreach (var line in Program().RunAsync(["/c", "echo one&echo two"], default)) lines.Add(line);
        Assert.Equal(["one", "two"], lines);

        using var stop = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var line in Program().RunAsync(["/c", "echo one&pause"], stop.Token)) stop.Cancel();
        });
        for (var i = 0; i < 50 && File.Exists(Path.Combine(_folder, "speedtest.exe")); i++)
        {
            try { File.Delete(Path.Combine(_folder, "speedtest.exe")); } // impossible while it still runs
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { await Task.Delay(50); }
        }

        Assert.False(File.Exists(Path.Combine(_folder, "speedtest.exe")));
    }
}
