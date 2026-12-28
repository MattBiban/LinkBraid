namespace LinkBraid.Core;

public enum NoticeAction { None, AllowSwitching, SwitchBack, ConnectWiFi, Update }

public enum NoticeKind { Info, Warning }

/// <summary>One plain message. It exists for as long as it is true.</summary>
/// <param name="Key">Stays the same while the message is about the same thing.</param>
public sealed record Notice(string Key, NoticeKind Kind, string Text, NoticeAction Action = NoticeAction.None);

/// <summary>Everything the window shows, at one moment.</summary>
public sealed record EngineState
{
    public IReadOnlyList<Line> Lines { get; init; } = [];
    public bool IsCombining { get; init; }
    public bool CanCombine { get; init; }
    public string CombineHint { get; init; } = "";
    public bool IsGaming { get; init; }
    public bool CanGame { get; init; }
    public string GamingHint { get; init; } = "";

    /// <summary>The line Windows really sends new traffic to, which may differ from the wish for a moment.</summary>
    public Guid? MainLine { get; init; }
    public string MainStatus { get; init; } = "";

    /// <summary>Open proxy connections per ticked line. Empty while Combine is off.</summary>
    public IReadOnlyDictionary<Guid, int> Connections { get; init; } = new Dictionary<Guid, int>();

    public IReadOnlyList<Notice> Notices { get; init; } = [];
}
