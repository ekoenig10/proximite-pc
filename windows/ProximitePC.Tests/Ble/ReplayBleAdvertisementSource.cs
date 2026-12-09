using ProximitePC.Ble;

namespace ProximitePC.Tests.Ble;

/// <summary>Injecte des annonces synthétiques (rejeu de journaux / scénarios) sans radio.</summary>
public sealed class ReplayBleAdvertisementSource : IBleAdvertisementSource
{
    private long _totalReceived;
    private long _totalPxk;

    public event Action<BleAdvertisement>? Advertisement;
    public event Action<bool, string>? StatusChanged;

    public long TotalReceived => _totalReceived;
    public long TotalPxkPayloads => _totalPxk;

    public void Start() => StatusChanged?.Invoke(true, "rejeu (synthétique)");

    public void Stop() => StatusChanged?.Invoke(true, "rejeu arrêté");

    public void Emit(BleAdvertisement a)
    {
        _totalReceived++;
        if (a.Pxk is not null) _totalPxk++;
        Advertisement?.Invoke(a);
    }

    public void EmitBatch(IReadOnlyList<BleAdvertisement> batch)
    {
        foreach (var a in batch) Emit(a);
    }

    public void Dispose()
    {
        Stop();
    }
}