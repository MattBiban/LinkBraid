using LinkBraid.Core;

namespace LinkBraid.App;

/// <summary>One entry in the "Main connection" list: an Auto option or a line by name.</summary>
public sealed record MainOptionViewModel(MainChoice Choice, string Name)
{
    /// <summary>What a screen reader says for this item.</summary>
    public override string ToString() => Name;
}
