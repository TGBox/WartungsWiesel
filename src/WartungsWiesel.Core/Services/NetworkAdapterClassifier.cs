using System.Globalization;

namespace WartungsWiesel.Core.Services;

/// <summary>
/// Classifies Windows network adapters to filter out internal NDIS/WFP/QoS pseudo-interfaces
/// and separate physical, VPN, and virtual adapters.
/// </summary>
public static class NetworkAdapterClassifier
{
    private static readonly string[] FilterOrPseudoMarkers =
    [
        "LightWeight Filter",
        "QoS Packet Scheduler",
        "WFP ",
        "Virtual Switch Extension",
        "Virtual Filtering Platform",
        "NDIS ",
        "Kernel Debug",
        "WAN Miniport",
        "vSwitch (",
        "LAN-Verbindung*",
        "Local Area Connection*",
        "Microsoft Wi-Fi Direct",
        "Filter-0"
    ];

    private static readonly string[] VirtualAdapterMarkers =
    [
        "vEthernet",
        "Hyper-V",
        "WSL",
        "Docker",
        "VMware",
        "VirtualBox",
        "Host-Only",
        "Loopback",
        "Virtual Adapter"
    ];

    private static readonly string[] VpnMarkers =
    [
        "vpn",
        "wireguard",
        "openvpn",
        "cisco",
        "anyconnect",
        "fortinet",
        "forticlient",
        "pulse",
        "globalprotect",
        "tap-windows",
        "wintun",
        "tailscale",
        "zerotier"
    ];

    /// <summary>
    /// Returns true if the interface is a Windows filter/scheduler/pseudo-adapter rather than a usable network interface.
    /// </summary>
    public static bool IsFilterOrPseudoAdapter(string? name, string? description)
    {
        return ContainsAnyMarker(name, FilterOrPseudoMarkers) ||
               ContainsAnyMarker(description, FilterOrPseudoMarkers);
    }

    /// <summary>
    /// Returns true if the interface belongs to a hypervisor, container, or virtual network switch.
    /// </summary>
    public static bool IsVirtualAdapter(string? name, string? description)
    {
        return ContainsAnyMarker(name, VirtualAdapterMarkers) ||
               ContainsAnyMarker(description, VirtualAdapterMarkers);
    }

    /// <summary>
    /// Returns true if the interface appears to be a VPN tunnel adapter.
    /// </summary>
    public static bool IsVpnAdapter(string? name, string? description)
    {
        return ContainsAnyMarker(name, VpnMarkers) ||
               ContainsAnyMarker(description, VpnMarkers);
    }

    /// <summary>
    /// Formats link speed in German units (e.g. "1 Gbit/s", "100 Mbit/s", "2,5 Gbit/s") or empty string if invalid.
    /// </summary>
    public static string FormatLinkSpeed(long bitsPerSecond)
    {
        if (bitsPerSecond <= 0 || bitsPerSecond >= 1_000_000_000_000L)
            return string.Empty;

        var de = CultureInfo.GetCultureInfo("de-DE");

        if (bitsPerSecond >= 1_000_000_000L)
        {
            double gbps = bitsPerSecond / 1_000_000_000.0;
            return Math.Abs(gbps - Math.Round(gbps)) < 0.05
                ? $"{Math.Round(gbps):0} Gbit/s"
                : string.Format(de, "{0:0.#} Gbit/s", gbps);
        }

        if (bitsPerSecond >= 1_000_000L)
        {
            double mbps = bitsPerSecond / 1_000_000.0;
            return Math.Abs(mbps - Math.Round(mbps)) < 0.05
                ? $"{Math.Round(mbps):0} Mbit/s"
                : string.Format(de, "{0:0.#} Mbit/s", mbps);
        }

        double kbps = bitsPerSecond / 1_000.0;
        return string.Format(de, "{0:0} kbit/s", kbps);
    }

    private static bool ContainsAnyMarker(string? text, string[] markers)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;

        foreach (string marker in markers)
        {
            if (text.Contains(marker, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }
}
