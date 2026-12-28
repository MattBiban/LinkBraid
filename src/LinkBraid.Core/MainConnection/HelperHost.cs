using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;

namespace LinkBraid.Core.MainConnection;

/// <summary>
/// The part that runs with administrator rights. It knows two commands, "main" and "restore",
/// and always puts the metrics back before it ends, also when the app disappears.
/// </summary>
public static class HelperHost
{
    public const string SetMain = "main", Restore = "restore", Done = "ok";
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(15);

    /// <param name="appProcess">The app that asked for the helper. A pipe of any other process is refused.</param>
    public static async Task RunAsync(string pipeName, int appProcess, MetricSwitcher switcher)
    {
        await using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        await pipe.ConnectAsync(ConnectTimeout, CancellationToken.None);
        if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var owner) || owner != appProcess) return;

        using var reader = new StreamReader(pipe, leaveOpen: true);
        // Not disposed: that would flush once more and fail when the app is already gone. AutoFlush has sent everything.
        var writer = new StreamWriter(pipe, leaveOpen: true) { AutoFlush = true };
        try
        {
            while (await reader.ReadLineAsync() is { } command) await writer.WriteLineAsync(Execute(command, switcher));
        }
        catch (IOException)
        {
            // The app is gone.
        }
        finally
        {
            switcher.Restore();
        }
    }

    private static string Execute(string command, MetricSwitcher switcher)
    {
        try
        {
            if (command == Restore) switcher.Restore();
            else if (command.Split(' ') is [SetMain, var id] && Guid.TryParse(id, out var line)) switcher.SetMain(line);
            else return "unknown command";
            return Done;
        }
        catch (Exception e)
        {
            Trace.TraceError($"Helper command failed: {e}");
            return "failed";
        }
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetNamedPipeServerProcessId(SafeHandle pipe, out int process);
}
