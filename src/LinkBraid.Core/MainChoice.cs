namespace LinkBraid.Core;

public enum MainMode { LowestPing, HighestPing, ByName }

/// <param name="Line">Only set for <see cref="MainMode.ByName"/>.</param>
public sealed record MainChoice(MainMode Mode, Guid? Line = null)
{
    public static readonly MainChoice LowestPing = new(MainMode.LowestPing);
    public static readonly MainChoice HighestPing = new(MainMode.HighestPing);

    public static MainChoice Always(Guid line) => new(MainMode.ByName, line);
}
