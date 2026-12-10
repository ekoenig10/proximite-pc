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
    public void Interblocage_evite_si_accuse_avant_attente()
    {
        // Ancien attend l'accusé ; nouveau écrit l'accusé puis attend le mutex.
        using var ackReady = new ManualResetEventSlim(false);
        using var oldCanReleaseMutex = new ManualResetEventSlim(false);
        using var mutexHeld = new ManualResetEventSlim(true);

        var oldDone = Task.Run(() =>
        {
            // Simule WaitForAck puis RequestShutdown / libération mutex
            Assert.True(ackReady.Wait(TimeSpan.FromSeconds(2)));
            oldCanReleaseMutex.Set();
            mutexHeld.Reset(); // mutex « libéré »
        });

        var hooks = new Hooks(
            writeAck: _ => ackReady.Set(),
            waitMutex: wait =>
            {
                Assert.True(oldCanReleaseMutex.Wait(wait));
                return !mutexHeld.IsSet;
            });

        var steps = AfterUpdateBootstrap.RunApresMaj(1, hooks, TimeSpan.FromSeconds(2));
        Assert.Equal(new[] { "ack", "mutex" }, steps);
        Assert.True(oldDone.Wait(TimeSpan.FromSeconds(2)));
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
