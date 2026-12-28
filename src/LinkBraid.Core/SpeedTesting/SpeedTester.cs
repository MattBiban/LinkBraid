using System.ComponentModel;
using System.Net;
using System.Text.Json;

namespace LinkBraid.Core.SpeedTesting;

/// <summary>Ookla's own Speedtest program. LinkBraid never contains it: every user gets it from Ookla, after accepting Ookla's terms.</summary>
public interface ISpeedProgram
{
    bool IsReady { get; }

    /// <returns>False when it could not be downloaded.</returns>
    Task<bool> GetAsync(CancellationToken cancel);

    /// <summary>Runs it and hands over every line it writes, as soon as it is there. Cancelling ends the program.</summary>
    IAsyncEnumerable<string> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancel);
}

/// <param name="Name">For example "Wave Net, Tripoli".</param>
public sealed record SpeedServer(int Id, string Name)
{
    /// <summary>What a screen reader says for this item.</summary>
    public override string ToString() => Name;
}

public enum SpeedTestStep { Connecting, Download, Upload, Done, Failed }

/// <summary>How far the test of one line is. Speeds are in bits per second, and move until their step is over.</summary>
/// <param name="Share">How much of the test is done, from 0 to 1.</param>
public sealed record LineSpeed(
    SpeedTestStep Step = SpeedTestStep.Connecting, double Share = 0, double? PingMs = null, double? DownBps = null, double? UpBps = null, string Server = "");

/// <summary>Measures the speed of one line with Ookla's program.</summary>
public sealed class SpeedTester(ISpeedProgram program)
{
    private const int BitsPerByte = 8;
    private static readonly TimeSpan LongestSearch = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan FirstMoment = TimeSpan.FromSeconds(1); // its numbers are far too high or too low

    /// <summary>The user has accepted these in the window, see <see cref="AppSettings.AcceptedOoklaTerms"/>.</summary>
    private static readonly string[] Accepted = ["--accept-license", "--accept-gdpr", "--format=json"];

    public TimeSpan LongestTest { get; init; } = TimeSpan.FromSeconds(90);

    private sealed record Message(string? Type, Place? Server, Place[]? Servers, PingTime? Ping, Speed? Download, Speed? Upload);

    private sealed record Place(int Id, string? Name, string? Location)
    {
        public string Words => string.Join(", ", new[] { Name, Location }.Where(w => !string.IsNullOrWhiteSpace(w)));
    }

    private sealed record PingTime(double? Latency);

    /// <param name="Bandwidth">Bytes per second.</param>
    /// <param name="Elapsed">Milliseconds.</param>
    private sealed record Speed(double Bandwidth, double Elapsed, double Progress);

    /// <returns>The servers near you, the nearest first. Empty when there was no answer.</returns>
    public async Task<IReadOnlyList<SpeedServer>> FindServersAsync(CancellationToken cancel)
    {
        List<SpeedServer> found = [];
        await RunAsync([.. Accepted, "--servers"], LongestSearch, message => found.AddRange((message.Servers ?? []).Select(s => new SpeedServer(s.Id, s.Words))), cancel);
        return found;
    }

    /// <param name="from">The address of the line to test. The program sends and receives everything over that line.</param>
    /// <param name="server">Null for the nearest one.</param>
    public async Task<LineSpeed> TestAsync(IPAddress from, int? server, Action<LineSpeed> show, CancellationToken cancel)
    {
        List<string> arguments = [.. Accepted, "--progress=yes", "--progress-update-interval=250", $"--ip={from}"];
        if (server is { } id) arguments.Add($"--server-id={id}");
        var speed = new LineSpeed();
        await RunAsync(arguments, LongestTest, message => show(speed = Next(speed, message)), cancel);
        return speed.Step == SpeedTestStep.Done ? speed : speed with { Step = SpeedTestStep.Failed };
    }

    private static LineSpeed Next(LineSpeed speed, Message message) => message switch
    {
        { Type: "testStart", Server: { } server } => speed with { Server = server.Words },
        { Type: "ping", Ping: { } ping } => speed with { PingMs = ping.Latency },
        { Type: "download", Download: { } down } => speed with { Step = SpeedTestStep.Download, Share = down.Progress / 2, DownBps = Bps(down) },
        { Type: "upload", Upload: { } up } => speed with { Step = SpeedTestStep.Upload, Share = 0.5 + up.Progress / 2, UpBps = Bps(up) },
        { Type: "result", Download: { } down, Upload: { } up } => new(
            SpeedTestStep.Done, 1, message.Ping?.Latency ?? speed.PingMs, down.Bandwidth * BitsPerByte, up.Bandwidth * BitsPerByte, message.Server?.Words ?? speed.Server),
        _ => speed,
    };

    private static double? Bps(Speed speed) => speed.Elapsed < FirstMoment.TotalMilliseconds ? null : speed.Bandwidth * BitsPerByte;

    /// <summary>Ends quietly when the program can't start, takes too long or says nothing useful. Only the caller's own cancelling is passed on.</summary>
    private async Task RunAsync(IReadOnlyList<string> arguments, TimeSpan limit, Action<Message> read, CancellationToken cancel)
    {
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        patience.CancelAfter(limit);
        try
        {
            await foreach (var line in program.RunAsync(arguments, patience.Token))
            {
                if (Read(line) is { } message) read(message);
            }
        }
        catch (Exception e) when (!cancel.IsCancellationRequested && e is (OperationCanceledException or Win32Exception or IOException or InvalidOperationException))
        {
            // No result says enough.
        }
    }

    private static Message? Read(string line)
    {
        try
        {
            return JsonSerializer.Deserialize<Message>(line, JsonSerializerOptions.Web);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
