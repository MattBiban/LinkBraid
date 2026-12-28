using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LinkBraid.Core;
using LinkBraid.Core.Adapters;

namespace LinkBraid.App;

/// <summary>What one card shows. The same object is updated for as long as the line stays online.</summary>
public sealed partial class LineCardViewModel(Line line, MainViewModel window) : ObservableObject
{
    /// <summary>What a screen reader says for this item.</summary>
    public override string ToString() => Name;

    public Guid Id => Line.Id;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Name), nameof(NetworkName), nameof(Ping), nameof(Loss), nameof(Down), nameof(Up), nameof(IsMerged), nameof(MayUseMobileData), nameof(Status))]
    public partial Line Line { get; set; } = line;

    /// <summary>The colour of this line in the graph.</summary>
    [ObservableProperty]
    public partial int? Colour { get; set; }

    /// <summary>Games and calls use this line.</summary>
    [ObservableProperty]
    public partial bool IsMain { get; set; }

    /// <summary>For example "12 connections". Empty while Combine is off.</summary>
    [ObservableProperty]
    public partial string Connections { get; set; } = "";

    [ObservableProperty]
    public partial bool IsRenaming { get; set; }

    [ObservableProperty]
    public partial string NewName { get; set; } = "";

    public string Name => Line.Name;
    public string NetworkName => Line.Adapter.NetworkName ?? Line.Adapter.Description;
    public string Status => Line.IsOnline ? "Connected" : Line.Reason;
    public string Ping => Line.PingMs is { } ping ? $"{Text.Number(ping)} ms" : "–";
    public string Loss => Line.LossPercent is { } loss ? $"{Text.Number(loss)}%" : "–";
    public string Down => Text.Mbps(Line.DownBps);
    public string Up => Text.Mbps(Line.UpBps);
    public bool MayUseMobileData => Line.Adapter.MayUseMobileData;

    public bool IsMerged
    {
        get => Line.IsTicked;
        set
        {
            if (value != Line.IsTicked && window.SetMerged(Line, value)) Line = Line with { IsTicked = value };
            OnPropertyChanged(); // puts the tick back when the answer was no
        }
    }

    [RelayCommand]
    private void SetAsMain() => window.SetAsMain(Line);

    [RelayCommand]
    private void StartRename()
    {
        NewName = Name;
        IsRenaming = true;
    }

    [RelayCommand]
    private void SaveName()
    {
        if (!IsRenaming) return;
        IsRenaming = false;
        window.Rename(Line, NewName.Trim());
    }

    [RelayCommand]
    private void CancelRename() => IsRenaming = false;
}

public sealed record OtherAdapterViewModel(string Name, string Description, string Reason)
{
    /// <summary>What a screen reader says for this item.</summary>
    public override string ToString() => Name;
}

public static class Text
{
    public static string Number(double value) => value.ToString("0", CultureInfo.InvariantCulture);

    /// <summary>One decimal below 10, whole numbers above.</summary>
    public static string Mbps(double bitsPerSecond)
    {
        var mbps = bitsPerSecond / 1_000_000;
        return mbps.ToString(mbps is >= 0.05 and < 9.95 ? "0.0" : "0", CultureInfo.InvariantCulture);
    }

    /// <summary>Shown before ticking an adapter that may not add anything.</summary>
    public static string? NoteBeforeMerging(Line line) => line.Adapter.Kind switch
    {
        AdapterKind.Vpn => $"{line.Name} is a VPN. A VPN usually runs over one of your other lines, so merging it adds no speed and may bypass or break the VPN.",
        AdapterKind.Virtual => $"{line.Name} is a virtual adapter. It usually runs over one of your other lines, so merging it may add no speed.",
        AdapterKind.Bluetooth => $"{line.Name} is a Bluetooth connection. These are slow, so merging it may add little.",
        _ => null,
    };
}
