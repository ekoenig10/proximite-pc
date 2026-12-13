using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using ProximiteDeverrouillage.Protocol;
using ProximiteDeverrouillage.Seal;

namespace ProximiteDeverrouillage.Bridge;

/// <summary>
/// Serveur de pipe nommé : ACL SYSTEM + utilisateur courant.
/// Émet un jeton HMAC (clé de pipe) uniquement si <see cref="NotifyProche"/> a reçu
/// une annonce PROCHE fraîche (≤ 2 s) et que la session est verrouillée.
/// </summary>
public sealed class UnlockPipeServer : IAsyncDisposable
{
    private static readonly TimeSpan DiagMinInterval = TimeSpan.FromSeconds(5);

    private readonly CancellationTokenSource _cts = new();
    private readonly byte[] _pipeKey;
    private readonly Func<bool> _isSessionLocked;
    private readonly string _pipeName;
    private readonly Action<string>? _diagnose;
    private readonly ConcurrentDictionary<string, long> _lastDiagTicks = new(StringComparer.Ordinal);
    private Task? _acceptLoop;
    private DateTimeOffset _lastProche = DateTimeOffset.MinValue;
    private readonly object _gate = new();

    /// <param name="pipeName">
    /// Nom du pipe (défaut production). Les tests doivent passer un nom unique
    /// pour ne pas entrer en conflit avec un ProximitePC.exe live.
    /// </param>
    /// <param name="diagnose">
    /// Journal diagnostic sans secret (jeton servi / refus). Limité à 1 ligne / 5 s par motif.
    /// </param>
    public UnlockPipeServer(
        byte[] pipeKey32,
        Func<bool>? isSessionLocked = null,
        string? pipeName = null,
        Action<string>? diagnose = null)
    {
        if (pipeKey32.Length != 32) throw new ArgumentException("32 octets", nameof(pipeKey32));
        _pipeKey = (byte[])pipeKey32.Clone();
        _isSessionLocked = isSessionLocked ?? IsWorkstationLocked;
        _pipeName = string.IsNullOrWhiteSpace(pipeName) ? UnlockConstants.PipeName : pipeName;
        _diagnose = diagnose;
    }

    /// <summary>Nom du pipe utilisé par ce serveur (prod ou isolé tests).</summary>
    public string PipeName => _pipeName;

    /// <summary>Charge la clé scellée côté utilisateur (%APPDATA%\ble-proximite\cle-pipe.dpapi).</summary>
    public static UnlockPipeServer FromUserSealedKey(
        Func<bool>? isSessionLocked = null,
        string? pipeName = null,
        Action<string>? diagnose = null)
    {
        var key = PipeKeySealer.UnsealForUser();
        try
        {
            return new UnlockPipeServer(key, isSessionLocked, pipeName, diagnose);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    /// <summary>
    /// Signale une annonce PXK1 authentifiée PROCHE (horodatage de l'annonce).
    /// </summary>
    public void NotifyProche(DateTimeOffset tsAnnonce)
    {
        lock (_gate)
        {
            _lastProche = tsAnnonce;
        }
    }

    public void Start()
    {
        if (_acceptLoop is not null) return;
        _acceptLoop = Task.Run(() => AcceptLoopAsync(_cts.Token));
    }

    private enum TokenBuildResult
    {
        Ok,
        StaleProche,
        SessionUnlocked,
    }

    private TokenBuildResult TryBuildFreshToken(out byte[]? bytes)
    {
        bytes = null;
        DateTimeOffset last;
        lock (_gate) last = _lastProche;
        var now = DateTimeOffset.UtcNow;
        if (Math.Abs((now - last).TotalMilliseconds) > UnlockToken.FreshnessMs)
            return TokenBuildResult.StaleProche;
        if (!_isSessionLocked())
            return TokenBuildResult.SessionUnlocked;

        var token = UnlockCrypto.CreateSigned(
            _pipeKey,
            ProximityState.Proche,
            keyIdPrefix: 0,
            timestampUnixMs: now.ToUnixTimeMilliseconds());
        bytes = token.ToBytes();
        return TokenBuildResult.Ok;
    }

    private void Diag(string motif)
    {
        if (_diagnose is null) return;
        long now = Environment.TickCount64;
        while (true)
        {
            long last = _lastDiagTicks.GetOrAdd(motif, _ => long.MinValue);
            if (last != long.MinValue && now - last < DiagMinInterval.TotalMilliseconds)
                return;
            if (_lastDiagTicks.TryUpdate(motif, now, last))
                break;
        }
        try { _diagnose(motif); }
        catch { /* journal optionnel */ }
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var security = CreatePipeSecurity();
                using var server = NamedPipeServerStreamAcl.Create(
                    _pipeName,
                    PipeDirection.Out,
                    1,
                    PipeTransmissionMode.Message,
                    PipeOptions.Asynchronous,
                    inBufferSize: 0,
                    outBufferSize: UnlockToken.Size,
                    pipeSecurity: security);

                await server.WaitForConnectionAsync(ct).ConfigureAwait(false);
                var build = TryBuildFreshToken(out var payload);
                if (build == TokenBuildResult.Ok && payload is not null)
                {
                    await server.WriteAsync(payload.AsMemory(0, payload.Length), ct).ConfigureAwait(false);
                    await server.FlushAsync(ct).ConfigureAwait(false);
                    CryptographicOperations.ZeroMemory(payload);
                    Diag("jeton servi au module");
                }
                else if (build == TokenBuildResult.StaleProche)
                {
                    Diag("demande du module refusée : pas de PROCHE frais");
                }
                else
                {
                    Diag("demande du module refusée : session non verrouillée");
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch
            {
                try { await Task.Delay(50, ct).ConfigureAwait(false); } catch { /* ignore */ }
            }
        }
    }

    private static PipeSecurity CreatePipeSecurity()
    {
        var ps = new PipeSecurity();
        ps.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
            PipeAccessRights.FullControl,
            AccessControlType.Allow));
        var user = WindowsIdentity.GetCurrent().User;
        if (user is not null)
        {
            ps.AddAccessRule(new PipeAccessRule(
                user,
                PipeAccessRights.FullControl,
                AccessControlType.Allow));
        }
        ps.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
            PipeAccessRights.FullControl,
            AccessControlType.Allow));
        return ps;
    }

    /// <summary>
    /// Heuristique session verrouillée (secours si pas de SessionSwitch).
    /// Win11 : OpenInputDesktop(READ) peut réussir pendant le lock screen — on combine
    /// SWITCHDESKTOP + présence de LogonUI.
    /// </summary>
    public static bool IsWorkstationLocked()
    {
        try
        {
            // DESKTOP_SWITCHDESKTOP = 0x0100
            var hSwitch = OpenInputDesktop(0, false, 0x0100);
            if (hSwitch == IntPtr.Zero)
                return true;
            CloseDesktop(hSwitch);

            var hRead = OpenInputDesktop(0, false, 0x0001);
            if (hRead == IntPtr.Zero)
                return true;
            CloseDesktop(hRead);

            // Lock screen moderne : desktop encore accessible mais LogonUI tourne.
            foreach (var p in Process.GetProcessesByName("LogonUI"))
            {
                try
                {
                    _ = p.Id;
                    return true;
                }
                finally
                {
                    p.Dispose();
                }
            }

            return false;
        }
        catch
        {
            return false;
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr OpenInputDesktop(uint dwFlags, bool fInherit, uint dwDesiredAccess);

    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    private static extern bool CloseDesktop(IntPtr hDesktop);

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        try
        {
            if (_acceptLoop is not null)
                await _acceptLoop.ConfigureAwait(false);
        }
        catch { /* ignore */ }
        _cts.Dispose();
        CryptographicOperations.ZeroMemory(_pipeKey);
    }
}
