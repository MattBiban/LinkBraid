using LinkBraid.Core.Adapters;

namespace LinkBraid.Tests;

public class AdapterClassifierTests
{
    // ifType, physical medium, device ID, description: values Windows reports for each kind of adapter.
    [Theory]
    [InlineData(6, 14, @"PCI\VEN_8086&DEV_125C", "Intel(R) Ethernet Controller I226-V", true, AdapterKind.Ethernet)]
    [InlineData(71, 9, @"PCI\VEN_14C3&DEV_7925", "MediaTek Wi-Fi 7 MT7925 Wireless LAN Card", true, AdapterKind.WiFi)]
    [InlineData(71, 9, @"USB\VID_0BDA&PID_8812\1", "Realtek 8812AU Wireless LAN 802.11ac USB NIC", true, AdapterKind.WiFi)]
    [InlineData(6, 0, @"USB\VID_04E8&PID_6863\1", "Remote NDIS based Internet Sharing Device", true, AdapterKind.Phone)]
    [InlineData(6, 0, @"USB\VID_18D1&PID_4EEB\1", "UsbNcm Host Device", true, AdapterKind.Phone)]
    [InlineData(6, 0, @"USB\VID_05AC&PID_12A8\1", "Apple Mobile Device Ethernet", true, AdapterKind.Phone)]
    [InlineData(6, 14, @"USB\VID_0BDA&PID_8153\1", "Realtek USB GbE Family Controller", true, AdapterKind.UsbEthernet)]
    [InlineData(243, 8, @"USB\VID_12D1&PID_15C1\1", "Generic Mobile Broadband Adapter", true, AdapterKind.Modem)]
    [InlineData(244, 8, @"PCI\VEN_8086&DEV_7560", "Intel(R) XMM 7560 LTE", true, AdapterKind.Modem)]
    [InlineData(6, 10, @"BTH\MS_BTHPAN\7&234a128&0&2", "Bluetooth Device (Personal Area Network)", false, AdapterKind.Bluetooth)]
    [InlineData(53, 0, @"SWD\WINTUN\{1}", "WireGuard Tunnel", false, AdapterKind.Vpn)]
    [InlineData(53, 0, @"ROOT\NET\0000", "TAP-Windows Adapter V9", false, AdapterKind.Vpn)]
    [InlineData(23, 0, null, "Work VPN", false, AdapterKind.Vpn)]
    [InlineData(6, 0, @"ROOT\VMS_MP\0000", "Hyper-V Virtual Ethernet Adapter", false, AdapterKind.Virtual)]
    [InlineData(71, 9, @"{5D624F94-8850-40C3-A3FA-A4FD2080BAF3}\VWIFIMP_WFD\1", "Microsoft Wi-Fi Direct Virtual Adapter", false, AdapterKind.Virtual)]
    [InlineData(131, 0, @"SWD\MSRRAS\MS_SSTPMINIPORT", "WAN Miniport (SSTP)", false, AdapterKind.BuiltIn)]
    [InlineData(131, 0, null, "Microsoft Teredo Tunneling Adapter", false, AdapterKind.BuiltIn)]
    [InlineData(6, 14, @"ROOT\KDNIC\0000", "Microsoft Kernel Debug Network Adapter", false, AdapterKind.BuiltIn)]
    public void Recognises_each_kind(int type, int medium, string? deviceId, string description, bool hardware, AdapterKind expected) =>
        Assert.Equal(expected, AdapterClassifier.Classify((uint)type, (uint)medium, deviceId, description, hardware));

    [Theory]
    [InlineData(1, 1, AdapterState.Connected)]
    [InlineData(2, 1, AdapterState.Disconnected)]
    [InlineData(2, 2, AdapterState.TurnedOff)]
    [InlineData(6, 2, AdapterState.NotPresent)]
    [InlineData(7, 1, AdapterState.Disconnected)]
    [InlineData(5, 1, AdapterState.Waiting)]
    public void State_matches_the_status_from_Get_NetAdapter(int operational, int admin, AdapterState expected) =>
        Assert.Equal(expected, AdapterClassifier.State((uint)operational, (uint)admin));

    [Theory]
    [InlineData(2, 2, 10, AdapterState.Failed)] // the driver could not start
    [InlineData(2, 2, 43, AdapterState.Failed)] // the driver reported a fault
    [InlineData(2, 2, 22, AdapterState.TurnedOff)] // turned off by the user
    [InlineData(6, 2, 45, AdapterState.NotPresent)] // unplugged
    [InlineData(1, 1, 10, AdapterState.Connected)] // it works, whatever the device list says
    public void A_driver_fault_is_not_mistaken_for_turned_off(int operational, int admin, int problem, AdapterState expected) =>
        Assert.Equal(expected, AdapterClassifier.State((uint)operational, (uint)admin, (uint)problem));
}
