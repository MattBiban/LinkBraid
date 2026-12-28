using System.Collections.Immutable;
using System.Text.Json;

namespace LinkBraid.Core;

/// <summary>Dark or light, or whichever of the two Windows uses.</summary>
public enum Look { LikeWindows, Dark, Light }

/// <summary>Everything the app remembers between runs.</summary>
public sealed record AppSettings
{
    public ImmutableHashSet<Guid> Ticked { get; init => field = value ?? []; } = [];
    public ImmutableDictionary<Guid, string> Names { get; init => field = value ?? field; } = ImmutableDictionary<Guid, string>.Empty;

    /// <summary>The last network of each WiFi adapter, for the "Connect WiFi" button.</summary>
    public ImmutableDictionary<Guid, string> LastNetworks { get; init => field = value ?? field; } = ImmutableDictionary<Guid, string>.Empty;

    public string PingTarget { get; init => field = value ?? field; } = "1.1.1.1";
    public bool KeepSitesTogether { get; init; } = true;
    public ImmutableList<string> KeepOnOneLine { get; init => field = value ?? []; } = [];
    public MainChoice Main { get; init => field = value ?? MainChoice.LowestPing; } = MainChoice.LowestPing;
    public GraphChoices Graph { get; init => field = value ?? new(); } = new();
    public Look Look { get; init; }
    public bool LookForUpdates { get; init; } = true;

    /// <summary>For the speed test. Ookla's program is not downloaded or started before.</summary>
    public bool AcceptedOoklaTerms { get; init; }
}

/// <summary>Keeps the settings in memory and saves every change. A file that cannot be read starts fresh.</summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private readonly Lock _lock = new();
    private readonly string _path;

    public SettingsStore(string path)
    {
        _path = path;
        Current = Load(path);
    }

    public static string DefaultFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LinkBraid");

    public AppSettings Current { get; private set; }

    public void Update(Func<AppSettings, AppSettings> change)
    {
        lock (_lock)
        {
            Current = change(Current);
            SafeFile.Write(_path, JsonSerializer.Serialize(Current, Json));
        }
    }

    private static AppSettings Load(string path)
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path)) ?? new() : new();
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            return new();
        }
    }
}

internal static class SafeFile
{
    /// <summary>Writes a second file and swaps it in, so a crash halfway never leaves half a file.</summary>
    public static void Write(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + ".new";
        using (var file = File.Create(temporary))
        {
            file.Write(System.Text.Encoding.UTF8.GetBytes(content));
            file.Flush(flushToDisk: true);
        }

        File.Move(temporary, path, overwrite: true);
    }
}
