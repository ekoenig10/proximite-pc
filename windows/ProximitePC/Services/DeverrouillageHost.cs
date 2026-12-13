using System.IO;
using System.Security.Cryptography;
using Microsoft.Win32;
using ProximiteDeverrouillage.Bridge;
using ProximiteDeverrouillage.Seal;
using ProximitePC.Engine;

namespace ProximitePC.Services;

/// <summary>
/// Héberge le serveur de pipe de déverrouillage (option expérimentale).
/// Recharge la clé de pipe après scellement / changement de fichier pour rester
/// synchronisé avec le module (cle-pipe-system.bin).
/// </summary>
public sealed class DeverrouillageHost : IAsyncDisposable
{
    private readonly object _sync = new();
    private readonly Journal _journal;
    private readonly string? _pipeNameOverride;
    private readonly Func<bool>? _sessionLockedOverride;
    private UnlockPipeServer? _server;
    private bool _sessionLocked;
    private bool _enabled;
    private string _status = "Désactivé";
    private DateTimeOffset? _lastNotifyProcheUtc;
    private DateTime _knownKeyWriteUtc;
    private long _knownKeyLength = -1;
    private string _knownKeyContentHash = "";

    public DeverrouillageHost(
        Journal journal,
        string? pipeNameOverride = null,
        Func<bool>? sessionLockedOverride = null)
    {
        _journal = journal;
        _pipeNameOverride = pipeNameOverride;
        _sessionLockedOverride = sessionLockedOverride;
    }

    public string Status => _status;
    public bool IsRunning => _server is not null;

    /// <summary>True si un NotifyProche frais a eu lieu dans la fenêtre donnée.</summary>
    public bool HasRecentProcheAuth(TimeSpan maxAge) =>
        _lastNotifyProcheUtc is { } t && DateTimeOffset.UtcNow - t <= maxAge;

    public void StartSessionWatch()
    {
        try { SystemEvents.SessionSwitch += OnSessionSwitch; }
        catch { /* hors session interactive (tests) */ }
    }

    public void ApplySettings(ProximitySettings settings)
    {
        lock (_sync)
        {
            bool want = settings.DeverrouillageAutomatiqueExperimental;
            if (!want)
            {
                StopLocked();
                _enabled = false;
                _status = "Désactivé";
                _journal.Detailed(LogCategory.Sys, "déverrouillage : option off — pipe arrêté");
                return;
            }

            if (!File.Exists(PipeKeySealer.UserBlobPath))
            {
                StopLocked();
                _enabled = true;
                _status = "Mot de passe à enregistrer";
                _journal.Info(LogCategory.Sys, "déverrouillage : option on mais cle-pipe.dpapi absente");
                return;
            }

            _enabled = true;
            if (_server is not null)
                return;

            StartServerLocked(restartLog: false);
        }
    }

    /// <summary>
    /// Après scellement réussi : arrête le serveur puis le redémarre avec la nouvelle clé.
    /// Après révocation / suppression de clé : arrête le serveur.
    /// </summary>
    public void ReloadPipeKeyAfterMaterialChange()
    {
        lock (_sync)
        {
            if (!_enabled)
            {
                StopLocked();
                return;
            }

            if (!File.Exists(PipeKeySealer.UserBlobPath))
            {
                StopLocked();
                _status = "Mot de passe à enregistrer";
                _journal.Info(LogCategory.Sys, "déverrouillage : clé absente — serveur de pipe arrêté");
                return;
            }

            StartServerLocked(restartLog: true);
        }
    }

    /// <summary>
    /// Annonce PXK1 authentifiée alors que le téléphone est encore présent (PROCHE / HÉSITANT).
    /// Rafraîchit le jeton pipe ; si la session est verrouillée, redemande un léger réveil écran
    /// (rideau LogonUI Win11) au plus toutes les 1,5 s.
    /// </summary>
    public void NotifyProcheFrais(Action? wakeDisplayWhenLocked = null)
    {
        var ts = DateTimeOffset.UtcNow;
        _lastNotifyProcheUtc = ts;
        UnlockPipeServer? server;
        bool locked;
        lock (_sync)
        {
            EnsureKeyFingerprintLocked();
            server = _server;
            locked = IsSessionLocked();
            if (server is null) return;
            server.NotifyProche(ts);
        }
        _journal.Detailed(LogCategory.Sys,
            $"déverrouillage : NotifyProche ts={ts:O} sessionLocked={locked}");

        if (locked && wakeDisplayWhenLocked is not null)
            MaybeWakeLockedDisplay(wakeDisplayWhenLocked);
    }

    private DateTimeOffset _lastWakeWhileLockedUtc = DateTimeOffset.MinValue;

    private void MaybeWakeLockedDisplay(Action wake)
    {
        var now = DateTimeOffset.UtcNow;
        if (now - _lastWakeWhileLockedUtc < TimeSpan.FromMilliseconds(1500))
            return;
        _lastWakeWhileLockedUtc = now;
        try
        {
            wake();
            _journal.Detailed(LogCategory.Sys, "déverrouillage : réveil écran (session verrouillée)");
        }
        catch (Exception ex)
        {
            _journal.Detailed(LogCategory.Sys, "déverrouillage : réveil écran échoué — " + ex.GetType().Name);
        }
    }

    private void EnsureKeyFingerprintLocked()
    {
        if (!_enabled) return;

        if (!TryReadKeyFingerprint(out var writeUtc, out var length, out var contentHash))
        {
            if (_server is not null)
            {
                StopLocked();
                _status = "Mot de passe à enregistrer";
                _journal.Info(LogCategory.Sys, "déverrouillage : clé absente — serveur de pipe arrêté");
            }
            return;
        }

        if (_server is null)
        {
            StartServerLocked(restartLog: false);
            return;
        }

        if (writeUtc == _knownKeyWriteUtc
            && length == _knownKeyLength
            && string.Equals(contentHash, _knownKeyContentHash, StringComparison.Ordinal))
            return;

        StartServerLocked(restartLog: true);
    }

    private void StartServerLocked(bool restartLog)
    {
        StopLocked();
        try
        {
            _server = UnlockPipeServer.FromUserSealedKey(
                IsSessionLocked,
                _pipeNameOverride,
                motif => _journal.Detailed(LogCategory.Sys, "déverrouillage : " + motif));
            _server.Start();
            RememberKeyFingerprintLocked();
            _status = "Actif et prêt";
            _journal.Info(LogCategory.Sys,
                restartLog
                    ? "déverrouillage : serveur de pipe redémarré (nouvelle clé)"
                    : "déverrouillage : serveur de pipe démarré (OK aussi si Win+L manuel)");
        }
        catch (Exception ex)
        {
            _server = null;
            _knownKeyLength = -1;
            _status = "Mot de passe à enregistrer";
            _journal.Info(LogCategory.Sys, "déverrouillage : démarrage pipe échoué — " + ex.GetType().Name);
        }
    }

    private void RememberKeyFingerprintLocked()
    {
        if (TryReadKeyFingerprint(out var writeUtc, out var length, out var contentHash))
        {
            _knownKeyWriteUtc = writeUtc;
            _knownKeyLength = length;
            _knownKeyContentHash = contentHash;
        }
        else
        {
            _knownKeyLength = -1;
            _knownKeyContentHash = "";
        }
    }

    /// <summary>
    /// Empreinte sans secret : horodatage + longueur + SHA-256 du blob DPAPI (pas de la clé claire).
    /// </summary>
    private static bool TryReadKeyFingerprint(out DateTime writeUtc, out long length, out string contentHash)
    {
        writeUtc = default;
        length = -1;
        contentHash = "";
        try
        {
            var path = PipeKeySealer.UserBlobPath;
            if (!File.Exists(path)) return false;
            var info = new FileInfo(path);
            writeUtc = info.LastWriteTimeUtc;
            length = info.Length;
            var bytes = File.ReadAllBytes(path);
            try
            {
                contentHash = Convert.ToHexString(SHA256.HashData(bytes));
            }
            finally
            {
                CryptographicOperations.ZeroMemory(bytes);
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    private bool IsSessionLocked() =>
        _sessionLockedOverride?.Invoke()
        ?? (_sessionLocked || UnlockPipeServer.IsWorkstationLocked());

    private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        if (e.Reason == SessionSwitchReason.SessionLock)
        {
            _sessionLocked = true;
            _journal.Detailed(LogCategory.Sys, "déverrouillage : SessionLock");
        }
        else if (e.Reason is SessionSwitchReason.SessionUnlock or SessionSwitchReason.SessionLogon)
        {
            _sessionLocked = false;
            _journal.Detailed(LogCategory.Sys, "déverrouillage : SessionUnlock/Logon");
        }
    }

    private void StopLocked()
    {
        if (_server is null) return;
        var s = _server;
        _server = null;
        _knownKeyLength = -1;
        _knownKeyContentHash = "";
        s.DisposeAsync().AsTask().GetAwaiter().GetResult();
    }

    private void StopSync()
    {
        lock (_sync) StopLocked();
    }

    public ValueTask DisposeAsync()
    {
        try { SystemEvents.SessionSwitch -= OnSessionSwitch; } catch { /* ignore */ }
        StopSync();
        return ValueTask.CompletedTask;
    }
}
