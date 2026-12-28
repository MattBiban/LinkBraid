using CommunityToolkit.Mvvm.ComponentModel;
using LinkBraid.Core;

namespace LinkBraid.App;

/// <summary>The settings window. The only settings there are. Every change is saved at once.</summary>
/// <param name="usePingTarget">Tries a new ping target. Returns what is wrong with it, or nothing when it is in use now.</param>
public sealed partial class SettingsViewModel(SettingsStore settings, Func<string, Task<string>> usePingTarget) : ObservableObject
{
    /// <summary>The version and its updates. Null hides them.</summary>
    public UpdatesViewModel? Updates { get; init; }

    /// <summary>Switches the open windows at once. Set by the app.</summary>
    internal Action<Look>? UseLook { get; init; }

    [ObservableProperty] public partial Look Look { get; set; } = settings.Current.Look;

    /// <summary>An address or a name, such as a game server.</summary>
    [ObservableProperty] public partial string PingTarget { get; set; } = settings.Current.PingTarget;

    /// <summary>What is wrong with the ping target. Empty when it is fine.</summary>
    [ObservableProperty] public partial string PingTargetProblem { get; set; } = "";

    [ObservableProperty] public partial bool KeepSitesTogether { get; set; } = settings.Current.KeepSitesTogether;

    /// <summary>Websites that always stay on one connection, one per line.</summary>
    [ObservableProperty] public partial string KeepList { get; set; } = string.Join(Environment.NewLine, settings.Current.KeepOnOneLine);

    [ObservableProperty] public partial bool StartWithWindows { get; set; } = WindowsStartup.IsOn;

    internal Task Checking { get; private set; } = Task.CompletedTask;

    partial void OnPingTargetChanged(string value) => Checking = CheckAsync(value.Trim());

    partial void OnLookChanged(Look value)
    {
        settings.Update(s => s with { Look = value });
        UseLook?.Invoke(value);
    }

    partial void OnKeepSitesTogetherChanged(bool value) => settings.Update(s => s with { KeepSitesTogether = value });

    partial void OnKeepListChanged(string value) =>
        settings.Update(s => s with { KeepOnOneLine = [.. value.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)] });

    partial void OnStartWithWindowsChanged(bool value) => WindowsStartup.IsOn = value;

    private async Task CheckAsync(string target)
    {
        PingTargetProblem = "";
        var problem = await usePingTarget(target);
        if (target != PingTarget.Trim()) return; // typed on in the meantime
        PingTargetProblem = problem;
        if (problem.Length == 0) settings.Update(s => s with { PingTarget = target });
    }
}
