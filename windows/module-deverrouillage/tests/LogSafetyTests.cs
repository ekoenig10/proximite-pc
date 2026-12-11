using Xunit;

namespace ProximiteDeverrouillage.Tests;

/// <summary>
/// Garde-fou : les messages diagnostiques du provider ne doivent jamais contenir de secrets.
/// Les motifs listés ici sont scannés aussi par le harnais C++ sur events.log.
/// </summary>
public class LogSafetyTests
{
    private static readonly string[] ForbiddenSubstrings =
    [
        "FAUX-SECRET-DE-TEST",
        "password=",
        "Password=",
        "sealed-password",
        "cle-pipe-system",
        "BEGIN PRIVATE",
        "NCRYPT_PIN",
    ];

    [Theory]
    [InlineData("2026-03-11T22:00:00Z INFO SetUsageScenario cpus=2")]
    [InlineData("2026-03-11T22:00:01Z INFO SetUserArray nb=1 sid=oui")]
    [InlineData("2026-03-11T22:00:02Z INFO GetCredentialCount dwCount=1 dwDefault=0 bAutoLogon=1")]
    [InlineData("2026-03-11T22:00:03Z INFO GetSerialization CPGSR=2 BuildKerb=ok LookupNegotiate=pkg0")]
    [InlineData("2026-03-11T22:00:04Z INFO ValidateUnlockToken motif=ok deltaMs=120")]
    [InlineData("2026-03-11T22:00:05Z WARN UnsealPasswordFromDisk echec etape=dpapi code=0x8009000b")]
    [InlineData("2026-03-11T22:00:06Z INFO ReportResult ntstatus=0xc000006d")]
    public void Messages_diagnostiques_sans_secret(string line)
    {
        foreach (var banned in ForbiddenSubstrings)
            Assert.DoesNotContain(banned, line, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Motifs_interdits_detectent_une_fuite()
    {
        const string leak = "INFO GetSerialization password=FAUX-SECRET-DE-TEST";
        Assert.Contains(ForbiddenSubstrings, b => leak.Contains(b, StringComparison.OrdinalIgnoreCase));
    }
}
