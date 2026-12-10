namespace ProximitePC.Engine;

/// <summary>
/// Séquence post-maj : écrire l'accusé <b>avant</b> d'attendre le mutex
/// (évite l'interblocage avec l'ancien processus qui attend l'accusé 30 s).
/// </summary>
public interface IAfterUpdateHooks
{
    void WriteStartupAck(int oldPid);
    bool WaitForMutex(TimeSpan wait);
}

public static class AfterUpdateBootstrap
{
    /// <summary>Retourne l'ordre des étapes exécutées (pour tests).</summary>
    public static IReadOnlyList<string> RunApresMaj(int oldPid, IAfterUpdateHooks hooks, TimeSpan mutexWait)
    {
        var steps = new List<string>(2);
        hooks.WriteStartupAck(oldPid);
        steps.Add("ack");
        hooks.WaitForMutex(mutexWait);
        steps.Add("mutex");
        return steps;
    }

    /// <summary>
    /// Point d'entrée App : si --apres-maj, accusé puis attente mutex ;
    /// sinon acquisition immédiate. Retourne false si mutex non acquis.
    /// </summary>
    public static bool TryAcquireInstance(
        string[] args,
        Func<int, string> updateDirectoryForAck,
        SingleInstanceMutex mutex,
        out int? apresMajOldPid)
    {
        apresMajOldPid = null;
        if (AutoUpdater.TryParseApresMaj(args, out var oldPid))
        {
            apresMajOldPid = oldPid;
            var dir = updateDirectoryForAck(oldPid);
            AutoUpdater.WriteStartupAck(dir, oldPid);
            return mutex.TryAcquire(waitForPrevious: true, wait: TimeSpan.FromSeconds(35), out _);
        }
        return mutex.TryAcquire(waitForPrevious: false, wait: TimeSpan.Zero, out _);
    }
}
