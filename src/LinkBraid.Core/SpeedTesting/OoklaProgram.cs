using System.ComponentModel;
using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;

namespace LinkBraid.Core.SpeedTesting;

/// <summary>Gets Ookla's Speedtest program from Ookla, keeps it in LinkBraid's folder and runs it. Only the exact version below is ever started.</summary>
/// <param name="web">Replaces the internet in tests.</param>
public sealed class OoklaProgram(string folder, HttpMessageHandler? web = null) : ISpeedProgram
{
    private const string Download = "https://install.speedtest.net/app/cli/ookla-speedtest-1.3.0-win64.zip";
    private const string Name = "speedtest.exe";
    private const int LargestDownload = 10_000_000, LargestProgram = 20_000_000;

    /// <summary>The test must use the line it is for, and not a proxy.</summary>
    private static readonly string[] ProxyVariables = ["http_proxy", "https_proxy", "all_proxy"];

    private readonly HttpClient _web = new(web ?? new SocketsHttpHandler { UseProxy = false }) { Timeout = TimeSpan.FromMinutes(1), MaxResponseContentBufferSize = LargestDownload };
    private readonly string _file = Path.Combine(folder, Name);

    /// <summary>SHA-256 of speedtest.exe 1.3.0.</summary>
    public string Checksum { get; init; } = "DDA7A5F1283B1CD535645412A1B2FE36ABC7D95E6D671553E741DD370A06C939";

    public bool IsReady
    {
        get
        {
            try
            {
                return File.Exists(_file) && IsRight(File.ReadAllBytes(_file));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }
    }

    public async Task<bool> GetAsync(CancellationToken cancel)
    {
        try
        {
            using var zip = new ZipArchive(new MemoryStream(await _web.GetByteArrayAsync(Download, cancel)));
            if (zip.GetEntry(Name) is not { Length: <= LargestProgram } entry) return false;
            var program = new byte[entry.Length];
            await using (var from = await entry.OpenAsync(cancel)) await from.ReadExactlyAsync(program, cancel);
            if (!IsRight(program)) return false;
            Directory.CreateDirectory(folder);
            await File.WriteAllBytesAsync(_file, program, cancel);
            return true;
        }
        catch (Exception e) when (!cancel.IsCancellationRequested && e is (HttpRequestException or OperationCanceledException or InvalidDataException or IOException or UnauthorizedAccessException))
        {
            return false;
        }
    }

    public async IAsyncEnumerable<string> RunAsync(IReadOnlyList<string> arguments, [EnumeratorCancellation] CancellationToken cancel)
    {
        var start = new ProcessStartInfo(_file, arguments) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8 };
        foreach (var name in ProxyVariables) start.Environment.Remove(name);
        using var process = Process.Start(start)!;
        await using var stop = cancel.Register(() => End(process));
        try
        {
            while (await process.StandardOutput.ReadLineAsync(cancel) is { } line) yield return line;
        }
        finally
        {
            End(process);
        }

        cancel.ThrowIfCancellationRequested(); // ending it also ends its output, which would look like a normal end
    }

    private static void End(Process process)
    {
        try
        {
            process.Kill();
        }
        catch (Exception e) when (e is InvalidOperationException or Win32Exception)
        {
            // It has ended by itself.
        }
    }

    private bool IsRight(byte[] program) => Convert.ToHexString(SHA256.HashData(program)).Equals(Checksum, StringComparison.OrdinalIgnoreCase);
}
