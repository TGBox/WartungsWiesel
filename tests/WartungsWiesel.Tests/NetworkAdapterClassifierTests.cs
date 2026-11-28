using WartungsWiesel.Core.Services;
using Xunit;

namespace WartungsWiesel.Tests;

public sealed class NetworkAdapterClassifierTests
{
    [Theory]
    [InlineData("Ethernet-WFP Native MAC Layer LightWeight Filter-0000", "WFP Native MAC Layer LightWeight Filter", true)]
    [InlineData("Ethernet-Realtek NDIS LightWeight Filter (NDIS 6.40)-0000", "Realtek NDIS LightWeight Filter", true)]
    [InlineData("Ethernet-QoS Packet Scheduler-0000", "QoS Packet Scheduler", true)]
    [InlineData("vSwitch (Default Switch)-Hyper-V Virtual Switch Extension Filter-0000", "Hyper-V Virtual Switch Extension Filter", true)]
    [InlineData("vSwitch (WSL (Hyper-V firewall))-Virtual Filtering Platform VMSwitch Extension-0000", "VFP Extension", true)]
    [InlineData("LAN-Verbindung* 8", "Microsoft Wi-Fi Direct Virtual Adapter", true)]
    [InlineData("Ethernet", "Realtek PCIe GbE Family Controller", false)]
    [InlineData("WLAN", "Intel(R) Wi-Fi 6 AX201 160MHz", false)]
    [InlineData("WireGuard Tunnel", "WireGuard Tunnel", false)]
    public void IsFilterOrPseudoAdapter_FiltersInternalWindowsPseudoInterfaces(string name, string description, bool expectedFiltered)
    {
        Assert.Equal(expectedFiltered, NetworkAdapterClassifier.IsFilterOrPseudoAdapter(name, description));
    }

    [Theory]
    [InlineData("vEthernet (Default Switch)", "Hyper-V Virtual Ethernet Adapter", true)]
    [InlineData("vEthernet (WSL (Hyper-V firewall))", "Hyper-V Virtual Ethernet Adapter", true)]
    [InlineData("VMware Network Adapter VMnet8", "VMware Virtual Ethernet Adapter", true)]
    [InlineData("Ethernet", "Realtek PCIe GbE Family Controller", false)]
    public void IsVirtualAdapter_IdentifiesHypervisorAdapters(string name, string description, bool expectedVirtual)
    {
        Assert.Equal(expectedVirtual, NetworkAdapterClassifier.IsVirtualAdapter(name, description));
    }

    [Theory]
    [InlineData("Firmen-VPN", "Cisco AnyConnect Secure Mobility Client Virtual Miniport Adapter", true)]
    [InlineData("wg0", "WireGuard Tunnel", true)]
    [InlineData("Tailscale", "Tailscale Tunnel", true)]
    [InlineData("Ethernet", "Intel(R) Ethernet Connection", false)]
    public void IsVpnAdapter_IdentifiesVpnTunnels(string name, string description, bool expectedVpn)
    {
        Assert.Equal(expectedVpn, NetworkAdapterClassifier.IsVpnAdapter(name, description));
    }

    [Theory]
    [InlineData(1_000_000_000L, "1 Gbit/s")]
    [InlineData(2_500_000_000L, "2,5 Gbit/s")]
    [InlineData(100_000_000L, "100 Mbit/s")]
    [InlineData(0L, "")]
    [InlineData(-1L, "")]
    [InlineData(1_000_000_000_000L, "")]
    public void FormatLinkSpeed_FormatsGermanUnitsCorrectly(long bps, string expected)
    {
        Assert.Equal(expected, NetworkAdapterClassifier.FormatLinkSpeed(bps));
    }
}
