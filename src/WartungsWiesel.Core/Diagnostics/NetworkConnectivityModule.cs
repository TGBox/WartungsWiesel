using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Win32;
using WartungsWiesel.Core.Configuration;
using WartungsWiesel.Core.Models;

namespace WartungsWiesel.Core.Diagnostics;

/// <summary>
/// Inspects active adapters, VPN/proxy configuration, DNS/TCP/TLS reachability, and runs an optional speed test.
/// </summary>
public sealed class NetworkConnectivityModule : IDiagnosticModule
{
    private static readonly string[] VpnMarkers =
        ["vpn", "wireguard", "openvpn", "cisco", "anyconnect", "fortinet", "forticlient", "pulse", "globalprotect", "tap-windows", "wintun", "tailscale", "zerotier"];

    public DiagnosticCategory Category => DiagnosticCategory.NetworkConnectivity;
    public bool HasOnDemandCheck => true;
    public string? OnDemandActionLabel => "Geschwindigkeitstest starten";

    public Task<ModuleScanResult> RunAsync(CancellationToken cancellationToken = default) =>
        ExecuteInternalAsync(runSpeedTest: false, cancellationToken);

    public Task<ModuleScanResult> RunOnDemandAsync(CancellationToken cancellationToken = default) =>
        ExecuteInternalAsync(runSpeedTest: true, cancellationToken);

    private async Task<ModuleScanResult> ExecuteInternalAsync(bool runSpeedTest, CancellationToken cancellationToken)
    {
        var sw = Stopwatch.StartNew();
        var items = new List<DiagnosticItem>
        {
            InspectAdaptersAndVpn(),
            InspectSystemProxy()
        };

        var endpointTasks = CompanyDiagnosticProfile.Endpoints
            .Select(ep => CheckEndpointAsync(ep, cancellationToken))
            .ToArray();

        var endpointResults = await Task.WhenAll(endpointTasks).ConfigureAwait(false);
        items.AddRange(endpointResults);

        if (runSpeedTest)
        {
            items.Add(await RunDownloadSpeedTestAsync(cancellationToken).ConfigureAwait(false));
        }
        else
        {
            items.Add(new DiagnosticItem
            {
                Id = "net-speedtest",
                Category = Category,
                Title = "Internet-Geschwindigkeitstest",
                Value = "Noch nicht ausgeführt (nur auf Klick)",
                Details = "Um Kundenbandbreite zu schonen, startet der Download-Test erst nach Klick auf „Geschwindigkeitstest starten“.",
                Severity = CheckSeverity.Pending
            });
        }

        sw.Stop();
        return new ModuleScanResult
        {
            Category = Category,
            DisplayName = Category.GetDisplayName(),
            Description = Category.GetDescription(),
            OverallSeverity = ModuleScanResult.ComputeOverallSeverity(items),
            Items = items,
            Duration = sw.Elapsed,
            CompletedAt = DateTimeOffset.Now,
            HasOnDemandCheck = HasOnDemandCheck,
            OnDemandActionLabel = OnDemandActionLabel
        };
    }

    private DiagnosticItem InspectAdaptersAndVpn()
    {
        try
        {
            var active = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up &&
                            n.NetworkInterfaceType != NetworkInterfaceType.Loopback &&
                            n.NetworkInterfaceType != NetworkInterfaceType.Tunnel)
                .ToList();

            var vpnAdapters = active
                .Where(n => VpnMarkers.Any(m =>
                    n.Description.Contains(m, StringComparison.OrdinalIgnoreCase) ||
                    n.Name.Contains(m, StringComparison.OrdinalIgnoreCase)))
                .Select(n => n.Name)
                .ToList();

            if (active.Count == 0)
            {
                return new DiagnosticItem
                {
                    Id = "net-adapters",
                    Category = Category,
                    Title = "Netzwerkadapter & VPN",
                    Value = "Keine aktive Netzwerkverbindung",
                    Details = "Kein aktiver LAN-, WLAN- oder VPN-Adapter gefunden.",
                    Recommendation = "Netzwerkkabel, WLAN-Verbindung oder Flugmodus prüfen.",
                    Severity = CheckSeverity.Critical,
                    JumpActionId = "network-connections"
                };
            }

            var summaries = active.Select(n =>
            {
                var props = n.GetIPProperties();
                var ipv4 = props.UnicastAddresses
                    .FirstOrDefault(a => a.Address.AddressFamily == AddressFamily.InterNetwork)?.Address.ToString() ?? "-";
                var dns = props.DnsAddresses
                    .Where(d => d.AddressFamily == AddressFamily.InterNetwork)
                    .Select(d => d.ToString())
                    .Take(2);
                return $"{n.Name} ({n.NetworkInterfaceType}, IP: {ipv4}, DNS: {string.Join("/", dns)})";
            });

            string vpnStatus = vpnAdapters.Count > 0
                ? $"VPN erkannt: {string.Join(", ", vpnAdapters)}"
                : "Kein aktiver VPN-Tunnel erkannt";

            return new DiagnosticItem
            {
                Id = "net-adapters",
                Category = Category,
                Title = "Netzwerkadapter & VPN",
                Value = $"{active.Count} aktive Verbindung(en)" + (vpnAdapters.Count > 0 ? " (inkl. VPN)" : string.Empty),
                Details = $"{vpnStatus} | {string.Join(" ; ", summaries)}",
                Severity = CheckSeverity.Ok,
                JumpActionId = "network-connections"
            };
        }
        catch (Exception ex)
        {
            return new DiagnosticItem
            {
                Id = "net-adapters",
                Category = Category,
                Title = "Netzwerkadapter & VPN",
                Value = "Auslesefehler",
                Details = ex.Message,
                Severity = CheckSeverity.Error,
                JumpActionId = "network-connections"
            };
        }
    }

    private DiagnosticItem InspectSystemProxy()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings");
            bool proxyEnable = key?.GetValue("ProxyEnable") is int p && p == 1;
            string? proxyServer = key?.GetValue("ProxyServer")?.ToString();
            string? autoConfigUrl = key?.GetValue("AutoConfigURL")?.ToString();

            if (!proxyEnable && string.IsNullOrWhiteSpace(autoConfigUrl))
            {
                return new DiagnosticItem
                {
                    Id = "net-proxy",
                    Category = Category,
                    Title = "System-Proxy-Konfiguration",
                    Value = "Direktverbindung (kein Proxy aktiv)",
                    Details = "Keine manuelle Proxy-Adresse oder PAC-URL hinterlegt.",
                    Severity = CheckSeverity.Ok,
                    JumpActionId = "proxy-settings"
                };
            }

            var parts = new List<string>();
            if (proxyEnable && !string.IsNullOrWhiteSpace(proxyServer))
                parts.Add($"ProxyServer: {proxyServer}");
            if (!string.IsNullOrWhiteSpace(autoConfigUrl))
                parts.Add($"AutoConfigURL: {autoConfigUrl}");

            return new DiagnosticItem
            {
                Id = "net-proxy",
                Category = Category,
                Title = "System-Proxy-Konfiguration",
                Value = "Proxy / PAC aktiv",
                Details = string.Join(" | ", parts),
                Recommendation = "Bei Verbindungs- oder Zertifikatsfehlern prüfen, ob der Firmen-Proxy Ziel-Server blockiert oder SSL-Inspection nutzt.",
                Severity = CheckSeverity.Info,
                JumpActionId = "proxy-settings"
            };
        }
        catch (Exception ex)
        {
            return new DiagnosticItem
            {
                Id = "net-proxy",
                Category = Category,
                Title = "System-Proxy-Konfiguration",
                Value = "Nicht lesbar",
                Details = ex.Message,
                Severity = CheckSeverity.Info,
                JumpActionId = "proxy-settings"
            };
        }
    }

    private async Task<DiagnosticItem> CheckEndpointAsync(EndpointCheckRule rule, CancellationToken cancellationToken)
    {
        var thresholds = CompanyDiagnosticProfile.Thresholds;
        var sw = Stopwatch.StartNew();

        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromSeconds(5));

            var dnsTask = Dns.GetHostAddressesAsync(rule.Host, cts.Token);
            var addresses = await dnsTask.ConfigureAwait(false);
            long dnsMs = sw.ElapsedMilliseconds;

            if (addresses.Length == 0)
            {
                return new DiagnosticItem
                {
                    Id = $"net-ep-{rule.Host}",
                    Category = Category,
                    Title = $"Ziel-Server: {rule.DisplayName}",
                    Value = "DNS-Auflösung fehlgeschlagen",
                    Details = $"{rule.Host}:{rule.Port} lieferte keine IP-Adresse.",
                    Recommendation = "DNS-Server und Internet-/VPN-Verbindung prüfen.",
                    Severity = CheckSeverity.Critical,
                    JumpActionId = "network-connections"
                };
            }

            using var tcpClient = new TcpClient();
            long tcpStart = sw.ElapsedMilliseconds;
            await tcpClient.ConnectAsync(addresses[0], rule.Port, cts.Token).ConfigureAwait(false);
            long tcpMs = sw.ElapsedMilliseconds - tcpStart;

            string tlsSummary = "Kein TLS geprüft";
            var severity = tcpMs >= thresholds.LatencyCriticalMs
                ? CheckSeverity.Critical
                : tcpMs >= thresholds.LatencyWarningMs
                    ? CheckSeverity.Warning
                    : CheckSeverity.Ok;
            string recommendation = severity >= CheckSeverity.Warning
                ? "Hohe Netzwerklatenz erkannt (z. B. langsames WLAN, VPN oder überlastete Leitung)."
                : string.Empty;

            if (rule.CheckTls)
            {
                using var sslStream = new SslStream(tcpClient.GetStream(), leaveInnerStreamOpen: false);
                await sslStream.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                {
                    TargetHost = rule.Host
                }, cts.Token).ConfigureAwait(false);

                if (sslStream.RemoteCertificate is { } remoteCert)
                {
                    using var cert2 = new X509Certificate2(remoteCert);
                    int daysLeft = (int)(cert2.NotAfter - DateTime.Now).TotalDays;
                    tlsSummary = $"TLS OK ({sslStream.SslProtocol}), Aussteller: {cert2.GetNameInfo(X509NameType.SimpleName, forIssuer: true)}, gültig noch {daysLeft} Tage";
                    if (daysLeft < 14 && severity < CheckSeverity.Warning)
                    {
                        severity = CheckSeverity.Warning;
                        recommendation = "Server-Zertifikat läuft bald ab.";
                    }
                }
            }

            return new DiagnosticItem
            {
                Id = $"net-ep-{rule.Host}",
                Category = Category,
                Title = $"Ziel-Server: {rule.DisplayName}",
                Value = $"Erreichbar (DNS {dnsMs} ms, TCP {tcpMs} ms)",
                Details = $"{rule.Host}:{rule.Port} ({addresses[0]}) | {tlsSummary}",
                Recommendation = recommendation,
                Severity = severity
            };
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new DiagnosticItem
            {
                Id = $"net-ep-{rule.Host}",
                Category = Category,
                Title = $"Ziel-Server: {rule.DisplayName}",
                Value = "Zeitüberschreitung (Timeout > 5 s)",
                Details = $"{rule.Host}:{rule.Port} antwortet nicht.",
                Recommendation = "Firewall, Proxy oder VPN prüfen.",
                Severity = CheckSeverity.Critical,
                JumpActionId = "network-connections"
            };
        }
        catch (Exception ex)
        {
            return new DiagnosticItem
            {
                Id = $"net-ep-{rule.Host}",
                Category = Category,
                Title = $"Ziel-Server: {rule.DisplayName}",
                Value = "Verbindungsfehler",
                Details = $"{rule.Host}:{rule.Port} – {ex.Message}",
                Recommendation = "Firewall, Proxy-Zertifikate (SSL-Inspection) oder DNS prüfen.",
                Severity = CheckSeverity.Critical,
                JumpActionId = "network-connections"
            };
        }
    }

    private async Task<DiagnosticItem> RunDownloadSpeedTestAsync(CancellationToken cancellationToken)
    {
        var thresholds = CompanyDiagnosticProfile.Thresholds;
        string url = CompanyDiagnosticProfile.SpeedTestUrl;

        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromSeconds(15));

            using var handler = new HttpClientHandler
            {
                UseProxy = true,
                DefaultProxyCredentials = CredentialCache.DefaultCredentials
            };
            using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) };

            var sw = Stopwatch.StartNew();
            using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            await using var stream = await response.Content.ReadAsStreamAsync(cts.Token).ConfigureAwait(false);
            var buffer = new byte[64 * 1024];
            long totalBytes = 0;
            int read;
            while ((read = await stream.ReadAsync(buffer, cts.Token).ConfigureAwait(false)) > 0)
            {
                totalBytes += read;
            }
            sw.Stop();

            double seconds = Math.Max(0.05, sw.Elapsed.TotalSeconds);
            double mbps = (totalBytes * 8.0) / (seconds * 1_000_000.0);
            double mbRead = totalBytes / (1024.0 * 1024.0);

            var severity = mbps < thresholds.DownloadSpeedCriticalMbps
                ? CheckSeverity.Critical
                : mbps < thresholds.DownloadSpeedWarningMbps
                    ? CheckSeverity.Warning
                    : CheckSeverity.Ok;

            return new DiagnosticItem
            {
                Id = "net-speedtest",
                Category = Category,
                Title = "Internet-Geschwindigkeitstest (Download)",
                Value = $"{mbps:F1} Mbit/s",
                Details = $"{mbRead:F1} MB in {seconds:F1} Sek. über {new Uri(url).Host} geladen.",
                Recommendation = severity >= CheckSeverity.Warning
                    ? "Niedrige Download-Bandbreite erkannt. WLAN-Signal, VPN-Auslastung oder parallele Downloads prüfen."
                    : string.Empty,
                Severity = severity
            };
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new DiagnosticItem
            {
                Id = "net-speedtest",
                Category = Category,
                Title = "Internet-Geschwindigkeitstest (Download)",
                Value = "Zeitüberschreitung (> 15 Sek.)",
                Details = "Download-Test konnte innerhalb von 15 Sekunden nicht abgeschlossen werden.",
                Recommendation = "Sehr langsame Verbindung oder blockierter Download durch Proxy/Firewall.",
                Severity = CheckSeverity.Warning
            };
        }
        catch (Exception ex)
        {
            return new DiagnosticItem
            {
                Id = "net-speedtest",
                Category = Category,
                Title = "Internet-Geschwindigkeitstest (Download)",
                Value = "Test fehlgeschlagen",
                Details = ex.Message,
                Recommendation = "Netzwerkverbindung oder Proxy/Firewall-Freigabe prüfen.",
                Severity = CheckSeverity.Warning
            };
        }
    }
}
