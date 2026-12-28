using System.IO.Pipes;
using LinkBraid.Core.Adapters;
using LinkBraid.Core.Restoring;

namespace LinkBraid.Core.MainConnection;

/// <summary>Changes which line Windows sends new traffic to.</summary>
public interface IMainSwitch : IAsyncDisposable
{
    bool IsRunning { get; }

    /// <summary>Asks for administrator rights. False when the user said no.</summary>
    Task<bool> StartAsync();

    Task<bool> SetMainAsync(Guid line);
    Task RestoreAsync();
}

/// <summary>The app's side of the helper. Saves the old metrics to the restore file before every change.</summary>
/// <remarks>Never continues on the window's thread (ConfigureAwait), because that thread waits for the restore while the app closes.</remarks>
/// <param name="launch">Starts the helper with this pipe name. False when the user refused.</param>
public sealed class HelperClient(RestoreFile file, IInterfaceMetrics windows, Func<IReadOnlyList<Adapter>> readAdapters, Func<string, bool> launch) : IMainSwitch
{
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan AnswerTimeout = TimeSpan.FromSeconds(5);

    private readonly SemaphoreSlim _oneAtATime = new(1);
    private NamedPipeServerStream? _pipe;
    private StreamReader? _reader;
    private StreamWriter? _writer;

    public bool IsRunning => _pipe is { IsConnected: true };

    public async Task<bool> StartAsync()
    {
        await _oneAtATime.WaitAsync().ConfigureAwait(false);
        try
        {
            if (IsRunning) return true;
            Abandon();
            var name = $"LinkBraid.{Guid.NewGuid():N}";
            var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            // Starting waits for the administrator question, which must not freeze the window.
            if (!await Task.Run(() => launch(name)).ConfigureAwait(false))
            {
                await pipe.DisposeAsync().ConfigureAwait(false);
                return false;
            }

            using var limit = new CancellationTokenSource(ConnectTimeout);
            try
            {
                await pipe.WaitForConnectionAsync(limit.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                await pipe.DisposeAsync().ConfigureAwait(false);
                return false;
            }

            _reader = new StreamReader(pipe, leaveOpen: true);
            _writer = new StreamWriter(pipe, leaveOpen: true) { AutoFlush = true };
            _pipe = pipe;
            return true;
        }
        finally
        {
            _oneAtATime.Release();
        }
    }

    public async Task<bool> SetMainAsync(Guid line)
    {
        if (!IsRunning) return false;
        file.Update(saved =>
        {
            var missing = readAdapters().Where(a => a.CanHaveInternet && saved.Metrics.All(m => m.Adapter != a.Id));
            return saved with { Metrics = [.. saved.Metrics, .. MetricSwitcher.Save(windows, missing)], Owner = Environment.ProcessId };
        });
        return await SendAsync($"{HelperHost.SetMain} {line}").ConfigureAwait(false);
    }

    public async Task RestoreAsync()
    {
        await SendAsync(HelperHost.Restore).ConfigureAwait(false);
        // Without a helper the old values stay in the file, so a later start can still put them back.
        if (!MetricSwitcher.NeedsRestore(windows, file.Read().Metrics)) file.Update(saved => saved with { Metrics = [] });
    }

    /// <summary>Drops the pipe. The helper notices, restores and ends by itself.</summary>
    public void Abandon()
    {
        _pipe?.Dispose();
        _pipe = null;
    }

    public async ValueTask DisposeAsync()
    {
        await RestoreAsync().ConfigureAwait(false);
        Abandon();
    }

    private async Task<bool> SendAsync(string command)
    {
        await _oneAtATime.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!IsRunning) return false;
            using var limit = new CancellationTokenSource(AnswerTimeout);
            await _writer!.WriteLineAsync(command.AsMemory(), limit.Token).ConfigureAwait(false);
            return await _reader!.ReadLineAsync(limit.Token).ConfigureAwait(false) == HelperHost.Done;
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException)
        {
            Abandon();
            return false;
        }
        finally
        {
            _oneAtATime.Release();
        }
    }
}
