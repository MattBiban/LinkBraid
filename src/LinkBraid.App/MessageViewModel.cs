using CommunityToolkit.Mvvm.Input;

namespace LinkBraid.App;

public enum MessageKind { Info, Good, Warning }

/// <summary>One plain message at the top of the window, sometimes with a button.</summary>
/// <param name="Key">Messages about the same thing share a key, so a newer one replaces the older one.</param>
public sealed record MessageViewModel(string Key, MessageKind Kind, string Text, string? ActionText, IRelayCommand? Action, IRelayCommand Dismiss)
{
    /// <summary>What a screen reader says for this item.</summary>
    public override string ToString() => Text;
}
