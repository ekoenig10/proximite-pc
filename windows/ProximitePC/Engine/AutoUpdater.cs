using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ProximitePC.Engine;

public enum AutoUpdateOutcome
{
    None,
    UpToDate,
    DownloadedReady,
    Applied,
    RolledBack,
    Failed,
    Disabled,
    NotWritable,
    AlreadyAttempted,
}

/// <summary>Port réseau / vérification (injectable pour tests — aucun vrai téléchargement en tests).</summary>
public interface IUpdateGateway
{
    string CurrentVersion { get; }
    Task<UpdateInfo> CheckAsync(ProximitySettings? settings, CancellationToken ct);
    Task DownloadAndVerifyAsync(
        string httpsUrl,
        string destPath,
        string? expectedSha256Hex,
        string minisigUrl,
        string expectedFileName,
        string expectedVersion,
        CancellationToken ct);
    Task<string> DownloadTextAsync(string httpsUrl, CancellationToken ct);
}

/// <summary>Opérations fichier / processus pour le remplacement d'exe (injectable).</summary>
public interface IUpdateHost
{
    string CurrentExePath { get; }
    string UpdateDirectory { get; }
    string StateDirectory { get; }
    bool RealMode { get; }
    int CurrentProcessId { get; }
    DateTime UtcNow { get; }
    bool CanWriteExeDirectory();
    void ReplaceExeWithNew(string newExePath);
    void RestoreOldExe();
    int LaunchUpdatedExe(string arguments);
    void KillProcess(int pid);
    bool WaitForAck(string ackPath, TimeSpan timeout);
    void RequestShutdown();
}

/// <summary>
/// Mise à jour automatique de l'exe : check périodique, téléchargement signé, swap + rollback.
/// Aucun réseau ni processus réel dans les tests (dépendances injectées).
/// </summary>
public sealed class AutoUpdater
{
    public static readonly TimeSpan StartupDelay = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan Interval = TimeSpan.FromHours(6);
    public static readonly TimeSpan AckTimeout = TimeSpan.FromSeconds(30);
    public const string AckArgument = "--apres-maj";
    public const string ExeFileName = "ProximitePC.exe";

    private readonly IUpdateGateway _gateway;
    private readonly IUpdateHost _host;
    private ProximitySettings _settings;
    private readonly Action<string> _notify;
    private readonly Action<string> _log;
    private readonly UpdateAttemptStore _store;
    private bool _notifiedUnwritable;

    public AutoUpdater(
        IUpdateGateway gateway,
        IUpdateHost host,
        ProximitySettings settings,
        Action<string> notify,
        Action<string> log)
    {
        _gateway = gateway;
        _host = host;
        _settings = settings;
        _notify = notify;
        _log = log;
        _store = new UpdateAttemptStore(host.StateDirectory);
    }

    public void UpdateSettings(ProximitySettings settings) => _settings = settings;

    public string? PendingReadyVersion => _store.Load().PendingReadyVersion;

    public async Task<AutoUpdateOutcome> CheckAndApplyAsync(CancellationToken ct = default)
    {
        if (!_settings.AutoUpdate)
            return AutoUpdateOutcome.Disabled;

        if (!_host.CanWriteExeDirectory())
        {
            if (!_notifiedUnwritable)
            {
                _notifiedUnwritable = true;
                _notify("Mises à jour automatiques désactivées : dossier de l'exe non inscriptible.");
                _log("auto-maj : dossier exe non inscriptible — désactivé");
            }
            return AutoUpdateOutcome.NotWritable;
        }

        UpdateInfo info;
        try
        {
            info = await _gateway.CheckAsync(_settings, ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _log("auto-maj : vérification impossible — " + ex.Message);
            return AutoUpdateOutcome.Failed;
        }

        _store.TouchLastCheck(_host.UtcNow);

        if (!IsStrictlyNewer(info.LatestVersion, _gateway.CurrentVersion))
            return AutoUpdateOutcome.UpToDate;

        if (!UrlsAllowed(info))
        {
            _log("auto-maj : URL refusée (hôte non autorisé ou hors HTTPS)");
            _notify($"Mise à jour {info.LatestVersion} échec, ancienne version conservée");
            return AutoUpdateOutcome.Failed;
        }

        if (_store.ShouldSkip(info.LatestVersion, _host.UtcNow, Interval))
            return AutoUpdateOutcome.AlreadyAttempted;

        _store.MarkAttempt(info.LatestVersion, _host.UtcNow);

        string? shaHex = null;
        try
        {
            if (!string.IsNullOrWhiteSpace(info.ExpectedSha256))
            {
                if (info.ExpectedSha256.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                {
                    if (!UpdateConfig.IsAllowedUpdateUrl(info.ExpectedSha256))
                        throw new SecurityException("URL SHA-256 hors hôtes autorisés.");
                    shaHex = await _gateway.DownloadTextAsync(info.ExpectedSha256, ct).ConfigureAwait(false);
                }
                else
                {
                    shaHex = info.ExpectedSha256;
                }
            }

            Directory.CreateDirectory(_host.UpdateDirectory);
            var dest = Path.Combine(_host.UpdateDirectory, ExeFileName + ".new");
            if (File.Exists(dest)) File.Delete(dest);

            await _gateway.DownloadAndVerifyAsync(
                info.DownloadUrl!,
                dest,
                shaHex,
                info.MinisigUrl!,
                ExeFileName,
                info.LatestVersion,
                ct).ConfigureAwait(false);

            if (_host.RealMode)
            {
                _store.SetPendingReady(info.LatestVersion, dest);
                _notify($"Mise à jour {info.LatestVersion} prête, cliquer pour redémarrer");
                _log($"auto-maj : {info.LatestVersion} téléchargée (mode réel — attente action utilisateur)");
                return AutoUpdateOutcome.DownloadedReady;
            }

            return ApplyDownloaded(info.LatestVersion, dest);
        }
        catch (Exception ex)
        {
            _store.MarkFailed(info.LatestVersion, _host.UtcNow);
            TryDelete(Path.Combine(_host.UpdateDirectory, ExeFileName + ".new"));
            _log("auto-maj : échec téléchargement/vérification — " + ex.Message);
            _notify($"Mise à jour {info.LatestVersion} échec, ancienne version conservée");
            return AutoUpdateOutcome.Failed;
        }
    }

    /// <summary>Applique une mise à jour déjà téléchargée (mode réel : action utilisateur).</summary>
    public AutoUpdateOutcome ApplyPendingIfAny()
    {
        var st = _store.Load();
        if (string.IsNullOrWhiteSpace(st.PendingReadyPath) || string.IsNullOrWhiteSpace(st.PendingReadyVersion))
            return AutoUpdateOutcome.None;
        if (!File.Exists(st.PendingReadyPath))
        {
            _store.ClearPending();
            return AutoUpdateOutcome.Failed;
        }
        return ApplyDownloaded(st.PendingReadyVersion, st.PendingReadyPath);
    }

    public AutoUpdateOutcome ApplyDownloaded(string version, string newExePath)
    {
        if (!File.Exists(newExePath))
            return AutoUpdateOutcome.Failed;

        int newPid = -1;
        var ackPath = AckPathFor(_host.UpdateDirectory, _host.CurrentProcessId);
        try
        {
            TryDelete(ackPath);
            _host.ReplaceExeWithNew(newExePath);
            newPid = _host.LaunchUpdatedExe($"{AckArgument} {_host.CurrentProcessId}");
            if (_host.WaitForAck(ackPath, AckTimeout))
            {
                _store.ClearPending();
                _store.ClearFailed(version);
                _notify($"Mise à jour {version} installée");
                _log($"auto-maj : {version} installée (accusé OK, pid={newPid})");
                _host.RequestShutdown();
                return AutoUpdateOutcome.Applied;
            }

            if (newPid > 0) _host.KillProcess(newPid);
            _host.RestoreOldExe();
            _store.MarkFailed(version, _host.UtcNow);
            _store.ClearPending();
            _notify($"Mise à jour {version} échec, ancienne version conservée");
            _log($"auto-maj : pas d'accusé pour {version} — rollback");
            return AutoUpdateOutcome.RolledBack;
        }
        catch (Exception ex)
        {
            try
            {
                if (newPid > 0) _host.KillProcess(newPid);
                _host.RestoreOldExe();
            }
            catch (Exception rex)
            {
                _log("auto-maj : rollback partiel — " + rex.Message);
            }
            _store.MarkFailed(version, _host.UtcNow);
            _store.ClearPending();
            _log("auto-maj : exception swap — " + ex.Message);
            _notify($"Mise à jour {version} échec, ancienne version conservée");
            return AutoUpdateOutcome.RolledBack;
        }
    }

    public static bool IsStrictlyNewer(string latest, string current)
    {
        if (!UpdateChecker.TryVersion(latest, out var l)) return false;
        if (!UpdateChecker.TryVersion(current, out var c)) return false;
        return l > c;
    }

    public static string AckPathFor(string updateDirectory, int oldPid) =>
        Path.Combine(updateDirectory, $"demarre-{oldPid}.ok");

    public static void WriteStartupAck(string updateDirectory, int oldPid)
    {
        Directory.CreateDirectory(updateDirectory);
        File.WriteAllText(AckPathFor(updateDirectory, oldPid), "ok");
    }

    public static bool TryParseApresMaj(string[] args, out int oldPid)
    {
        oldPid = 0;
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i] == AckArgument && int.TryParse(args[i + 1], out oldPid) && oldPid > 0)
                return true;
        }
        return false;
    }

    private static bool UrlsAllowed(UpdateInfo info) =>
        !string.IsNullOrWhiteSpace(info.DownloadUrl) &&
        !string.IsNullOrWhiteSpace(info.MinisigUrl) &&
        UpdateConfig.IsAllowedUpdateUrl(info.DownloadUrl) &&
        UpdateConfig.IsAllowedUpdateUrl(info.MinisigUrl) &&
        (string.IsNullOrWhiteSpace(info.ExpectedSha256) ||
         !info.ExpectedSha256.StartsWith("http", StringComparison.OrdinalIgnoreCase) ||
         UpdateConfig.IsAllowedUpdateUrl(info.ExpectedSha256));

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch { /* best effort */ }
    }
}

internal sealed class UpdateAttemptState
{
    public string? LastAttemptVersion { get; set; }
    public DateTime? LastAttemptUtc { get; set; }
    public string? FailedVersion { get; set; }
    public DateTime? FailedUtc { get; set; }
    public string? PendingReadyVersion { get; set; }
    public string? PendingReadyPath { get; set; }
    public DateTime? LastCheckUtc { get; set; }
}

internal sealed class UpdateAttemptStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly string _path;

    public UpdateAttemptStore(string directory)
    {
        Directory.CreateDirectory(directory);
        _path = Path.Combine(directory, "etat-maj.json");
    }

    public UpdateAttemptState Load()
    {
        try
        {
            if (!File.Exists(_path)) return new UpdateAttemptState();
            return JsonSerializer.Deserialize<UpdateAttemptState>(File.ReadAllText(_path), Options)
                   ?? new UpdateAttemptState();
        }
        catch
        {
            return new UpdateAttemptState();
        }
    }

    public void Save(UpdateAttemptState s)
    {
        var tmp = _path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(s, Options));
        File.Move(tmp, _path, overwrite: true);
    }

    public void TouchLastCheck(DateTime utc)
    {
        var s = Load();
        s.LastCheckUtc = utc;
        Save(s);
    }

    public bool ShouldSkip(string version, DateTime utc, TimeSpan window)
    {
        var s = Load();
        if (string.Equals(s.FailedVersion, version, StringComparison.OrdinalIgnoreCase) &&
            s.FailedUtc is DateTime fu && utc - fu < window)
            return true;
        if (string.Equals(s.LastAttemptVersion, version, StringComparison.OrdinalIgnoreCase) &&
            s.LastAttemptUtc is DateTime lu && utc - lu < window)
            return true;
        return false;
    }

    public void MarkAttempt(string version, DateTime utc)
    {
        var s = Load();
        s.LastAttemptVersion = version;
        s.LastAttemptUtc = utc;
        Save(s);
    }

    public void MarkFailed(string version, DateTime utc)
    {
        var s = Load();
        s.FailedVersion = version;
        s.FailedUtc = utc;
        s.LastAttemptVersion = version;
        s.LastAttemptUtc = utc;
        Save(s);
    }

    public void ClearFailed(string version)
    {
        var s = Load();
        if (string.Equals(s.FailedVersion, version, StringComparison.OrdinalIgnoreCase))
        {
            s.FailedVersion = null;
            s.FailedUtc = null;
        }
        Save(s);
    }

    public void SetPendingReady(string version, string path)
    {
        var s = Load();
        s.PendingReadyVersion = version;
        s.PendingReadyPath = path;
        Save(s);
    }

    public void ClearPending()
    {
        var s = Load();
        s.PendingReadyVersion = null;
        s.PendingReadyPath = null;
        Save(s);
    }
}

/// <summary>Gateway production : enveloppe <see cref="UpdateChecker"/>.</summary>
public sealed class LiveUpdateGateway : IUpdateGateway
{
    public string CurrentVersion => UpdateChecker.CurrentVersion;

    public Task<UpdateInfo> CheckAsync(ProximitySettings? settings, CancellationToken ct) =>
        UpdateChecker.CheckAsync(settings, ct);

    public Task DownloadAndVerifyAsync(
        string httpsUrl, string destPath, string? expectedSha256Hex, string minisigUrl,
        string expectedFileName, string expectedVersion, CancellationToken ct) =>
        UpdateChecker.DownloadAndVerifyAsync(httpsUrl, destPath, expectedSha256Hex, minisigUrl,
            expectedFileName, expectedVersion, ct);

    public async Task<string> DownloadTextAsync(string httpsUrl, CancellationToken ct)
    {
        UpdateChecker.EnsureAllowedUrl(httpsUrl);
        using var http = new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = false,
            CheckCertificateRevocationList = true,
        })
        { Timeout = TimeSpan.FromSeconds(30) };
        using var resp = await UpdateChecker.GetWithGuardedRedirectsAsync(
            http, httpsUrl, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
    }
}

/// <summary>Hôte production : swap exe + lancement + accusé fichier.</summary>
public sealed class LiveUpdateHost : IUpdateHost
{
    private readonly Func<bool> _realMode;
    private readonly Action _shutdown;

    public LiveUpdateHost(Func<bool> realMode, Action shutdown)
    {
        _realMode = realMode;
        _shutdown = shutdown;
        var exe = Environment.ProcessPath
                  ?? Path.Combine(AppContext.BaseDirectory, AutoUpdater.ExeFileName);
        CurrentExePath = Path.GetFullPath(exe);
        var beside = Path.Combine(Path.GetDirectoryName(CurrentExePath)!, "maj");
        var local = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ProximitePC", "maj");
        // Préférer à côté de l'exe si inscriptible, sinon LocalAppData.
        UpdateDirectory = CanWriteDir(beside) ? beside : local;
        StateDirectory = UpdateDirectory;
    }

    public string CurrentExePath { get; }
    public string UpdateDirectory { get; }
    public string StateDirectory { get; }
    public bool RealMode => _realMode();
    public int CurrentProcessId => Environment.ProcessId;
    public DateTime UtcNow => DateTime.UtcNow;

    public bool CanWriteExeDirectory()
    {
        var dir = Path.GetDirectoryName(CurrentExePath)!;
        return CanWriteDir(dir);
    }

    public void ReplaceExeWithNew(string newExePath)
    {
        var old = CurrentExePath + ".old";
        if (File.Exists(old)) File.Delete(old);
        File.Move(CurrentExePath, old, overwrite: true);
        File.Move(newExePath, CurrentExePath, overwrite: true);
    }

    public void RestoreOldExe()
    {
        var old = CurrentExePath + ".old";
        if (File.Exists(CurrentExePath))
        {
            try { File.Delete(CurrentExePath); }
            catch
            {
                // Exe peut être verrouillé brièvement — tenter rename.
                try { File.Move(CurrentExePath, CurrentExePath + ".bad", overwrite: true); }
                catch { /* best effort */ }
            }
        }
        if (File.Exists(old))
            File.Move(old, CurrentExePath, overwrite: true);
    }

    public int LaunchUpdatedExe(string arguments)
    {
        var psi = new ProcessStartInfo(CurrentExePath, arguments)
        {
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(CurrentExePath)!,
        };
        var p = Process.Start(psi) ?? throw new InvalidOperationException("Impossible de lancer le nouvel exe.");
        return p.Id;
    }

    public void KillProcess(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            // Ne tuer QUE le processus lancé pour la maj (pid fourni par LaunchUpdatedExe).
            p.Kill(entireProcessTree: true);
        }
        catch (ArgumentException) { /* déjà mort */ }
        catch (InvalidOperationException) { /* déjà mort */ }
    }

    public bool WaitForAck(string ackPath, TimeSpan timeout)
    {
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < timeout)
        {
            if (File.Exists(ackPath)) return true;
            Thread.Sleep(200);
        }
        return File.Exists(ackPath);
    }

    public void RequestShutdown() => _shutdown();

    private static bool CanWriteDir(string dir)
    {
        try
        {
            Directory.CreateDirectory(dir);
            var probe = Path.Combine(dir, ".pxk-write-" + Guid.NewGuid().ToString("N"));
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
