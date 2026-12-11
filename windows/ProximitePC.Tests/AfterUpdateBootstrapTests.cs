using ProximitePC.Engine;
using Xunit;

namespace ProximitePC.Tests;

public class AfterUpdateBootstrapTests
{
    [Fact]
    public void Ordre_accuse_puis_mutex()
    {
        var hooks = new RecordingHooks();
        var steps = AfterUpdateBootstrap.RunApresMaj(4242, hooks, TimeSpan.FromMilliseconds(10));
        Assert.Equal(new[] { "ack", "mutex" }, steps);
        Assert.Equal(new[] { "ack", "mutex" }, hooks.Order);
        Assert.Equal(4242, hooks.AckPid);
    }

    [Fact]
    public async Task Interblocage_evite_si_accuse_avant_attente()
    {
        // Ancien attend l'accusé ; nouveau écrit l'accusé puis attend le mutex.
        // Synchronisation explicite : l'ancien est déjà en attente avant RunApresMaj
        // (pas de course Task.Run vs thread principal sous charge CPU).
        using var oldWaitingForAck = new ManualResetEventSlim(false);
        using var ackReady = new ManualResetEventSlim(false);
        using var mutexReleased = new ManualResetEventSlim(false);

        var oldDone = Task.Factory.StartNew(() =>
        {
            oldWaitingForAck.Set();
            Assert.True(ackReady.Wait(TimeSpan.FromSeconds(30)), "accusé non reçu par l'ancien processus");
            mutexReleased.Set();
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

        Assert.True(oldWaitingForAck.Wait(TimeSpan.FromSeconds(30)), "ancien processus non démarré");

        var hooks = new Hooks(
            writeAck: _ => ackReady.Set(),
            waitMutex: wait =>
            {
                Assert.True(mutexReleased.Wait(wait), "mutex non libéré après accusé");
                return true;
            });

        var steps = AfterUpdateBootstrap.RunApresMaj(1, hooks, TimeSpan.FromSeconds(30));
        Assert.Equal(new[] { "ack", "mutex" }, steps);
        await oldDone.WaitAsync(TimeSpan.FromSeconds(30));
    }

    private sealed class RecordingHooks : IAfterUpdateHooks
    {
        public List<string> Order { get; } = new();
        public int AckPid { get; private set; }

        public void WriteStartupAck(int oldPid)
        {
            AckPid = oldPid;
            Order.Add("ack");
        }

        public bool WaitForMutex(TimeSpan wait)
        {
            Order.Add("mutex");
            return true;
        }
    }

    private sealed class Hooks : IAfterUpdateHooks
    {
        private readonly Action<int> _writeAck;
        private readonly Func<TimeSpan, bool> _waitMutex;

        public Hooks(Action<int> writeAck, Func<TimeSpan, bool> waitMutex)
        {
            _writeAck = writeAck;
            _waitMutex = waitMutex;
        }

        public void WriteStartupAck(int oldPid) => _writeAck(oldPid);
        public bool WaitForMutex(TimeSpan wait) => _waitMutex(wait);
    }
}
