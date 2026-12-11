using System.Security;
using System.Text;
using System.Text.Json;
using ProximitePC.Engine;
using Xunit;

namespace ProximitePC.Tests;

public class AutoUpdaterTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "proximitepc-autoupdate-" + Guid.NewGuid().ToString("N"));
    private readonly FakeGateway _gateway = new();
    private readonly FakeHost _host;
    private readonly List<string> _notices = new();
    private readonly List<string> _logs = new();

    public AutoUpdaterTests()
    {
        Directory.CreateDirectory(_dir);
        _host = new FakeHost(_dir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { /* temp */ }
    }

    private AutoUpdater Create(ProximitySettings? settings = null, bool realMode = false)
    {
        _host.RealMode = realMode;
        return new AutoUpdater(
            _gateway,
            _host,
            settings ?? new ProximitySettings { AutoUpdate = true },
            msg => _notices.Add(msg),
            msg => _logs.Add(msg));
    }

    [Fact]
    public void Parse_release_detecte_assets_exe_sha_minisig()
    {
        var json = """
            {
              "tag_name": "v1.4.0",
              "html_url": "https://github.com/ekoenig10/proximite-pc/releases/tag/v1.4.0",
              "body": "notes",
              "assets": [
                { "name": "ProximitePC.exe", "browser_download_url": "https://github.com/ekoenig10/proximite-pc/releases/download/v1.4.0/ProximitePC.exe" },
                { "name": "ProximitePC.exe.sha256", "browser_download_url": "https://github.com/ekoenig10/proximite-pc/releases/download/v1.4.0/ProximitePC.exe.sha256" },
                { "name": "ProximitePC.exe.minisig", "browser_download_url": "https://github.com/ekoenig10/proximite-pc/releases/download/v1.4.0/ProximitePC.exe.minisig" }
              ]
            }
            """;
        using var doc = JsonDocument.Parse(json);
        var info = UpdateChecker.Parse(doc.RootElement, "1.3.3");
        Assert.True(info.Available);
        Assert.Equal("1.4.0", info.LatestVersion);
        Assert.EndsWith("ProximitePC.exe", info.DownloadUrl!);
        Assert.EndsWith(".sha256", info.ExpectedSha256!);
        Assert.EndsWith(".minisig", info.MinisigUrl!);
    }

    [Fact]
    public async Task Version_non_superieure_ignoree()
    {
        _gateway.CurrentVersionOverride = "1.4.0";
        _gateway.Info = new UpdateInfo(false, "1.4.0", "1.4.0", null, null, null);
        var r = await Create().CheckAndApplyAsync();
        Assert.Equal(AutoUpdateOutcome.UpToDate, r);
        Assert.False(_host.SwapCalled);
        Assert.Equal(0, _gateway.DownloadCount);
    }

    [Fact]
    public async Task Version_egale_ou_inferieure_jamais_appliquee()
    {
        _gateway.Info = new UpdateInfo(true, "1.4.0", "1.3.3",
            "https://github.com/x/y", "https://github.com/x/y/ProximitePC.exe", null,
            ExpectedSha256: "https://github.com/x/y/ProximitePC.exe.sha256",
            MinisigUrl: "https://github.com/x/y/ProximitePC.exe.minisig");
        // Available=true mais Latest < Current → garde stricte côté AutoUpdater
        _gateway.CurrentVersionOverride = "1.4.0";
        var r = await Create().CheckAndApplyAsync();
        Assert.Equal(AutoUpdateOutcome.UpToDate, r);
        Assert.False(_host.SwapCalled);
    }

    [Fact]
    public async Task Signature_invalide_rien_applique()
    {
        ArrangeNewer();
        _gateway.DownloadThrows = new SecurityException("Signature minisign invalide");
        var r = await Create().CheckAndApplyAsync();
        Assert.Equal(AutoUpdateOutcome.Failed, r);
        Assert.False(_host.SwapCalled);
        Assert.Contains(_notices, n => n.Contains("échec", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Sha_invalide_rien_applique()
    {
        ArrangeNewer();
        _gateway.DownloadThrows = new SecurityException("SHA-256 différent de celui annoncé.");
        var r = await Create().CheckAndApplyAsync();
        Assert.Equal(AutoUpdateOutcome.Failed, r);
        Assert.False(_host.SwapCalled);
        Assert.True(_gateway.DownloadedThenDeleted || !_host.SwapCalled);
    }

    [Fact]
    public async Task Hote_non_autorise_refuse()
    {
        _gateway.Info = new UpdateInfo(true, "1.3.3", "1.4.0",
            "https://evil.example/r", "https://evil.example/ProximitePC.exe", null,
            ExpectedSha256: "https://evil.example/x.sha256",
            MinisigUrl: "https://evil.example/x.minisig");
        var r = await Create().CheckAndApplyAsync();
        Assert.Equal(AutoUpdateOutcome.Failed, r);
        Assert.Equal(0, _gateway.DownloadCount);
        Assert.False(_host.SwapCalled);
    }

    [Fact]
    public async Task Rollback_si_pas_accuse()
    {
        ArrangeNewer();
        _host.AckAppears = false;
        var r = await Create().CheckAndApplyAsync();
        Assert.Equal(AutoUpdateOutcome.RolledBack, r);
        Assert.True(_host.SwapCalled);
        Assert.True(_host.RollbackCalled);
        Assert.True(_host.KilledNewPid);
        Assert.Contains(_notices, n => n.Contains("échec", StringComparison.OrdinalIgnoreCase));
        // anti-boucle : même version refusée ensuite
        var r2 = await Create().CheckAndApplyAsync();
        Assert.Equal(AutoUpdateOutcome.AlreadyAttempted, r2);
    }

    [Fact]
    public async Task Mode_reel_applique_automatiquement_aussi()
    {
        // Depuis 1.6.2 ModeReel est persisté + garde-fou SeenClose au redémarrage.
        ArrangeNewer();
        _host.AckAppears = true;
        var r = await Create(realMode: true).CheckAndApplyAsync();
        Assert.Equal(AutoUpdateOutcome.Applied, r);
        Assert.True(_host.SwapCalled);
        Assert.True(_host.ShutdownRequested);
        Assert.Contains(_notices, n => n.Contains("installée", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Simulation_applique_automatiquement()
    {
        ArrangeNewer();
        _host.AckAppears = true;
        var r = await Create(realMode: false).CheckAndApplyAsync();
        Assert.Equal(AutoUpdateOutcome.Applied, r);
        Assert.True(_host.SwapCalled);
        Assert.False(_host.RollbackCalled);
        Assert.Contains(_notices, n => n.Contains("installée", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void AutoUpdate_defaut_true_et_ancien_json_sans_cle()
    {
        Assert.True(new ProximitySettings().AutoUpdate);
        var path = Path.Combine(_dir, "ancien-reglages.json");
        // JSON 1.3.x sans AutoUpdate
        File.WriteAllText(path, """
            {
              "EntreeProche": -72,
              "SortieProche": -78,
              "Loin": -88,
              "ConfirmLoinSec": 4.5,
              "ConfirmTendanceSec": 3,
              "FenetreSec": 3,
              "PerduApresSec": 8,
              "PenteTendance": -1.5,
              "ApkUrl": "",
              "GraphAutoScale": true,
              "Theme": "Dark",
              "JournalLevel": "Detailed",
              "JournalLevelUserChosen": true,
              "GithubOwner": "",
              "GithubRepo": ""
            }
            """);
        var loaded = SettingsStore.Load(path);
        Assert.True(loaded.AutoUpdate);
    }

    [Fact]
    public void ModeReel_persiste_dans_reglages_defaut_true()
    {
        var path = Path.Combine(_dir, "avec-reel.json");
        var s = new ProximitySettings { AutoUpdate = false };
        Assert.True(s.ModeReel);
        SettingsStore.Save(s, path);
        var text = File.ReadAllText(path);
        Assert.Contains("ModeReel", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"RealMode\"", text, StringComparison.Ordinal);
        Assert.True(SettingsStore.Load(path).ModeReel);
        // Contrôleur runtime part en simulation jusqu'à SetRealMode (appliqué au boot UI).
        var c = new ActionController(new NoopSystem(), _ => { });
        Assert.False(c.RealMode);
    }

    [Fact]
    public async Task Anti_boucle_une_tentative_par_version_et_fenetre()
    {
        ArrangeNewer();
        _gateway.DownloadThrows = new SecurityException("boom");
        var u = Create();
        Assert.Equal(AutoUpdateOutcome.Failed, await u.CheckAndApplyAsync());
        Assert.Equal(1, _gateway.DownloadCount);
        Assert.Equal(AutoUpdateOutcome.AlreadyAttempted, await u.CheckAndApplyAsync());
        Assert.Equal(1, _gateway.DownloadCount);
    }

    [Fact]
    public async Task Echec_version_ne_bloque_pas_version_superieure()
    {
        ArrangeNewer(); // propose 1.4.0
        _gateway.DownloadThrows = new SecurityException("boom");
        Assert.Equal(AutoUpdateOutcome.Failed, await Create().CheckAndApplyAsync());

        _gateway.DownloadThrows = null;
        _gateway.Info = new UpdateInfo(true, "1.3.3", "1.5.0",
            "https://github.com/ekoenig10/proximite-pc/releases/tag/v1.5.0",
            "https://github.com/ekoenig10/proximite-pc/releases/download/v1.5.0/ProximitePC.exe",
            "notes",
            ExpectedSha256: "https://github.com/ekoenig10/proximite-pc/releases/download/v1.5.0/ProximitePC.exe.sha256",
            MinisigUrl: "https://github.com/ekoenig10/proximite-pc/releases/download/v1.5.0/ProximitePC.exe.minisig");
        _host.AckAppears = true;
        var r = await Create().CheckAndApplyAsync();
        Assert.Equal(AutoUpdateOutcome.Applied, r);
        Assert.True(_host.SwapCalled);
    }

    [Fact]
    public void WriteStartupAck_cree_fichier_avant_attente()
    {
        var ack = AutoUpdater.AckPathFor(_host.UpdateDirectory, 99);
        AutoUpdater.WriteStartupAck(_host.UpdateDirectory, 99);
        Assert.True(File.Exists(ack));
        Assert.Equal("ok", File.ReadAllText(ack));
    }

    [Fact]
    public async Task Dossier_exe_non_inscriptible_desactive()
    {
        ArrangeNewer();
        _host.ExeWritable = false;
        var r = await Create().CheckAndApplyAsync();
        Assert.Equal(AutoUpdateOutcome.NotWritable, r);
        Assert.Equal(0, _gateway.DownloadCount);
        Assert.Contains(_notices, n => n.Contains("désactiv", StringComparison.OrdinalIgnoreCase)
                                     || n.Contains("inscriptible", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task AutoUpdate_off_ne_fait_rien()
    {
        ArrangeNewer();
        var r = await Create(new ProximitySettings { AutoUpdate = false }).CheckAndApplyAsync();
        Assert.Equal(AutoUpdateOutcome.Disabled, r);
        Assert.Equal(0, _gateway.DownloadCount);
    }

    private void ArrangeNewer()
    {
        _gateway.Info = new UpdateInfo(true, "1.3.3", "1.4.0",
            "https://github.com/ekoenig10/proximite-pc/releases/tag/v1.4.0",
            "https://github.com/ekoenig10/proximite-pc/releases/download/v1.4.0/ProximitePC.exe",
            "notes",
            ExpectedSha256: "https://github.com/ekoenig10/proximite-pc/releases/download/v1.4.0/ProximitePC.exe.sha256",
            MinisigUrl: "https://github.com/ekoenig10/proximite-pc/releases/download/v1.4.0/ProximitePC.exe.minisig");
        _gateway.Sha256Text = "aabbccddeeff00112233445566778899aabbccddeeff00112233445566778899";
    }

    private sealed class NoopSystem : ISystemActions
    {
        public void LockWorkstation() { }
        public void WakeDisplay() { }
        public void SetScanPowerHold(bool hold) { }
    }

    private sealed class FakeGateway : IUpdateGateway
    {
        public UpdateInfo Info { get; set; } = new(false, "1.3.3", "1.3.3", null, null, null);
        public string? CurrentVersionOverride { get; set; }
        public Exception? DownloadThrows { get; set; }
        public int DownloadCount { get; private set; }
        public bool DownloadedThenDeleted { get; private set; }
        public string Sha256Text { get; set; } = new string('a', 64);

        public string CurrentVersion => CurrentVersionOverride ?? "1.3.3";

        public Task<UpdateInfo> CheckAsync(ProximitySettings? settings, CancellationToken ct) =>
            Task.FromResult(Info with { CurrentVersion = CurrentVersion });

        public Task DownloadAndVerifyAsync(
            string httpsUrl, string destPath, string? expectedSha256Hex, string minisigUrl,
            string expectedFileName, string expectedVersion, CancellationToken ct)
        {
            DownloadCount++;
            if (DownloadThrows is not null)
            {
                DownloadedThenDeleted = true;
                if (File.Exists(destPath)) File.Delete(destPath);
                throw DownloadThrows;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
            File.WriteAllBytes(destPath, Encoding.UTF8.GetBytes("fake-exe-" + expectedVersion));
            return Task.CompletedTask;
        }

        public Task<string> DownloadTextAsync(string httpsUrl, CancellationToken ct) =>
            Task.FromResult(Sha256Text);
    }

    private sealed class FakeHost : IUpdateHost
    {
        private readonly string _root;
        public FakeHost(string root)
        {
            _root = root;
            Directory.CreateDirectory(UpdateDirectory);
            File.WriteAllText(CurrentExePath, "old-exe");
        }

        public string CurrentExePath => Path.Combine(_root, "ProximitePC.exe");
        public string UpdateDirectory => Path.Combine(_root, "maj");
        public string StateDirectory => UpdateDirectory;
        public bool ExeWritable { get; set; } = true;
        public bool RealMode { get; set; }
        public int CurrentProcessId => 4242;
        public DateTime UtcNow { get; set; } = new(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);
        public bool AckAppears { get; set; } = true;
        public bool SwapCalled { get; private set; }
        public bool RollbackCalled { get; private set; }
        public bool KilledNewPid { get; private set; }
        public bool ShutdownRequested { get; private set; }
        public int LastLaunchedPid { get; private set; } = 9999;

        public bool CanWriteExeDirectory() => ExeWritable;

        public void ReplaceExeWithNew(string newExePath)
        {
            SwapCalled = true;
            var old = CurrentExePath + ".old";
            if (File.Exists(CurrentExePath))
                File.Move(CurrentExePath, old, overwrite: true);
            File.Move(newExePath, CurrentExePath, overwrite: true);
        }

        public void RestoreOldExe()
        {
            RollbackCalled = true;
            var old = CurrentExePath + ".old";
            if (File.Exists(CurrentExePath)) File.Delete(CurrentExePath);
            if (File.Exists(old)) File.Move(old, CurrentExePath, overwrite: true);
        }

        public int LaunchUpdatedExe(string arguments)
        {
            LastLaunchedPid = 9999;
            return LastLaunchedPid;
        }

        public void KillProcess(int pid)
        {
            if (pid == LastLaunchedPid) KilledNewPid = true;
        }

        public bool WaitForAck(string ackPath, TimeSpan timeout) => AckAppears;

        public void RequestShutdown() => ShutdownRequested = true;
    }
}
