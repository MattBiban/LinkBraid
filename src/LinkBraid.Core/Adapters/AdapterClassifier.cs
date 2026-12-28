namespace LinkBraid.Core.Adapters;

/// <summary>Works out what an adapter is from the values Windows reports.</summary>
public static class AdapterClassifier
{
    private const uint TypePpp = 23, TypeWiFi = 71, TypeTunnel = 131, TypeMobileGsm = 243, TypeMobileCdma = 244, TypeEthernet = 6;
    private const uint MediumMobile = 8, MediumWiFi = 9, MediumBluetooth = 10;

    private static readonly string[] BuiltInNames = ["WAN Miniport", "Kernel Debug", "Teredo", "6to4", "IP-HTTPS", "ISATAP"];

    private static readonly string[] VpnNames =
    [
        "VPN", "WireGuard", "Wintun", "TAP-", "Tailscale", "ZeroTier", "NordLynx", "AnyConnect", "PANGP", "Fortinet", "Juniper", "Check Point", "WARP",
    ];

    private static readonly string[] PhoneNames = ["Remote NDIS", "RNDIS", "UsbNcm", "Apple Mobile Device"];
    private static readonly string[] VirtualNames = ["Virtual", "Hyper-V", "VMware", "VirtualBox"];

    public static bool IsUsb(string? deviceId) => StartsWith(deviceId, @"USB\");

    public static AdapterKind Classify(uint interfaceType, uint physicalMedium, string? deviceId, string description, bool isHardware)
    {
        if (ContainsAny(description, BuiltInNames)) return AdapterKind.BuiltIn;
        if (physicalMedium == MediumBluetooth || StartsWith(deviceId, @"BTH\")) return AdapterKind.Bluetooth;
        if (interfaceType is TypeMobileGsm or TypeMobileCdma || physicalMedium == MediumMobile) return AdapterKind.Modem;

        var isWiFi = interfaceType == TypeWiFi || physicalMedium == MediumWiFi;
        if (IsUsb(deviceId))
        {
            if (isWiFi) return AdapterKind.WiFi;
            return ContainsAny(description, PhoneNames) ? AdapterKind.Phone : AdapterKind.UsbEthernet;
        }

        if (interfaceType is TypePpp or TypeTunnel || ContainsAny(description, VpnNames)) return AdapterKind.Vpn;
        if (!isHardware || ContainsAny(description, VirtualNames)) return AdapterKind.Virtual;
        if (isWiFi) return AdapterKind.WiFi;
        return interfaceType == TypeEthernet ? AdapterKind.Ethernet : AdapterKind.Virtual;
    }

    /// <summary>Follows the same rules as the Status column of Get-NetAdapter.</summary>
    /// <param name="problem">The problem code from Device Manager. 0 when there is none.</param>
    public static AdapterState State(uint operational, uint admin, uint problem = 0) => operational switch
    {
        1 => AdapterState.Connected,
        2 when admin == 2 && problem is not (0 or TurnedOffByUser) => AdapterState.Failed,
        2 when admin == 2 => AdapterState.TurnedOff,
        2 or 7 => AdapterState.Disconnected,
        6 => AdapterState.NotPresent,
        _ => AdapterState.Waiting,
    };

    private const uint TurnedOffByUser = 22;

    private static bool StartsWith(string? text, string start) => text?.StartsWith(start, StringComparison.OrdinalIgnoreCase) == true;

    private static bool ContainsAny(string text, string[] parts) => parts.Any(p => text.Contains(p, StringComparison.OrdinalIgnoreCase));
}
