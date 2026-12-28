using LinkBraid.Core.MainConnection;
using LinkBraid.Core.Restoring;
using LinkBraid.Core.Windows;

namespace LinkBraid.Tests;

internal sealed class FakeSystemProxy : ISystemProxy
{
    public ProxyState State { get; set; } = new(1, null, null, null);
    public ProxyState Read() => State;
    public void Write(ProxyState state) => State = state;
}

internal sealed class FakeMainSwitch : IMainSwitch
{
    public bool SayYes { get; set; } = true;
    public int Questions { get; private set; }
    public List<Guid?> Calls { get; } = [];
    public bool IsRunning { get; set; }

    public Task<bool> StartAsync()
    {
        Questions++;
        return Task.FromResult(IsRunning = SayYes);
    }

    public Task<bool> SetMainAsync(Guid line)
    {
        Calls.Add(line);
        return Task.FromResult(true);
    }

    public Task RestoreAsync()
    {
        Calls.Add(null);
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

internal sealed class FakePrograms : IOpenPrograms
{
    public IReadOnlyList<OpenConnection> Open { get; set; } = [];
    public IReadOnlyList<OpenConnection> Read() => Open;
    public string? NameOf(int programId) => "Game";
    public int Asked { get; private set; }

    public bool IsGame(int programId)
    {
        Asked++;
        return false;
    }
}

/// <summary>The real connections of this PC, where the test itself is the game.</summary>
internal sealed class ThisIsAGame : IOpenPrograms
{
    private readonly OpenPrograms _real = new();
    public bool IsOn { get; set; }
    public IReadOnlyList<OpenConnection> Read() => _real.Read();
    public string? NameOf(int programId) => null;
    public bool IsGame(int programId) => IsOn && programId == Environment.ProcessId;
}

/// <summary>A window thread that is busy: work handed to it never runs.</summary>
internal sealed class BusyWindow : SynchronizationContext
{
    public override void Post(SendOrPostCallback work, object? state)
    {
    }

    public static T Run<T>(Func<T> action)
    {
        var before = Current;
        SetSynchronizationContext(new BusyWindow());
        try
        {
            return action();
        }
        finally
        {
            SetSynchronizationContext(before);
        }
    }
}
