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
    private readonly CancellationTokenSource _cts = new();
    private readonly byte[] _pipeKey;
    private readonly Func<bool> _isSessionLocked;
    private readonly string _pipeName;
    private Task? _acceptLoop;
    private DateTimeOffset _lastProche = DateTimeOffset.MinValue;
    private readonly object _gate = new();

    /// <param name="pipeName">
    /// Nom du pipe (défaut production). Les tests doivent passer un nom unique
    /// pour ne pas entrer en conflit avec un ProximitePC.exe live.
    /// </param>
    public UnlockPipeServer(byte[] pipeKey32, Func<bool>? isSessionLocked = null, string? pipeName = null)
    {
        if (pipeKey32.Length != 32) throw new ArgumentException("32 octets", nameof(pipeKey32));
        _pipeKey = (byte[])pipeKey32.Clone();
        _isSessionLocked = isSessionLocked ?? IsWorkstationLocked;
        _pipeName = string.IsNullOrWhiteSpace(pipeName) ? UnlockConstants.PipeName : pipeName;
    }

    /// <summary>Nom du pipe utilisé par ce serveur (prod ou isolé tests).</summary>
    public string PipeName => _pipeName;

    /// <summary>Charge la clé scellée côté utilisateur (%APPDATA%\ble-proximite\cle-pipe.dpapi).</summary>
    public static UnlockPipeServer FromUserSealedKey(Func<bool>? isSessionLocked = null)
    {
        var key = PipeKeySealer.UnsealForUser();
        try
        {
            return new UnlockPipeServer(key, isSessionLocked);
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

    private bool TryBuildFreshToken(out byte[]? bytes)
    {
        bytes = null;
        DateTimeOffset last;
        lock (_gate) last = _lastProche;
        var now = DateTimeOffset.UtcNow;
        if (Math.Abs((now - last).TotalMilliseconds) > UnlockToken.FreshnessMs)
            return false;
        if (!_isSessionLocked())
            return false;

        var token = UnlockCrypto.CreateSigned(
            _pipeKey,
            ProximityState.Proche,
            keyIdPrefix: 0,
            timestampUnixMs: now.ToUnixTimeMilliseconds());
        bytes = token.ToBytes();
        return true;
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
                if (TryBuildFreshToken(out var payload) && payload is not null)
                {
                    await server.WriteAsync(payload.AsMemory(0, payload.Length), ct).ConfigureAwait(false);
                    await server.FlushAsync(ct).ConfigureAwait(false);
                    CryptographicOperations.ZeroMemory(payload);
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

    /// <summary>Heuristique session verrouillée. Surchargeable en tests.</summary>
    public static bool IsWorkstationLocked()
    {
        try
        {
            var h = OpenInputDesktop(0, false, 0x0001);
            if (h == IntPtr.Zero) return true;
            CloseDesktop(h);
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
