using ProximitePC.Engine;
using Xunit;

namespace ProximitePC.Tests;

/// <summary>Rejeu de series RSSI synthetiques dans le moteur (horloge simulee, deterministe).</summary>
public class ReplayTests
{
    private sealed record Tick(double T, EngineSnapshot Snap);

    /// <summary>Injecte les mesures <paramref name="signal"/> (t -> rssi, null = pas d'annonce) et evalue toutes les 0,5 s.</summary>
    private static List<Tick> Replay(Func<double, double?> signal, double duration, double sampleEvery = 0.5,
        ProximitySettings? settings = null)
    {
        var engine = new ProximityEngine(settings ?? new ProximitySettings(), startTime: 0);
        var ticks = new List<Tick>();
        double nextSample = 0;
        for (double now = 0; now <= duration + 1e-9; now += 0.5)
        {
            while (nextSample <= now + 1e-9)
            {
                var v = signal(nextSample);
                if (v is not null) engine.AddSample(nextSample, v.Value);
                nextSample += sampleEvery;
            }
            ticks.Add(new Tick(now, engine.Evaluate(now)));
        }
        return ticks;
    }

    // Assis : -62 dBm +/- 3 dB, creux isole a -76 toutes les ~7 s (corps / main)
    private static Func<double, double?> Assis(int seed = 1)
    {
        var rng = new Random(seed);
        return t =>
        {
            double v = -62 + (rng.NextDouble() - 0.5) * 6;
            if (Math.Abs(t % 7.0) < 0.26) v = -76;
            return Math.Round(v);
        };
    }

    // Assis pendant 60 s puis depart : rampe -62 -> -90 sur 8 s, puis -90
    private static Func<double, double?> Depart(double t0 = 60)
    {
        var assis = Assis();
        return t =>
        {
            if (t < t0) return assis(t);
            if (t < t0 + 8) return Math.Round(-62 - (t - t0) / 8.0 * 28);
            return -90;
        };
    }

    private static double? FirstTime(List<Tick> ticks, Func<EngineSnapshot, bool> pred) =>
        ticks.FirstOrDefault(x => pred(x.Snap))?.T;

    [Fact]
    public void Au_demarrage_etat_recherche_puis_perdu_si_aucune_annonce()
    {
        var engine = new ProximityEngine(new ProximitySettings(), startTime: 0);
        Assert.Equal(ProximityState.Recherche, engine.Evaluate(1).Etat);
        Assert.Equal(ProximityState.Perdu, engine.Evaluate(6).Etat);
    }

    [Fact]
    public void Premieres_annonces_donnent_PROCHE()
    {
        var ticks = Replay(Assis(), 30);
        Assert.Equal(ProximityState.Proche, ticks[^1].Snap.Etat);
    }

    [Theory]
    [InlineData(0.5)]
    [InlineData(1.5)] // cadence reelle observee avec l'APK 1.0 : une annonce toutes les ~1,5 s
    public void Assis_avec_creux_isoles_jamais_LOIN(double cadence)
    {
        var ticks = Replay(Assis(), 180, cadence);
        Assert.DoesNotContain(ticks, x => x.Snap.Decision == Decision.Loin);
        Assert.DoesNotContain(ticks, x => x.Snap.Etat == ProximityState.Perdu);
        Assert.Equal(ProximityState.Proche, ticks[^1].Snap.Etat);
    }

    [Fact]
    public void Depart_detecte_LOIN_apres_la_fin_du_depart_et_pas_avant()
    {
        var ticks = Replay(Depart(), 110);
        Assert.DoesNotContain(ticks.Where(x => x.T < 60), x => x.Snap.Decision == Decision.Loin);
        double? loin = FirstTime(ticks, s => s.Decision == Decision.Loin);
        Assert.NotNull(loin);
        Assert.InRange(loin!.Value - 60, 3, 20);
        Assert.Equal(ProximityState.Loin, ticks[^1].Snap.Etat);
    }

    [Fact]
    public void La_tendance_descendante_raccourcit_la_confirmation()
    {
        // Descente progressive : p75 sous Loin pendant que la pente est encore visible
        // (un saut instantané -60→-90 ne laisse plus de pente une fois la fenêtre p75 remplie).
        var avec = new ProximitySettings
        {
            EntreeProche = -55, SortieProche = -58, Loin = -70,
            FenetreSec = 3, ConfirmLoinSec = 10, ConfirmTendanceSec = 2, PenteTendance = -1.5,
        };
        var sans = new ProximitySettings
        {
            EntreeProche = -55, SortieProche = -58, Loin = -70,
            FenetreSec = 3, ConfirmLoinSec = 10, ConfirmTendanceSec = 2, PenteTendance = -50,
        };

        static double? Descent(double t)
        {
            if (t < 8) return -56;
            double rssi = -56 - (t - 8) * 4; // ~−4 dB/s
            return rssi < -95 ? -95 : Math.Round(rssi);
        }

        var ticksAvec = Replay(Descent, 40, sampleEvery: 0.25, settings: avec);
        var ticksSans = Replay(Descent, 40, sampleEvery: 0.25, settings: sans);

        double tAvec = FirstTime(ticksAvec, s => s.Decision == Decision.Loin)!.Value;
        double tSans = FirstTime(ticksSans, s => s.Decision == Decision.Loin)!.Value;
        Assert.True(tAvec < tSans - 1.5, $"avec tendance {tAvec}, sans {tSans}");
        Assert.Contains(ticksAvec, x => x.Snap.TendanceDescendante && x.Snap.ConfirmRequis <= 2.01);
    }

    [Fact]
    public void Retour_apres_LOIN_repasse_PROCHE()
    {
        var assis = Assis(7);
        double? Signal(double t)
        {
            if (t < 30) return assis(t);
            if (t < 38) return Math.Round(-62 - (t - 30) / 8.0 * 28);
            if (t < 70) return -90;
            return assis(t);
        }
        var ticks = Replay(Signal, 110);
        Assert.Contains(ticks, x => x.Snap.Decision == Decision.Loin);
        double? retour = FirstTime(ticks.Where(x => x.T > 70).ToList(), s => s.Etat == ProximityState.Proche);
        Assert.NotNull(retour);
        Assert.InRange(retour!.Value - 70, 0, 8);
        Assert.Equal(ProximityState.Proche, ticks[^1].Snap.Etat);
    }

    [Fact]
    public void Silence_apres_PROCHE_donne_PERDU_avec_decision_LOIN()
    {
        // Accord 10/12 : pas de signal = LOIN (verrouillage côté ActionController si seenClose).
        var assis = Assis(3);
        var ticks = Replay(t => t < 30 ? assis(t) : null, 70);
        double perdu = FirstTime(ticks, s => s.Etat == ProximityState.Perdu)!.Value;
        Assert.InRange(perdu, 30 + 8, 30 + 9.5);
        Assert.Equal(Decision.Loin, ticks.First(x => x.T >= perdu).Snap.Decision);
        Assert.Equal(ProximityState.Perdu, ticks[^1].Snap.Etat);
        Assert.Equal(Decision.Loin, ticks[^1].Snap.Decision);
    }

    [Fact]
    public void Hysteresis_proche_et_hesitant_sans_LOIN()
    {
        // Défauts prudents : entrée -72, sortie -78, LOIN -88
        var ticks = Replay(t => t < 20 ? -62 : t < 50 ? -74 : -80, 80, 0.5);
        // -74 : au-dessus de l'entrée (-72) encore ? non → mais on était PROCHE : reste tant que ≥ sortie
        Assert.Equal(ProximityState.Proche, ticks.First(x => x.T == 45).Snap.Etat);
        // -80 : sous la sortie PROCHE (-78) mais au-dessus de LOIN (-88) => HÉSITANT, jamais LOIN
        Assert.Equal(ProximityState.Hesitant, ticks[^1].Snap.Etat);
        Assert.DoesNotContain(ticks, x => x.Snap.Decision == Decision.Loin);
    }

    [Fact]
    public void Hesitant_depuis_le_depart_ne_devient_pas_PROCHE_en_zone_intermediaire()
    {
        // Entre sortie (-78) et entrée (-72) : HÉSITANT
        var ticks = Replay(_ => -75, 40);
        Assert.Equal(ProximityState.Hesitant, ticks[^1].Snap.Etat);
    }

    [Fact]
    public void Statistiques_et_compteurs()
    {
        var ticks = Replay(_ => -64, 20, 0.5);
        var s = ticks[^1].Snap;
        Assert.Equal(-64, s.Min);
        Assert.Equal(-64, s.Max);
        Assert.Equal(0, s.EcartType!.Value, 6);
        Assert.InRange(s.AnnoncesParSec, 1.9, 2.1);
        Assert.True(s.Total >= 40);
    }

    [Fact]
    public void Series_graphe_et_historique_disponibles()
    {
        var engine = new ProximityEngine(new ProximitySettings(), 0);
        for (double t = 0; t <= 20; t += 0.5)
        {
            engine.AddSample(t, -62 + (t % 3));
            engine.Evaluate(t);
        }
        Assert.NotEmpty(engine.GetSeries(20, 60));
        Assert.NotEmpty(engine.GetHistory(20, 60));
        Assert.All(engine.GetHistory(20, 60), p => Assert.True(p.Haut >= p.Bas));
    }
}
