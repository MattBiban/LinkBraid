using LinkBraid.Core;
using Microsoft.Win32;

namespace LinkBraid.App;

/// <summary>Two entries of the current user in Windows' own start lists.</summary>
internal static class WindowsStartup
{
    private const string Name = "LinkBraid";
    private const string EveryStart = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string NextStartOnly = @"Software\Microsoft\Windows\CurrentVersion\RunOnce";

    /// <summary>Start with Windows, quietly in the tray.</summary>
    public static bool IsOn
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(EveryStart);
            return key?.GetValue(Name) is not null;
        }
        set => Set(EveryStart, value ? $"\"{Environment.ProcessPath}\" --tray" : null);
    }

    /// <summary>
    /// Restores the proxy setting at the next sign-in. Set while Combine is on, so a power cut never leaves the PC pointing at a proxy that is not running.
    /// </summary>
    public static bool RestoresAtNextStart
    {
        set => Set(NextStartOnly, value ? $"\"{Environment.ProcessPath}\" --restore" : null);
    }

    private static void Set(string list, string? command)
    {
        using var key = Registry.CurrentUser.CreateSubKey(list);
        if (command is null) key.DeleteValue(Name, throwOnMissingValue: false);
        else key.SetValue(Name, command);
    }
}

/// <summary>For when the app cannot restore by itself: a second process that waits for it to end, and an entry for the next sign-in.</summary>
internal sealed class SafetyNet : ISafetyNet
{
    private bool _isWatching;

    public void Arm()
    {
        WindowsStartup.RestoresAtNextStart = true;
        if (_isWatching) return;
        _isWatching = true;
        Program.StartSelf([Program.Watch, Environment.ProcessId.ToString()])?.Dispose();
    }

    public void Disarm() => WindowsStartup.RestoresAtNextStart = false;
}
