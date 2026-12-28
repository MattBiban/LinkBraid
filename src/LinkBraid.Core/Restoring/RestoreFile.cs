using System.Text.Json;

namespace LinkBraid.Core.Restoring;

/// <summary>The Windows proxy setting. Flags: 1 direct, 2 proxy, 4 script, 8 detect automatically.</summary>
public sealed record ProxyState(int Flags, string? Server, string? Bypass, string? AutoConfigUrl);

public sealed record SavedMetric(Guid Adapter, ulong Luid, bool IsAutomatic, uint Metric);

/// <summary>What must be put back, and the proxy address this app set.</summary>
public sealed record RestoreData
{
    public ProxyState? Proxy { get; init; }
    public string? OurProxy { get; init; }
    public IReadOnlyList<SavedMetric> Metrics { get; init => field = value ?? []; } = [];

    /// <summary>The process that made the changes.</summary>
    public int Owner { get; init; }

    public bool IsEmpty => Proxy is null && Metrics.Count == 0;
}

/// <summary>Holds the old Windows settings while this app has changed them. It exists only during that time.</summary>
public sealed class RestoreFile(string path)
{
    private readonly Lock _lock = new();

    public RestoreData Read()
    {
        lock (_lock)
        {
            try
            {
                return File.Exists(path) ? JsonSerializer.Deserialize<RestoreData>(File.ReadAllText(path)) ?? new() : new();
            }
            catch (JsonException)
            {
                return new();
            }
        }
    }

    public void Update(Func<RestoreData, RestoreData> change)
    {
        lock (_lock)
        {
            var data = change(Read());
            if (!data.IsEmpty) SafeFile.Write(path, JsonSerializer.Serialize(data));
            else if (File.Exists(path)) File.Delete(path); // Delete alone fails when the folder is missing, as on the first run
        }
    }
}
