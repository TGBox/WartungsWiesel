using WartungsWiesel.Core.Reporting;
using Xunit;

namespace WartungsWiesel.Tests;

public sealed class PrivacyRedactorTests
{
    [Fact]
    public void RedactText_MasksUserPathsUserNameMachineNameIpv4Ipv6AndEmail()
    {
        string input = @"Benutzer max.mustermann auf PC-BUERO-42 unter C:\Users\max.mustermann\AppData (IP: 192.168.178.44, Loopback: 127.0.0.1, v6: fe80::1ff:fe23:4567:890a, Mail: max@firma.de)";
        string redacted = PrivacyRedactor.RedactText(input, userName: "max.mustermann", machineName: "PC-BUERO-42");

        Assert.DoesNotContain("max.mustermann", redacted, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("PC-BUERO-42", redacted, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("192.168.178.44", redacted);
        Assert.DoesNotContain("fe80::1ff:fe23:4567:890a", redacted);
        Assert.DoesNotContain("max@firma.de", redacted);

        Assert.Contains("[BENUTZER]", redacted);
        Assert.Contains("[RECHNER]", redacted);
        Assert.Contains("[IPv4]", redacted);
        Assert.Contains("[IPv6]", redacted);
        Assert.Contains("[E-MAIL]", redacted);
        Assert.Contains("127.0.0.1", redacted);
    }
}
