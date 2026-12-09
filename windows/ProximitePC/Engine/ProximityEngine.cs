using System.Diagnostics;

namespace ProximitePC.Engine;

/// <summary>Etat affiche.</summary>
public enum ProximityState { Recherche, Proche, Hesitant, Loin, Perdu }

/// <summary>Decision interne (machine a etats a hysteresis).</summary>
public enum Decision { Proche, Hesitant, Loin }

public readonly record struct RssiPoint(double T, double Rssi, bool Outlier);

public readonly record struct EstimatePoint(double T, double Haut, double Bas);

public sealed record EngineSnapshot(
    double Now,
    ProximityState Etat,
    Decision Decision,
    double? Haut,
    double? Bas,
    double? Pente,
    double? Dernier,
    double? SilenceSec,
    int AnnoncesFenetre,
    double AnnoncesParSec,
    double? Min,
    double? Max,
    double? Moyenne,
    double? EcartType,
    int Echantillons,
    long Total,
    bool SousLoin,
    double ConfirmEcoule,
    double ConfirmRequis,
    bool TendanceDescendante);

/// <summary>Horloge monotone en secondes (independante de l'heure murale).</summary>
public static class MonoClock
{
    public static double Now => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
}

/// <summary>
/// Moteur de proximite : filtre de Hampel, estimateurs par quantiles (p75 pour la proximite,
/// p30 pour la decision LOIN), pente de Theil-Sen, machine a etats PROCHE / HESITANT / LOIN
/// et detection PERDU (absence d'annonce authentifiee).
/// Aucune action systeme ici : mesure et decision uniquement. Thread-safe.
/// </summary>
public sealed class ProximityEngine
{
    public const double RetentionSec = 120.0;
    public const double RechercheSec = 5.0;
    public const double TrendWindowSec = 6.0;
    public const int TrendMinPoints = 4;

    private readonly object _lock = new();
    private readonly List<(double T, double Rssi)> _samples = new();
    private readonly List<EstimatePoint> _history = new();
    private ProximitySettings _s;
    private readonly double _t0;
    private double? _lastT;
    private long _total;
    private Decision _decision = Decision.Hesitant;
    private double? _belowSince;

    public ProximityEngine(ProximitySettings settings, double? startTime = null)
    {
        _s = settings.Clone();
        _t0 = startTime ?? MonoClock.Now;
    }

    public void UpdateSettings(ProximitySettings settings)
    {
        lock (_lock) _s = settings.Clone();
    }

    public Decision CurrentDecision
    {
        get { lock (_lock) return _decision; }
    }

    /// <summary>Repart de zero (changement de source, nouvelle cle...).</summary>
    public void Reset()
    {
        lock (_lock)
        {
            _samples.Clear();
            _history.Clear();
            _lastT = null;
            _total = 0;
            _decision = Decision.Hesitant;
            _belowSince = null;
        }
    }

    /// <summary>Ajoute une mesure RSSI issue d'une annonce AUTHENTIFIEE.</summary>
    public void AddSample(double t, double rssi)
    {
        lock (_lock)
        {
            _samples.Add((t, rssi));
            _lastT = _lastT is null ? t : Math.Max(_lastT.Value, t);
            _total++;
        }
    }

    public EngineSnapshot Evaluate(double now)
    {
        lock (_lock)
        {
            Prune(now);
            var s = _s;

            double? silence = _lastT is null ? null : now - _lastT.Value;
            bool absent = _lastT is null || silence > s.PerduApresSec;

            // Fenetre d'estimation
            var wT = new List<double>();
            var wV = new List<double>();
            foreach (var (t, r) in _samples)
            {
                if (now - t <= s.FenetreSec && t <= now + 0.001)
                {
                    wT.Add(t);
                    wV.Add(r);
                }
            }

            double? haut = null, bas = null, pente = null;
            if (!absent && wV.Count > 0)
            {
                // Hampel uniquement pour l'estimation HAUTE (presence) : rejette les creux
                // isoles dus au corps/main. Le quantile BAS et la tendance utilisent les
                // mesures brutes, sinon un vrai depart serait traite comme une serie d'outliers.
                var flags = HampelFilter.Outliers(wV);
                var hautVals = new List<double>();
                for (int i = 0; i < wV.Count; i++)
                    if (!flags[i]) hautVals.Add(wV[i]);
                if (hautVals.Count == 0) hautVals = wV;

                haut = Stats.Quantile(hautVals, ProximitySettings.QuantileHaut);
                bas = Stats.Quantile(wV, ProximitySettings.QuantileBas);

                // Tendance : difference de medianes entre fenetre recente (0-2,5 s) et
                // anterieure (2,5-7,5 s), convertie en dB/s. Plus fiable qu'un Theil-Sen
                // pur sur un saut brutal (majorite de pentes nulles intra-plateau).
                var recent = new List<double>();
                var before = new List<double>();
                foreach (var (t, r) in _samples)
                {
                    double age = now - t;
                    if (age <= 2.5) recent.Add(r);
                    else if (age <= 7.5) before.Add(r);
                }
                if (recent.Count >= 2 && before.Count >= 2)
                    pente = (Stats.Median(recent) - Stats.Median(before)) / 5.0;
            }

            bool trendDown = pente is not null && pente.Value <= s.PenteTendance;
            bool recherche = _lastT is null && now - _t0 <= RechercheSec;
            bool sousLoin = false;
            double elapsed = 0, needed = s.ConfirmLoinSec;

            if (!recherche)
            {
                // LOIN prioritaire : le quantile bas (et la tendance) detectent un depart
                // meme si le quantile haut reste eleve a cause de pics multipath.
                sousLoin = absent || (bas is not null && bas.Value < s.Loin);
                if (sousLoin)
                {
                    _belowSince ??= now;
                    elapsed = now - _belowSince.Value;
                    needed = (!absent && trendDown) ? s.ConfirmTendanceSec : s.ConfirmLoinSec;
                    if (elapsed >= needed) _decision = Decision.Loin;
                    else if (_decision == Decision.Proche) _decision = Decision.Hesitant;
                }
                else if (!absent && haut is not null && haut.Value >= s.EntreeProche)
                {
                    _decision = Decision.Proche;
                    _belowSince = null;
                }
                else
                {
                    _belowSince = null;
                    if (_decision == Decision.Proche && haut is not null && haut.Value < s.SortieProche)
                        _decision = Decision.Hesitant;
                    // LOIN reste LOIN tant que l'estimation haute n'a pas retrouve EntreeProche
                }
            }

            ProximityState etat = recherche ? ProximityState.Recherche
                : absent ? ProximityState.Perdu
                : _decision switch
                {
                    Decision.Proche => ProximityState.Proche,
                    Decision.Loin => ProximityState.Loin,
                    _ => ProximityState.Hesitant,
                };

            if (haut is not null && bas is not null)
            {
                _history.Add(new EstimatePoint(now, haut.Value, bas.Value));
            }

            // Statistiques sur toute la retention
            var all = new List<double>(_samples.Count);
            int in10 = 0;
            foreach (var (t, r) in _samples)
            {
                all.Add(r);
                if (now - t <= 10) in10++;
            }

            return new EngineSnapshot(
                Now: now,
                Etat: etat,
                Decision: _decision,
                Haut: haut,
                Bas: bas,
                Pente: pente,
                Dernier: _samples.Count > 0 ? _samples[^1].Rssi : null,
                SilenceSec: silence,
                AnnoncesFenetre: wV.Count,
                AnnoncesParSec: in10 / 10.0,
                Min: all.Count > 0 ? all.Min() : null,
                Max: all.Count > 0 ? all.Max() : null,
                Moyenne: all.Count > 0 ? Stats.Mean(all) : null,
                EcartType: all.Count > 1 ? Stats.StdDev(all) : null,
                Echantillons: all.Count,
                Total: _total,
                SousLoin: sousLoin,
                ConfirmEcoule: elapsed,
                ConfirmRequis: needed,
                TendanceDescendante: trendDown);
        }
    }

    private void Prune(double now)
    {
        int n = 0;
        while (n < _samples.Count && now - _samples[n].T > RetentionSec) n++;
        if (n > 0) _samples.RemoveRange(0, n);
        n = 0;
        while (n < _history.Count && now - _history[n].T > RetentionSec) n++;
        if (n > 0) _history.RemoveRange(0, n);
    }

    /// <summary>Mesures brutes des <paramref name="span"/> dernieres secondes, avec marquage Hampel.</summary>
    public RssiPoint[] GetSeries(double now, double span)
    {
        lock (_lock)
        {
            var pts = _samples.Where(p => now - p.T <= span).ToList();
            var flags = HampelFilter.Outliers(pts.Select(p => p.Rssi).ToList());
            var res = new RssiPoint[pts.Count];
            for (int i = 0; i < pts.Count; i++) res[i] = new RssiPoint(pts[i].T, pts[i].Rssi, flags[i]);
            return res;
        }
    }

    /// <summary>Courbes filtrees (p75 / p30) des <paramref name="span"/> dernieres secondes.</summary>
    public EstimatePoint[] GetHistory(double now, double span)
    {
        lock (_lock) return _history.Where(p => now - p.T <= span).ToArray();
    }
}
