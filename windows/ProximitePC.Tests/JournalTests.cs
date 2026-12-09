using System.Text;
using ProximitePC.Engine;
using Xunit;

namespace ProximitePC.Tests;

public class JournalTests
{
    private static readonly byte[] TestKey = Enumerable.Range(0, 32).Select(i => (byte)(i * 7)).ToArray();

    [Fact]
    public void Journal_ne_contient_ni_cle_ni_hmac_complet()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pxk-journal-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var j = new Journal(dir) { MinimumLevel = LogLevel.Debug };
            string keyHex = Convert.ToHexString(TestKey).ToLowerInvariant();
            string hmacHex = Convert.ToHexString(PxkVerifier.ComputeTag(TestKey, 9999)).ToLowerInvariant();
            Assert.Equal(64, keyHex.Length);
            Assert.Equal(20, hmacHex.Length);

            j.Info("démarrage sans secret");
            j.Debug("annonce auth rssi=-62 compteur=9999 keyId=aabbccdd");
            // Tentative d'écriture de secrets : doit être omise / masquée
            j.Info("fuite clé " + keyHex);
            j.Debug("fuite hmac " + hmacHex);
            j.Info("fuite qr PXK1:dGVzdA");

            var all = new StringBuilder();
            foreach (var f in j.EnumerateLogFilesNewestFirst())
                all.Append(File.ReadAllText(f, Encoding.UTF8));
            string text = all.ToString();

            Assert.DoesNotContain(keyHex, text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(hmacHex, text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("PXK1:", text, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("démarrage sans secret", text);
            Assert.Contains("keyId=aabbccdd", text);
            Assert.Contains("omis", text);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* temp */ }
        }
    }

    [Fact]
    public void Rotation_et_export_csv()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pxk-journal-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var j = new Journal(dir);
            j.Info("ligne-a");
            j.Info("ligne-b");
            var csv = j.ExportCsv(Path.Combine(dir, "out.csv"));
            var body = File.ReadAllText(csv);
            Assert.Contains("horodatage;niveau;message", body);
            Assert.Contains("ligne-a", body);
            Assert.Contains("ligne-b", body);
            Assert.Equal(Journal.MaxFileBytes, 2_000_000);
            Assert.Equal(5, Journal.MaxFiles);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* temp */ }
        }
    }

    [Fact]
    public void LooksLikeSecret_detecte_hex_long_et_qr()
    {
        Assert.True(Journal.LooksLikeSecret("PXK1:abc"));
        Assert.True(Journal.LooksLikeSecret(new string('a', 20)));
        Assert.False(Journal.LooksLikeSecret("keyId=aabbccdd compteur=12"));
    }
}
