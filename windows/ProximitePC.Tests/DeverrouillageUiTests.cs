using System.Security;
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
        public int ExitCode { get; set; }

        public Task<ElevatedLaunchResult> LaunchElevatedAndWaitAsync(
            string fileName, string arguments, CancellationToken cancellationToken = default)
        {
            Calls++;
            LastFile = fileName;
            LastArgs = arguments;
            return Task.FromResult(new ElevatedLaunchResult(true, ExitCode, null));
        }
    }

    private sealed class FakeSealer : IPasswordConsentSealer
    {
        public string? LastSeenPlainHint { get; private set; }
        public List<string> Log { get; } = new();

        public PasswordSealResult SealWithConsent(SecureString password, bool consentGiven)
        {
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
        Assert.Equal("Non configuré", bare.ResumeText);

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
    public async Task Elevation_passe_par_abstraction_et_attend_sortie()
    {
        var elev = new FakeElevated { ExitCode = 0 };
        var result = await ModuleElevatedCli.LaunchSelfElevatedAndWaitAsync(
            ModuleMachineInstaller.InstallArg, "S-1-5-21-1", elev);
        Assert.True(result.Ok);
        Assert.Equal(0, result.ExitCode);
        Assert.Equal(1, elev.Calls);
        Assert.Contains(ModuleMachineInstaller.InstallArg, elev.LastArgs);
        Assert.Contains("--utilisateur-sid", elev.LastArgs);
        Assert.DoesNotContain("powershell", elev.LastFile ?? "", StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(".ps1", elev.LastArgs ?? "", StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(".cmd", elev.LastArgs ?? "", StringComparison.OrdinalIgnoreCase);
    }
}
