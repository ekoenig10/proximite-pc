namespace ProximitePC.Engine;

/// <summary>
/// Mutex d'instance unique. Lors d'une maj (--apres-maj), le nouveau processus
/// attend la libération par l'ancien au lieu de quitter immédiatement.
/// </summary>
public sealed class SingleInstanceMutex : IDisposable
{
    public const string Name = @"Local\ProximitePC.SingleInstance";

    private Mutex? _mutex;
    private bool _owned;

    public bool TryAcquire(bool waitForPrevious, TimeSpan wait, out bool abandoned)
    {
        abandoned = false;
        _mutex = new Mutex(initiallyOwned: false, Name, out _);
        try
        {
            if (waitForPrevious)
            {
                _owned = _mutex.WaitOne(wait);
                return _owned;
            }
            _owned = _mutex.WaitOne(0);
            return _owned;
        }
        catch (AbandonedMutexException)
        {
            abandoned = true;
            _owned = true;
            return true;
        }
    }

    public void Dispose()
    {
        if (_mutex is null) return;
        if (_owned)
        {
            try { _mutex.ReleaseMutex(); } catch { /* déjà libéré */ }
            _owned = false;
        }
        _mutex.Dispose();
        _mutex = null;
    }
}
