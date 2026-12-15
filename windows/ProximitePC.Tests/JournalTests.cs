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
            var j = new Journal(dir) { MinimumLevel = LogLevel.Detailed };
            string keyHex = Convert.ToHexString(TestKey).ToLowerInvariant();
            string hmacHex = Convert.ToHexString(PxkVerifier.ComputeTag(TestKey, 9999)).ToLowerInvariant();
            Assert.Equal(64, keyHex.Length);
            Assert.Equal(20, hmacHex.Length);

            j.Info("démarrage sans secret");
            j.Detailed(LogCategory.Ble, "annonce auth rssi=-62 compteur=9999 keyId=aabbccdd");
            // Tentative d'écriture de secrets : doit être omise / masquée
            j.Info("fuite clé " + keyHex);
            j.Detailed("fuite hmac " + hmacHex);
            j.Info("fuite qr PXK1:dGVzdA");
            j.Flush(TimeSpan.FromSeconds(2));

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
            j.Dispose();
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* temp */ }
        }
    }

    [Fact]
    public void Journal_aucune_ligne_ne_contient_la_cle_de_test()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pxk-journal-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string keyHex = Convert.ToHexString(TestKey).ToLowerInvariant();
            var anon = new DeviceAnon();
            ulong fakeAddr = 0xAABBCCDDEEFFul;
            using var j = new Journal(dir) { MinimumLevel = LogLevel.Detailed };
            j.Info(LogCategory.Sys, "démarrage clé présente");
            j.Detailed(LogCategory.Ble,
                $"t_ms=1000 rssi=-55 bt={anon.Hash(fakeAddr)} compteur=42 keyId=aabbccdd auth=ok doublon=non");
            j.Detailed(LogCategory.Ui, "appairage : clé présente keyId=aabbccdd");
            // Injection volontaire — doit être masquée
            j.Info("ne jamais logger " + keyHex);
            j.Flush(TimeSpan.FromSeconds(2));

            foreach (var f in j.EnumerateLogFilesNewestFirst())
            {
                foreach (var line in File.ReadAllLines(f, Encoding.UTF8))
                {
                    Assert.DoesNotContain(keyHex, line, StringComparison.OrdinalIgnoreCase);
                    Assert.False(DeviceAnon.LooksLikeRawAddress(line, fakeAddr));
                }
            }
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* temp */ }
        }
    }

    [Fact]
    public void DeviceAnon_stable_par_execution_jamais_adresse_brute()
    {
        var a = new DeviceAnon();
        ulong addr = 0x112233445566ul;
        string h1 = a.Hash(addr);
        string h2 = a.Hash(addr);
        Assert.Equal(h1, h2);
        Assert.Equal(8, h1.Length);
        Assert.DoesNotContain(addr.ToString(), h1);
        // Autre instance (autre sel) → autre hash
        var b = new DeviceAnon();
        Assert.NotEqual(a.Hash(addr), b.Hash(addr));
    }

    [Fact]
    public void Rotation_et_export_csv()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pxk-journal-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            using var j = new Journal(dir);
            j.Info("ligne-a");
            j.Info(LogCategory.Ble, "ligne-b");
            j.Flush(TimeSpan.FromSeconds(2));
            var csv = j.ExportCsv(Path.Combine(dir, "out.csv"));
            var body = File.ReadAllText(csv);
            Assert.Contains("horodatage;niveau;categorie;message", body);
            Assert.Contains("ligne-a", body);
            Assert.Contains("ligne-b", body);
            Assert.Equal(Journal.MaxFileBytes, 2_000_000);
            Assert.Equal(30, Journal.MaxFiles);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* temp */ }
        }
    }

    [Fact]
    public void ExportGraphCsv_aligne_points_graphe()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pxk-graph-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var raw = new[]
            {
                new RssiPoint(1.0, -60, false),
                new RssiPoint(1.2, -90, true),
                new RssiPoint(1.4, -62, false),
            };
            var hist = new[]
            {
                new EstimatePoint(1.0, -60, -65),
                new EstimatePoint(1.4, -61, -66),
            };
            var path = Path.Combine(dir, "g.csv");
            Journal.ExportGraphCsv(path, 2.0, raw, hist, Decision.Proche);
            var body = File.ReadAllText(path);
            Assert.Contains("t_mono;rssi_brut;outlier;rssi_filtre_haut;rssi_filtre_bas;decision", body);
            Assert.Contains("-60.00", body);
            Assert.Contains("Proche", body);
            Assert.Contains("1", body); // outlier flag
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

    [Fact]
    public void Defaut_niveau_detaille()
    {
        Assert.Equal(LogLevel.Detailed, new ProximitySettings().JournalLevel);
        Assert.Equal((int)LogLevel.Detailed, (int)LogLevel.Debug);
    }

    [Fact]
    public void Migration_Info_vers_Detaille_si_non_choisi()
    {
        var s = new ProximitySettings { JournalLevel = LogLevel.Info, JournalLevelUserChosen = false };
        Assert.True(SettingsStore.MigrateJournalLevelDefault(s));
        Assert.Equal(LogLevel.Detailed, s.JournalLevel);

        var kept = new ProximitySettings { JournalLevel = LogLevel.Info, JournalLevelUserChosen = true };
        Assert.False(SettingsStore.MigrateJournalLevelDefault(kept));
        Assert.Equal(LogLevel.Info, kept.JournalLevel);
    }
}
