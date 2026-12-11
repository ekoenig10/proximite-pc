namespace ProximitePC.Engine;

/// <summary>
/// Signal nommé de session (EventWaitHandle) : une 2ᵉ instance demande à la 1ʳᵉ
/// de réafficher sa fenêtre, puis quitte. Pas de service, pas de secret.
/// </summary>
public sealed class SingleInstanceSignal : IDisposable
{
    public const string DefaultName = @"Local\ProximitePC.ShowWindow";

    private readonly EventWaitHandle _handle;
    private bool _disposed;

    public SingleInstanceSignal(string? name = null)
    {
        // initiallyOwned: false — AutoReset pour un pulse par demande.
        _handle = new EventWaitHandle(false, EventResetMode.AutoReset, name ?? DefaultName);
    }

    /// <summary>2ᵉ instance : pulse le handle pour réveiller la 1ʳᵉ.</summary>
    public static bool TryRequestShow(string? name = null)
    {
        try
        {
            using var h = EventWaitHandle.OpenExisting(name ?? DefaultName);
            return h.Set();
        }
        catch (WaitHandleCannotBeOpenedException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Attend un signal (timeout). True si une demande d'affichage est arrivée.</summary>
    public bool WaitForShowRequest(TimeSpan timeout)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _handle.WaitOne(timeout);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _handle.Dispose();
    }
}
