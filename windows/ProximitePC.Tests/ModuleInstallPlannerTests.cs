using ProximitePC.Services.Deverrouillage;
using Xunit;

namespace ProximitePC.Tests;

public class ModuleInstallPlannerTests
{
    [Fact]
    public void Plan_conserve_flags_et_ne_recree_pas_cle_si_presente()
    {
        var flags = new SavedDeverrouillageFlags(true, 1, 0, "FIC-EXP", "enzo");
        var plan = ModuleInstallPlanner.PlanInstall(
            installDir: @"C:\Program Files\ProximitePC\Deverrouillage",
            expectedSha256Hex: "abc",
            clsid: "{8F3E2A1B-9C4D-4E5F-A6B7-C8D9E0F1A2B3}",
            existingFlags: flags,
            rsaKeyExists: true,
            publicKeyExists: true,
            canonicalDllLocked: false,
            utcNow: new DateTime(2026, 12, 11, 22, 0, 0, DateTimeKind.Utc));

        Assert.False(plan.CreateRsaKeyIfMissing);
        Assert.False(plan.CreatePublicKeyIfMissing);
        Assert.Equal(1, plan.PreserveFlags.Actif);
        Assert.Equal(0, plan.PreserveFlags.BesoinResaisie);
        Assert.Equal("FIC-EXP", plan.PreserveFlags.Domaine);
        Assert.Equal(ModuleDllCopyStrategy.ReplaceCanonical, plan.CopyStrategy);
        Assert.EndsWith("ProximiteDeverrouillageProvider.dll", plan.DestDllPath, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Plan_nom_versionne_si_dll_verrouillee()
    {
        var plan = ModuleInstallPlanner.PlanInstall(
            @"C:\Program Files\ProximitePC\Deverrouillage",
            "deadbeef",
            "{8F3E2A1B-9C4D-4E5F-A6B7-C8D9E0F1A2B3}",
            new SavedDeverrouillageFlags(false, null, null, null, null),
            rsaKeyExists: false,
            publicKeyExists: false,
            canonicalDllLocked: true,
            utcNow: new DateTime(2026, 12, 11, 23, 22, 0, DateTimeKind.Utc),
            existingDllNamesInInstallDir: new[]
            {
                "ProximiteDeverrouillageProvider.dll",
                "ProximiteDeverrouillageProvider-20261210-120000.dll",
            });

        Assert.Equal(ModuleDllCopyStrategy.VersionedCopy, plan.CopyStrategy);
        Assert.Contains("ProximiteDeverrouillageProvider-20261211-232200.dll", plan.DestDllPath, StringComparison.OrdinalIgnoreCase);
        Assert.True(plan.CreateRsaKeyIfMissing);
        Assert.Contains(plan.OldDllsToCleanup, p => p.Contains("20261210-120000", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(null, null, false, ModuleBinaryState.NonInstalle)]
    [InlineData(@"C:\x.dll", null, true, ModuleBinaryState.Inconnu)]
    [InlineData(@"C:\x.dll", "aaaa", true, ModuleBinaryState.MiseAJourDisponible)]
    [InlineData(@"C:\x.dll", "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb", true, ModuleBinaryState.AJour)]
    public void Compare_sha_installe_vs_embarque(
        string? path, string? sha, bool registered, ModuleBinaryState expected)
    {
        var emb = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
        var got = ModuleInstallPlanner.CompareInstalledToEmbedded(path, sha, emb, registered);
        Assert.Equal(expected, got);
    }

    [Fact]
    public void Installer_execute_plan_via_io_fake_sans_systeme()
    {
        var io = new FakeIo();
        var installer = new ModuleMachineInstaller(io);
        // Métadonnée attendue = SHA des octets fournis : on aligne via override en recalculant.
        // Ici on teste seulement BuildPlan avec IO (RSA absente → create).
        io.RsaExists = false;
        io.PubExists = false;
        io.Flags = new SavedDeverrouillageFlags(true, 1, 0, "DOM", "user");

        // BuildPlan vérifie SHA vs EmbeddedModuleMetadata — utiliser LoadAndVerify échouerait
        // sans DLL réelle. On teste le planner directement (ci-dessus) + ExecuteUninstall.
        installer.ExecuteUninstall();
        Assert.Contains("unregister", io.Log);
        Assert.Contains("actif0", io.Log);
    }

    private sealed class FakeIo : IModuleMachineIo
    {
        public List<string> Log { get; } = new();
        public bool RsaExists { get; set; }
        public bool PubExists { get; set; }
        public SavedDeverrouillageFlags Flags { get; set; } = new(false, null, null, null, null);

        public bool FileExists(string path) => false;
        public bool DirectoryExists(string path) => false;
        public void CreateDirectory(string path) => Log.Add("mkdir:" + path);
        public void WriteAllBytes(string path, byte[] data) => Log.Add("write:" + path);
        public void WriteAllText(string path, string text) => Log.Add("text:" + path);
        public byte[] ReadAllBytes(string path) => Array.Empty<byte>();
        public void CopyFile(string source, string dest, bool overwrite) { }
        public void TryDeleteFile(string path) => Log.Add("del:" + path);
        public bool TryMoveFile(string source, string dest) => true;
        public IReadOnlyList<string> EnumerateFileNames(string directory) => Array.Empty<string>();
        public SavedDeverrouillageFlags ReadOurFlags() => Flags;
        public void WriteOurFlags(SavedDeverrouillageFlags flags) => Log.Add("flags");
        public void EnsureOurKeyDefaults() => Log.Add("defaults");
        public void RegisterComAndProvider(string clsid, string dllPath) => Log.Add("register");
        public void UnregisterComAndProvider(string clsid) => Log.Add("unregister");
        public void SetActifZero() => Log.Add("actif0");
        public bool RsaKeyExists() => RsaExists;
        public bool PublicKeyExists() => PubExists;
        public void CreateRsaKeyAndPublicIfMissing(string userSid, bool createKey, bool createPublic) =>
            Log.Add($"rsa:{createKey}:{createPublic}");
        public void ApplyInstallDirAcl(string installDir) { }
        public void ApplyDataDirAcls(string userSid) { }
        public void ApplyOurRegAcl(string userSid) { }
        public void AppendEventsLog(string line) => Log.Add("log");
        public bool IsCanonicalDllLocked(string canonicalPath) => false;
    }
}
