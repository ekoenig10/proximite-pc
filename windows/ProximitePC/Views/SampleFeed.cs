namespace ProximitePC.Views;

/// <summary>Relais des mesures RSSI authentifiees vers l'assistant de calibrage (leve sur le thread UI).</summary>
public sealed class SampleFeed
{
    public event Action<double>? Sample;

    public void Push(double rssi) => Sample?.Invoke(rssi);
}
