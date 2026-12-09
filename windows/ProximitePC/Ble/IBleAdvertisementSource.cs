namespace ProximitePC.Ble;

/// <summary>Source d'annonces BLE (scanner Windows ou rejeu pour tests).</summary>
public interface IBleAdvertisementSource : IDisposable
{
    event Action<BleAdvertisement>? Advertisement;

    /// <summary>(ok, message) : ok=false => scanner en erreur.</summary>
    event Action<bool, string>? StatusChanged;

    long TotalReceived { get; }
    long TotalPxkPayloads { get; }

    void Start();
#pragma warning disable CA1716 // Stop est l'API naturelle du scanner BLE
    void Stop();
#pragma warning restore CA1716
}