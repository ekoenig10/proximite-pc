using ProximitePC.Engine;
using Xunit;

namespace ProximitePC.Tests;

/// <summary>
/// Rejeu de l'incident 19:30–19:40 : telephone colle, seuils calibrage ancien (LOIN -71)
/// vs nouveaux seuils prudents. Objectif : 0 LOIN avec les nouveaux seuils.
/// </summary>
public class IncidentReplayTests
{
    [Fact]
    public void Telephone_colle_RSSI_moins_58_a_moins_70_zero_LOIN_avec_seuils_prudents()
    {
        var rssi = new[]
        {
            -58.0, -60, -62, -59, -61, -63, -65, -64, -66, -68,
            -70, -69, -67, -65, -63, -72, -68, -64, -62, -60,
            -59, -71, -69, -66, -64, -62, -74, -70, -67, -63,
            -61, -60, -58, -65, -68, -66, -64, -70, -69, -65,
        };
        var settings = new ProximitySettings(); // -72 / -78 / -88
        var eng = new ProximityEngine(settings, startTime: 0);
        int loin = 0;
        double t = 0;
        foreach (var r in rssi)
        {
            eng.AddSample(t, r);
            t += 0.5;
            var snap = eng.Evaluate(t);
            if (snap.Etat == ProximityState.Loin || snap.Decision == Decision.Loin) loin++;
        }
        for (int i = 0; i < 20; i++)
        {
            t += 0.5;
            var snap = eng.Evaluate(t);
            if (snap.Etat == ProximityState.Loin || snap.Decision == Decision.Loin) loin++;
        }
        Assert.Equal(0, loin);
    }

    [Fact]
    public void Anciens_seuils_moins_71_produisent_LOIN_sur_plateau_faible()
    {
        // Plateau autour de -72…-74 : bas (p45) sous -71 → LOIN apres confirmation 5 s.
        var settings = new ProximitySettings
        {
            EntreeProche = -64, SortieProche = -68, Loin = -71,
            ConfirmLoinSec = 5, ConfirmTendanceSec = 3,
        };
        var eng = new ProximityEngine(settings, startTime: 0);
        bool sawLoin = false;
        double t = 0;
        for (; t <= 25; t += 0.5)
        {
            eng.AddSample(t, -72.5);
            if (eng.Evaluate(t + 0.01).Decision == Decision.Loin) sawLoin = true;
        }
        Assert.True(sawLoin, "les seuils -71 doivent bien expliquer l'incident");
    }
}
