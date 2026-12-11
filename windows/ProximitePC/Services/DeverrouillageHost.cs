using System.IO;
using Microsoft.Win32;
using ProximiteDeverrouillage.Bridge;
using ProximiteDeverrouillage.Seal;
using ProximitePC.Engine;

namespace ProximitePC.Services;

/// <summary>
/// Héberge le serveur de pipe de déverrouillage (option expérimentale).
/// Mode simulation : le moteur ne verrouille pas ; Enzo peut Win+L manuellement —
/// le pipe émet quand même un jeton si session verrouillée + PROCHE frais.
/// </summary>
public sealed class DeverrouillageHost : IAsyncDisposable
{
    private readonly Journal _journal;
    private UnlockPipeServer? _server;
    private bool _sessionLocked;
    private bool _enabled;
    private string _status = "Déverrouillage désactivé";
    private DateTimeOffset? _lastNotifyProcheUtc;

    public DeverrouillageHost(Journal journal) => _journal = journal;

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
        bool want = settings.DeverrouillageAutomatiqueExperimental;
        if (!want)
        {
            StopSync();
            _enabled = false;
            _status = "Déverrouillage désactivé";
            _journal.Detailed(LogCategory.Sys, "déverrouillage : option off — pipe arrêté");
            return;
        }

        if (!File.Exists(PipeKeySealer.UserBlobPath))
        {
            StopSync();
            _enabled = true;
            _status = "Déverrouillage non configuré";
            _journal.Info(LogCategory.Sys, "déverrouillage : option on mais cle-pipe.dpapi absente");
            return;
        }

        if (_enabled && _server is not null)
            return;

        StopSync();
        _enabled = true;
        try
        {
            _server = UnlockPipeServer.FromUserSealedKey(IsSessionLocked);
            _server.Start();
            _status = "Déverrouillage : pipe actif (expérimental)";
            _journal.Info(LogCategory.Sys, "déverrouillage : serveur de pipe démarré (OK aussi si Win+L manuel)");
        }
        catch (Exception ex)
        {
            _server = null;
            _status = "Déverrouillage non configuré";
            _journal.Info(LogCategory.Sys, "déverrouillage : démarrage pipe échoué — " + ex.GetType().Name);
        }
    }

    /// <summary>Annonce PXK1 authentifiée alors que l'état moteur est PROCHE.</summary>
    public void NotifyProcheFrais()
    {
        var ts = DateTimeOffset.UtcNow;
        _lastNotifyProcheUtc = ts;
        if (_server is null) return;
        _server.NotifyProche(ts);
        _journal.Detailed(LogCategory.Sys,
            $"déverrouillage : NotifyProche ts={ts:O} sessionLocked={IsSessionLocked()}");
    }

    private bool IsSessionLocked() => _sessionLocked || UnlockPipeServer.IsWorkstationLocked();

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

    private void StopSync()
    {
        if (_server is null) return;
        var s = _server;
        _server = null;
        s.DisposeAsync().AsTask().GetAwaiter().GetResult();
    }

    public ValueTask DisposeAsync()
    {
        try { SystemEvents.SessionSwitch -= OnSessionSwitch; } catch { /* ignore */ }
        StopSync();
        return ValueTask.CompletedTask;
    }
}
