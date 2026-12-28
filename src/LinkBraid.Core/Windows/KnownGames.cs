using System.Security;
using Microsoft.Win32;

namespace LinkBraid.Core.Windows;

/// <summary>The games that Windows has recognised on this PC, for its own Game Mode. Only reads.</summary>
public static class KnownGames
{
    private const string List = @"System\GameConfigStore\Children";

    /// <returns>The full path of each game's program.</returns>
    public static IReadOnlyCollection<string> Read()
    {
        try
        {
            using var games = Registry.CurrentUser.OpenSubKey(List);
            return games is null ? [] : [.. games.GetSubKeyNames().Select(name => PathOf(games, name)).OfType<string>().Where(Path.IsPathFullyQualified)];
        }
        catch (Exception e) when (e is IOException or SecurityException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static string? PathOf(RegistryKey games, string name)
    {
        using var game = games.OpenSubKey(name);
        return game?.GetValue("MatchedExeFullPath") as string;
    }
}
