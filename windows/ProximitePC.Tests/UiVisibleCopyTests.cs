using ProximitePC.Engine;
using ProximitePC.Services;
using ProximitePC.Services.Deverrouillage;
using ProximitePC.ViewModels;
using Xunit;

namespace ProximitePC.Tests;

public class UiVisibleCopyTests
{
    private static readonly string[] Interdits =
    {
        "HKCU", "pipe", "sceller", "scellé", "scelle", "expérimental", "experimental", "p75",
        "UAC", "TPM", "credential", "module",
    };

    [Fact]
    public void Libelles_visibles_sans_jargon_technique()
    {
        foreach (var label in UiVisibleCopy.AllUserFacingLabels())
        {
            foreach (var bad in Interdits)
            {
                Assert.DoesNotContain(bad, label, StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    [Fact]
    public void Mapping_etat_principal_francais_courant()
    {
        var settings = new ProximitySettings();
        var verifier = new PxkVerifier(null);
        var ctrl = new ActionController(new NoopSystem(), _ => { });
        var ctx = new ProximityDisplayContext(settings, true, "ok", verifier, ctrl, 1, 10, true);

        var proche = ProximityDisplayMapper.Map(
            new EngineSnapshot(10, ProximityState.Proche, Decision.Proche, -60, -65, 0, -60, 0.2, 5, 1, -70, -50, -60, 2, 10, 10, false, 0, 5, false),
            ctx);
        Assert.Equal("Proche", proche.StateText);
        Assert.DoesNotContain("LOIN sans action", proche.DetailText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("verrouillage toutes les", proche.DetailText, StringComparison.OrdinalIgnoreCase);

        var loin = ProximityDisplayMapper.Map(
            new EngineSnapshot(10, ProximityState.Loin, Decision.Loin, -95, -95, -2, -95, 0.2, 5, 1, -100, -90, -95, 2, 10, 10, true, 5, 5, false, 0, "LOIN"),
            ctx);
        Assert.Equal("Loin", loin.StateText);

        var perdu = ProximityDisplayMapper.Map(
            new EngineSnapshot(10, ProximityState.Perdu, Decision.Loin, null, null, null, null, 9, 0, 0, null, null, null, null, 0, 10, false, 0, 5, false, 0, "silence"),
            ctx);
        Assert.Equal("Téléphone non détecté", perdu.StateText);
    }

    [Fact]
    public void Ligne_version_simple_sans_slug_github()
    {
        var panel = UpdateUiService.BuildPanel(new ProximitySettings { AutoUpdate = true, GithubOwner = "ekoenig10" },
            lastCheckUtc: DateTime.UtcNow, pendingReadyVersion: null);
        Assert.StartsWith("Version ", panel.VersionText);
        Assert.DoesNotContain("ekoenig10", panel.VersionText);
        Assert.DoesNotContain("auto on", panel.VersionText);
        Assert.DoesNotContain("vérif.", panel.VersionText);
    }

    [Fact]
    public void Statut_deverrouillage_HKLM_prioritaire_cas_reel()
    {
        // Cas réel 11/12 : HKLM Actif=0 BesoinResaisie=1, HKCU Actif=1 BesoinResaisie=0
        // + fichiers OK → l'UI disait « Prêt » à tort.
        var files = new MemFiles();
        var reg = new MemReg();
        reg.Keys.Add(Microsoft.Win32.RegistryHive.LocalMachine + "\\" + DeverrouillagePaths.CredentialProviderRegPath);
        reg.Keys.Add(Microsoft.Win32.RegistryHive.LocalMachine + "\\" + DeverrouillageRegistry.SubKey);
        reg.Keys.Add(Microsoft.Win32.RegistryHive.CurrentUser + "\\" + DeverrouillageRegistry.SubKey);
        reg.Dwords[Microsoft.Win32.RegistryHive.LocalMachine + "\\" + DeverrouillageRegistry.SubKey] =
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["Actif"] = 0, ["BesoinResaisie"] = 1 };
        reg.Dwords[Microsoft.Win32.RegistryHive.CurrentUser + "\\" + DeverrouillageRegistry.SubKey] =
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["Actif"] = 1, ["BesoinResaisie"] = 0 };
        files.Files.Add(DeverrouillagePaths.SealedPasswordPath);
        files.Lengths[DeverrouillagePaths.SealedPasswordPath] = 256;
        files.Files.Add(DeverrouillagePaths.PipeKeyUserPath);
        files.Files.Add(DeverrouillagePaths.PublicKeyPath);

        var settings = new ProximitySettings { DeverrouillageAutomatiqueExperimental = true };
        var svc = new DeverrouillageStatusService(files, reg);
        var ui = svc.Evaluate(settings, "PROCHE", -57, phoneProcheAuthRecent: true);
        Assert.Equal(DeverrouillageStatusKind.MotDePasseAEnregistrer, ui.StatusKind);
        Assert.Equal("Mot de passe à enregistrer", ui.ResumeText);
        Assert.False(ui.ConfiguredReady);
    }

    [Fact]
    public void Statut_OK_quand_HKLM_Actif_et_fichiers_presents()
    {
        var files = new MemFiles();
        var reg = new MemReg();
        reg.Keys.Add(Microsoft.Win32.RegistryHive.LocalMachine + "\\" + DeverrouillagePaths.CredentialProviderRegPath);
        reg.Keys.Add(Microsoft.Win32.RegistryHive.LocalMachine + "\\" + DeverrouillageRegistry.SubKey);
        reg.Dwords[Microsoft.Win32.RegistryHive.LocalMachine + "\\" + DeverrouillageRegistry.SubKey] =
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["Actif"] = 1, ["BesoinResaisie"] = 0 };
        files.Files.Add(DeverrouillagePaths.SealedPasswordPath);
        files.Lengths[DeverrouillagePaths.SealedPasswordPath] = 256;
        files.Files.Add(DeverrouillagePaths.PipeKeyUserPath);
        files.Files.Add(DeverrouillagePaths.PublicKeyPath);

        var settings = new ProximitySettings { DeverrouillageAutomatiqueExperimental = true };
        var svc = new DeverrouillageStatusService(files, reg);
        var ui = svc.Evaluate(settings, "PROCHE", -57, phoneProcheAuthRecent: true);
        Assert.Equal(DeverrouillageStatusKind.ActifEtPret, ui.StatusKind);
        Assert.Equal("Actif et prêt", ui.ResumeText);
        Assert.True(ui.ConfiguredReady);
    }

    private sealed class NoopSystem : ISystemActions
    {
        public void LockWorkstation() { }
        public void WakeDisplay() { }
        public void DismissLockCurtain() { }
        public void SetScanPowerHold(bool hold) { }
    }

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
        public bool KeyExists(Microsoft.Win32.RegistryHive hive, string subKey) =>
            Keys.Contains(hive + "\\" + subKey);
        public bool TryGetDword(Microsoft.Win32.RegistryHive hive, string subKey, string name, out int value)
        {
            value = 0;
            if (!Dwords.TryGetValue(hive + "\\" + subKey, out var map)) return false;
            return map.TryGetValue(name, out value);
        }
        public bool TryGetString(Microsoft.Win32.RegistryHive hive, string subKey, string name, out string? value)
        {
            value = null;
            return false;
        }

        public RegistryWriteResult TryWriteValues(
            Microsoft.Win32.RegistryHive hive, string subKey,
            IReadOnlyList<RegistryValueWrite> values, bool createIfMissing) =>
            RegistryWriteResult.Success();
    }
}
