using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace LinkBraid.App;

/// <summary>A small picture from the Windows icon font. Screen readers skip it, because the words next to it say the same.</summary>
public sealed class Glyph : TextBlock
{
    protected override AutomationPeer? OnCreateAutomationPeer() => null;
}
