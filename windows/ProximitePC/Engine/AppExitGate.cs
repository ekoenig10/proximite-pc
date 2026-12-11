namespace ProximitePC.Engine;

/// <summary>
/// Drapeau de sortie réelle (Quitter / SessionEnding / auto-maj / Shutdown).
/// Une fois armé, reste vrai (idempotent) pour que Closing ne re-masque pas dans le tray.
/// </summary>
public sealed class AppExitGate
{
    private int _armed;

    public bool IsExiting => Volatile.Read(ref _armed) != 0;

    /// <summary>Arme la sortie. Retourne true au premier appel, false ensuite.</summary>
    public bool TryArm() => Interlocked.Exchange(ref _armed, 1) == 0;
}
