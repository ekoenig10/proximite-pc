using System.IO;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;
using ProximitePC.Engine;
using ProximitePC.Services.Deverrouillage;
using Xunit;

namespace ProximitePC.Tests;

public class DeverrouillageUiTests
{
    private sealed class MemFiles : IFileSystemProbe
    {
        public HashSet<string> Files { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> Dirs { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, long> Lengths { get; } = new(StringComparer.OrdinalIgnoreCase);

        public bool FileExists(string path) => Files.Contains(path);
        public bool DirectoryExists(string path) => Dirs.Contains(path);
        public long? FileLength(string path) =>
            Lengths.TryGetValue(path, out var n) ? n : (Files.Contains(path) ? 128L : null);
    }

    private sealed class MemReg : IRegistryProbe
    {
        public HashSet<string> Keys { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, Dictionary<string, int>> Dwords { get; } = new(StringComparer.OrdinalIgnoreCase);
        public bool KeyExists(RegistryHive hive, string subKey) =>
            Keys.Contains(hive + "\\" + subKey);
        public bool TryGetDword(RegistryHive hive, string subKey, string name, out int value)
        {
            value = 0;
            if (!Dwords.TryGetValue(hive + "\\" + subKey, out var map)) return false;
            return map.TryGetValue(name, out value);
        }
        public bool TryGetString(RegistryHive hive, string subKey, string name, out string? value)
        {
            value = null;
            return false;
        }

        public RegistryWriteResult TryWriteValues(
            RegistryHive hive, string subKey,
            IReadOnlyList<RegistryValueWrite> values, bool createIfMissing) =>
            RegistryWriteResult.Success();
    }

    private sealed class FakeElevated : IElevatedProcessLauncher
    {
        public int Calls { get; private set; }
        public string? LastFile { get; private set; }
        public string? LastArgs { get; private set; }
        public bool TryLaunchElevated(string fileName, string arguments, out string? errorMessage)
        {
            Calls++;
            LastFile = fileName;
            LastArgs = arguments;
            errorMessage = null;
            return true;
        }
    }

    private sealed class FakeSealer : IPasswordConsentSealer
    {
        public string? LastSeenPlainHint { get; private set; }
        public List<string> Log { get; } = new();

        public PasswordSealResult SealWithConsent(SecureString password, bool consentGiven)
        {
            // Ne jamais matérialiser le mot de passe en clair dans un journal de test.
            LastSeenPlainHint = password.Length > 0 ? $"len={password.Length}" : "empty";
            Log.Add("seal");
            if (!consentGiven) return new PasswordSealResult(false, "consentement");
            return new PasswordSealResult(true, "ok");
        }

        public PasswordSealTestResult TestSealedArtifacts() =>
            new(true, "ok");

        public PasswordRevokeResult RevokeUserArtifacts() =>
            new(true, "ok", false);
    }

    [Fact]
    public void Detection_module_via_clsid_ou_dossier()
    {
        var files = new MemFiles();
        var reg = new MemReg();
        var svc = new DeverrouillageStatusService(files, reg);
        var s0 = svc.Evaluate(new ProximitySettings(), "RECHERCHE", null, false);
        Assert.False(s0.ModuleInstalled);

        reg.Keys.Add(RegistryHive.LocalMachine + "\\" + DeverrouillagePaths.CredentialProviderRegPath);
        var s1 = svc.Evaluate(new ProximitySettings(), "RECHERCHE", null, false);
        Assert.True(s1.ModuleInstalled);
        Assert.True(s1.ClsidPresent);

        reg.Keys.Clear();
        files.Dirs.Add(DeverrouillagePaths.InstallDir);
        var s2 = svc.Evaluate(new ProximitySettings(), "RECHERCHE", null, false);
        Assert.True(s2.ModuleInstalled);
        Assert.True(s2.InstallDirPresent);
    }

    [Fact]
    public void Pret_et_manquants_calcules()
    {
        var files = new MemFiles();
        var reg = new MemReg();
        reg.Keys.Add(RegistryHive.LocalMachine + "\\" + DeverrouillagePaths.CredentialProviderRegPath);
        files.Files.Add(DeverrouillagePaths.SealedPasswordPath);
        files.Lengths[DeverrouillagePaths.SealedPasswordPath] = 256;
        files.Files.Add(DeverrouillagePaths.PipeKeyUserPath);
        files.Files.Add(DeverrouillagePaths.PublicKeyPath);
        reg.Keys.Add(RegistryHive.CurrentUser + "\\" + DeverrouillageRegistry.SubKey);
        reg.Dwords[RegistryHive.CurrentUser + "\\" + DeverrouillageRegistry.SubKey] =
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["Actif"] = 1, ["BesoinResaisie"] = 0 };

        var settings = new ProximitySettings { DeverrouillageAutomatiqueExperimental = true };
        var svc = new DeverrouillageStatusService(files, reg);
        var notReady = svc.Evaluate(settings, "HÉSITANT", -70, phoneProcheAuthRecent: false);
        Assert.False(notReady.ReadyToUnlock);
        Assert.Contains(notReady.Missing, m => m.Contains("PROCHE", StringComparison.OrdinalIgnoreCase));
        Assert.Equal("Actif et prêt", notReady.ResumeText);

        var ready = svc.Evaluate(settings, "PROCHE", -65, phoneProcheAuthRecent: true);
        Assert.True(ready.ReadyToUnlock);
        Assert.True(ready.ConfiguredReady);
        Assert.Equal(DeverrouillageStatusKind.ActifEtPret, ready.StatusKind);
        Assert.Equal("Actif et prêt", ready.ResumeText);
    }

    [Fact]
    public void Boutons_desactives_selon_etat()
    {
        var files = new MemFiles();
        var reg = new MemReg();
        var svc = new DeverrouillageStatusService(files, reg);
        var bare = svc.Evaluate(new ProximitySettings(), "RECHERCHE", null, false);
        Assert.False(bare.CanSealPassword);
        Assert.False(bare.CanEnableOption);
        Assert.False(bare.CanRevoke);
        Assert.False(bare.CanUninstall);
        Assert.False(bare.CanTestSeal);

        reg.Keys.Add(RegistryHive.LocalMachine + "\\" + DeverrouillagePaths.CredentialProviderRegPath);
        files.Files.Add(DeverrouillagePaths.PublicKeyPath);
        var withMod = svc.Evaluate(new ProximitySettings(), "RECHERCHE", null, false);
        Assert.True(withMod.CanSealPassword);
        Assert.True(withMod.CanUninstall);
        Assert.False(withMod.CanEnableOption);

        files.Files.Add(DeverrouillagePaths.SealedPasswordPath);
        files.Lengths[DeverrouillagePaths.SealedPasswordPath] = 200;
        files.Files.Add(DeverrouillagePaths.PipeKeyUserPath);
        reg.Keys.Add(RegistryHive.CurrentUser + "\\" + DeverrouillageRegistry.SubKey);
        reg.Dwords[RegistryHive.CurrentUser + "\\" + DeverrouillageRegistry.SubKey] =
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["Actif"] = 1, ["BesoinResaisie"] = 0 };
        var full = svc.Evaluate(new ProximitySettings(), "RECHERCHE", null, false);
        Assert.True(full.CanEnableOption);
        Assert.True(full.CanRevoke);
        Assert.True(full.CanTestSeal);
        Assert.Equal(DeverrouillageStatusKind.Desactive, full.StatusKind);
    }

    [Fact]
    public void Faux_sealer_ne_journalise_pas_le_mot_de_passe()
    {
        var sealer = new FakeSealer();
        using var ss = new SecureString();
        foreach (var c in "SecretQueNeDoitPasApparaitre") ss.AppendChar(c);
        ss.MakeReadOnly();
        var r = sealer.SealWithConsent(ss, consentGiven: true);
        Assert.True(r.Ok);
        Assert.Equal("len=28", sealer.LastSeenPlainHint);
        Assert.DoesNotContain("SecretQueNeDoitPasApparaitre", string.Join('|', sealer.Log));
        Assert.DoesNotContain("SecretQueNeDoitPasApparaitre", r.Message);
    }

    [Fact]
    public void Verif_zip_refuse_signature_invalide()
    {
        var dir = Path.Combine(Path.GetTempPath(), "px-dev-zip-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var zip = Path.Combine(dir, DeverrouillagePaths.PackageFileName);
        try
        {
            File.WriteAllBytes(zip, Encoding.UTF8.GetBytes("faux-paquet"));
            var (seed, keyId, pk) = Minisign.GenerateKeyPair();
            var pubB64 = Convert.ToBase64String(
                new byte[] { (byte)'E', (byte)'d' }.Concat(keyId).Concat(pk).ToArray());
            var goodSig = Minisign.SignFile(zip, seed, keyId,
                DeverrouillagePaths.PackageFileName, "1.5.0");
            // Signature OK
            DeverrouillagePackageService.VerifyPackageZip(zip, goodSig, "1.5.0", null, pubB64);

            // Mauvaise version → refus
            Assert.Throws<SecurityException>(() =>
                DeverrouillagePackageService.VerifyPackageZip(zip, goodSig, "9.9.9", null, pubB64));

            // SHA faux → refus
            Assert.Throws<SecurityException>(() =>
                DeverrouillagePackageService.VerifyPackageZip(
                    zip, goodSig, "1.5.0",
                    "0000000000000000000000000000000000000000000000000000000000000000",
                    pubB64));
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* ignore */ }
        }
    }

    [Fact]
    public void ShellExecute_runas_passe_par_abstraction()
    {
        var files = new MemFiles();
        var elev = new FakeElevated();
        var pkg = new DeverrouillagePackageService(elev, files);
        var dir = Path.Combine(Path.GetTempPath(), "px-dev-pkg-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir, "scripts"));
        var ps1 = Path.Combine(dir, "scripts", "Installer-Deverrouillage.ps1");
        File.WriteAllText(ps1, "# test");
        files.Files.Add(ps1);

        Assert.True(pkg.TryLaunchInstall(dir, out _));
        Assert.Equal(1, elev.Calls);
        Assert.Equal("powershell.exe", elev.LastFile);
        Assert.Contains("Installer-Deverrouillage.ps1", elev.LastArgs);
        Assert.Contains("-ConfirmerExplicitement", elev.LastArgs);

        var un = Path.Combine(dir, "scripts", "Desinstaller-Deverrouillage.ps1");
        File.WriteAllText(un, "# test");
        files.Files.Add(un);
        Assert.True(pkg.TryLaunchUninstall(dir, out _));
        Assert.Equal(2, elev.Calls);
        Assert.Contains("Desinstaller-Deverrouillage.ps1", elev.LastArgs);
        Assert.Contains("-Oui", elev.LastArgs);

        try { Directory.Delete(dir, true); } catch { /* ignore */ }
    }

    [Fact]
    public void Manifeste_sha_local_refuse_fichier_altere()
    {
        var dir = Path.Combine(Path.GetTempPath(), "px-dev-man-" + Guid.NewGuid().ToString("N"));
        var bin = Path.Combine(dir, "bin");
        Directory.CreateDirectory(bin);
        var target = Path.Combine(bin, "dummy.bin");
        File.WriteAllBytes(target, new byte[] { 1, 2, 3 });
        using (var sha = SHA256.Create())
        {
            var hash = Convert.ToHexString(sha.ComputeHash(File.ReadAllBytes(target))).ToLowerInvariant();
            File.WriteAllText(target + ".sha256", hash);
        }
        DeverrouillagePackageService.VerifyExtractedPackageByManifest(dir);
        File.WriteAllBytes(target, new byte[] { 9, 9, 9 });
        Assert.Throws<SecurityException>(() =>
            DeverrouillagePackageService.VerifyExtractedPackageByManifest(dir));
        try { Directory.Delete(dir, true); } catch { /* ignore */ }
    }
}
