using System.Diagnostics;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace LinkBraid.Core.Updating;

public enum UpdateStep { None, Looking, IsNewest, Found, Downloading, Installing, Failed }

/// <param name="Newer">The version that is out, once it is known.</param>
/// <param name="Problem">What went wrong, in plain words. Empty when nothing did.</param>
public sealed record UpdateState(UpdateStep Step = UpdateStep.None, Version? Newer = null, string Problem = "");

/// <summary>
/// Looks on GitHub for a newer LinkBraid and installs it when the user says so. Asking sends nothing but the request itself.
/// The setup must match the checksum GitHub lists for it. It then asks this app to quit, replaces it and opens it again.
/// Use it from one thread.
/// </summary>
/// <param name="folder">Where the setup is kept until it has done its work.</param>
/// <param name="web">Replaces the internet in tests.</param>
public sealed partial class Updater(string folder, HttpMessageHandler? web = null)
{
    public const string Page = "https://github.com/MattBiban/LinkBraid/releases";
    private const string NewestRelease = "https://api.github.com/repos/MattBiban/LinkBraid/releases/latest";
    private const string OurFiles = Page + "/download/";
    private const string SetupName = "LinkBraid-Setup.exe";
    private const long LargestSetup = 200_000_000;

    private static readonly TimeSpan FirstLook = TimeSpan.FromSeconds(20), NextLook = TimeSpan.FromDays(1), AfterNoAnswer = TimeSpan.FromHours(1);
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    public static Version ThisVersion { get; } = typeof(Updater).Assembly.GetName().Version is { } v ? new(v.Major, v.Minor, v.Build) : new(0, 0, 0);

    // Not through the Windows proxy: while Combine is on that is LinkBraid itself, and it is about to quit.
    private readonly HttpClient _web = new(web ?? new SocketsHttpHandler { UseProxy = false })
    {
        Timeout = Patience,
        DefaultRequestHeaders = { { "User-Agent", "LinkBraid" } }, // GitHub refuses requests without one
    };

    private readonly string _file = Path.Combine(folder, SetupName);
    private Setup? _setup;
    private TimeSpan _next = FirstLook;

    private sealed record Setup(string Url, long Size, string Checksum);

    private sealed record Release([property: JsonPropertyName("tag_name")] string? Tag, [property: JsonPropertyName("assets")] Asset[]? Assets);

    private sealed record Asset(
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("size")] long Size,
        [property: JsonPropertyName("browser_download_url")] string? Url,
        [property: JsonPropertyName("digest")] string? Digest);

    public Version Current { get; init; } = ThisVersion;

    /// <summary>This copy came from the setup, so the setup can replace it. A copy somebody built or unpacked is left alone.</summary>
    public bool IsInstalled { get; init; } = File.Exists(Path.Combine(AppContext.BaseDirectory, "unins000.exe"));

    /// <summary>Runs the setup and returns its exit code. Normally this app has quit long before that.</summary>
    public Func<string, Task<int>> RunSetup { get; init; } = RunAsync;

    public UpdateState State { get; private set; } = new();

    public event Action? Changed;

    /// <summary>One click is enough. Otherwise the user can still get the update from its page.</summary>
    public bool CanInstall => IsInstalled && State.Step == UpdateStep.Found && _setup is not null;

    private bool IsBusy => State.Step is UpdateStep.Looking or UpdateStep.Downloading or UpdateStep.Installing;

    [GeneratedRegex(@"^v(\d{1,5}\.\d{1,5}\.\d{1,5})$")]
    private static partial Regex Tag { get; }

    /// <summary>Call it every few seconds. It looks soon after the start, then once a day, and again after an hour when there was no answer.</summary>
    /// <param name="now">Time since the app started.</param>
    public async Task TickAsync(TimeSpan now, bool isAllowed)
    {
        if (!isAllowed || !IsInstalled || IsBusy || now < _next) return;
        _next = now + NextLook;
        // Nobody is waiting for this answer, so no answer is not worth a message.
        if (await AskAsync() is { } found) Show(found);
        else _next = now + AfterNoAnswer;
    }

    /// <summary>The user is waiting for the answer.</summary>
    public async Task LookAsync()
    {
        if (IsBusy) return;
        Show(State with { Step = UpdateStep.Looking, Problem = "" });
        Show(await AskAsync() ?? new(UpdateStep.Failed, null, "GitHub didn't answer. Check your internet connection and try again."));
    }

    /// <summary>Downloads the setup, checks it and starts it.</summary>
    public async Task InstallAsync()
    {
        if (!CanInstall) return;
        var found = State with { Problem = "" };
        Show(found with { Step = UpdateStep.Downloading });
        try
        {
            if (!await DownloadAsync(_setup!))
            {
                RemoveSetup();
                Show(found with { Problem = "The download arrived damaged, so it was thrown away. Try again." });
                return;
            }

            Show(found with { Step = UpdateStep.Installing });
            var code = await RunSetup(_file);
            Show(found with { Problem = code == 0 ? "" : $"The setup could not finish (code {code}). Try again, or download it from its page." });
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            RemoveSetup();
            Show(found with { Problem = "The update could not be downloaded. Check your internet connection and try again." });
        }
    }

    /// <returns>Null when there was no useful answer.</returns>
    private async Task<UpdateState?> AskAsync()
    {
        try
        {
            var release = await _web.GetFromJsonAsync<Release>(NewestRelease);
            if (release?.Tag is null || Tag.Match(release.Tag) is not { Success: true } tag) return null;
            var version = Version.Parse(tag.Groups[1].Value);
            _setup = version > Current ? UsableSetup(release.Assets) : null;
            if (version > Current) return new(UpdateStep.Found, version);
            RemoveSetup();
            return new(UpdateStep.IsNewest);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>Only a file from LinkBraid's own releases, with a checksum to hold it against.</summary>
    private static Setup? UsableSetup(Asset[]? assets) =>
        assets?.FirstOrDefault(a => a.Name == SetupName) is { Url: { } url, Digest: { Length: 71 } digest, Size: > 0 and <= LargestSetup } asset
        && url.StartsWith(OurFiles, StringComparison.Ordinal) && digest.StartsWith("sha256:", StringComparison.Ordinal)
            ? new(url, asset.Size, digest[7..]) : null;

    /// <returns>False when the file is not the one GitHub lists.</returns>
    private async Task<bool> DownloadAsync(Setup setup)
    {
        Directory.CreateDirectory(folder);
        using var answer = await _web.GetAsync(setup.Url, HttpCompletionOption.ResponseHeadersRead);
        answer.EnsureSuccessStatusCode();
        await using var from = await answer.Content.ReadAsStreamAsync();
        await using var to = File.Create(_file);
        using var checksum = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var limit = new CancellationTokenSource(Patience);
        var part = new byte[1 << 16];
        long done = 0;
        for (int read; (read = await from.ReadAsync(part, limit.Token)) > 0;)
        {
            if ((done += read) > setup.Size) return false;
            checksum.AppendData(part, 0, read);
            await to.WriteAsync(part.AsMemory(0, read), limit.Token);
            limit.CancelAfter(Patience); // of silence, not for the whole file
        }

        return Convert.ToHexString(checksum.GetHashAndReset()).Equals(setup.Checksum, StringComparison.OrdinalIgnoreCase);
    }

    private void RemoveSetup()
    {
        try
        {
            if (File.Exists(_file)) File.Delete(_file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Still in use. The next look tries again.
        }
    }

    private void Show(UpdateState state)
    {
        if (state == State) return;
        State = state;
        Changed?.Invoke();
    }

    private static async Task<int> RunAsync(string file)
    {
        using var setup = Process.Start(new ProcessStartInfo(file, "/SILENT /SUPPRESSMSGBOXES /NORESTART /WINDOW=1") { UseShellExecute = false })!;
        await setup.WaitForExitAsync();
        return setup.ExitCode;
    }
}
