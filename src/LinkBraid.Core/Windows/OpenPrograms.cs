using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using LinkBraid.Core.MainConnection;

namespace LinkBraid.Core.Windows;

/// <summary>Reads which program has which connection open. Only looks, and keeps nothing.</summary>
/// <param name="readGames">The full paths of all games. Leave it out to use Windows' own list.</param>
public sealed class OpenPrograms(Func<IReadOnlyCollection<string>>? readGames = null) : IOpenPrograms
{
    private const int ReadGamesEveryMs = 10_000;

    private sealed record Games(HashSet<string> Paths, long ReadAt);

    private readonly Func<IReadOnlyCollection<string>> _readGames = readGames ?? KnownGames.Read;
    private volatile Games? _games;

    public IReadOnlyList<OpenConnection> Read() => IpHelper.Connections();

    public string? NameOf(int programId)
    {
        try
        {
            using var program = Process.GetProcessById(programId);
            return program.MainWindowHandle == 0 ? null : program.ProcessName;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return null; // it has just closed
        }
    }

    public bool IsGame(int programId)
    {
        var games = _games;
        if (games is null || Environment.TickCount64 - games.ReadAt > ReadGamesEveryMs)
            _games = games = new(_readGames().ToHashSet(StringComparer.OrdinalIgnoreCase), Environment.TickCount64);
        return games.Paths.Count > 0 && PathOf(programId) is { } path && games.Paths.Contains(path);
    }

    /// <summary>Asks only for what every program may know about another, so a game's own protection is left alone.</summary>
    private static string? PathOf(int programId)
    {
        const uint limitedInformation = 0x1000;
        var program = OpenProcess(limitedInformation, false, programId);
        if (program == 0) return null;
        try
        {
            var path = new StringBuilder(1024);
            var length = path.Capacity;
            return QueryFullProcessImageName(program, 0, path, ref length) ? path.ToString() : null;
        }
        finally
        {
            CloseHandle(program);
        }
    }

    [DllImport("kernel32.dll")] private static extern nint OpenProcess(uint access, bool inherit, int programId);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageName(nint program, uint flags, StringBuilder path, ref int length);
}
