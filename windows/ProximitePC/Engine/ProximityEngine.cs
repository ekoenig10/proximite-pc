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
    bool TendanceDescendante,
    int HampelRejects = 0);

/// <summary>Horloge monotone en secondes (independante de l'heure murale).</summary>
public static class MonoClock
{
    public static double Now => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
}

/// <summary>
/// Moteur de proximite : Hampel + quantiles, retour PROCHE rapide (2 annonces &gt; entree en &lt; 2 s),
/// confirmation LOIN ~4–5 s, jamais de LOIN « a 2 m » (seuils dBm a part).
/// Thread-safe.
/// </summary>
public sealed class ProximityEngine
{
    public const double RetentionSec = 120.0;
    public const double RechercheSec = 5.0;
    public const double FastProcheWindowSec = 2.0;
    public const int FastProcheMinCount = 2;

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
            int hampelRejects = 0;
            if (!absent && wV.Count > 0)
            {
                var flags = HampelFilter.Outliers(wV);
                var hautVals = new List<double>();
                for (int i = 0; i < wV.Count; i++)
                {
                    if (flags[i]) hampelRejects++;
                    else hautVals.Add(wV[i]);
                }
                if (hautVals.Count == 0) hautVals = wV;

                haut = Stats.Quantile(hautVals, ProximitySettings.QuantileHaut);

                // LOIN : fenêtre courte (≤ 2 s) pour ne pas diluer un départ dans d'anciennes mesures fortes.
                double loinWin = Math.Min(2.0, s.FenetreSec);
                var loinV = new List<double>();
                foreach (var (t, r) in _samples)
                    if (now - t <= loinWin && t <= now + 0.001) loinV.Add(r);
                if (loinV.Count == 0) loinV = wV;
                bas = Stats.Quantile(loinV, ProximitySettings.QuantileBas);

                // Tendance : médiane récente (0–1,5 s) vs plateau antérieur (4–8 s),
                // pour que la pente reste négative juste après une chute (avant que la
                // fenêtre « before » ne se remplisse aussi de valeurs faibles).
                var recent = new List<double>();
                var before = new List<double>();
                foreach (var (t, r) in _samples)
                {
                    double age = now - t;
                    if (age <= 1.5) recent.Add(r);
                    else if (age is > 4 and <= 8) before.Add(r);
                }
                if (recent.Count >= 2 && before.Count >= 2)
                    pente = (Stats.Median(recent) - Stats.Median(before)) / 5.0;
            }

            bool trendDown = pente is not null && pente.Value <= s.PenteTendance;
            bool recherche = _lastT is null && now - _t0 <= RechercheSec;
            bool sousLoin = false;
            double elapsed = 0, needed = s.ConfirmLoinSec;

            // Retour PROCHE rapide : ≥ 2 annonces authentifiées ≥ entrée en < 2 s.
            int fastProcheHits = 0;
            if (!absent)
            {
                foreach (var (t, r) in _samples)
                {
                    if (now - t <= FastProcheWindowSec && r >= s.EntreeProche)
                        fastProcheHits++;
                }
            }
            bool fastProche = fastProcheHits >= FastProcheMinCount;

            if (!recherche)
            {
                sousLoin = absent || (bas is not null && bas.Value < s.Loin);
                if (sousLoin && !fastProche)
                {
                    _belowSince ??= now;
                    elapsed = now - _belowSince.Value;
                    needed = (!absent && trendDown) ? s.ConfirmTendanceSec : s.ConfirmLoinSec;
                    if (elapsed >= needed) _decision = Decision.Loin;
                    else if (_decision == Decision.Proche) _decision = Decision.Hesitant;
                }
                else if (fastProche || (!absent && haut is not null && haut.Value >= s.EntreeProche))
                {
                    _decision = Decision.Proche;
                    _belowSince = null;
                }
                else
                {
                    _belowSince = null;
                    if (_decision == Decision.Proche && haut is not null && haut.Value < s.SortieProche)
                        _decision = Decision.Hesitant;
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
                _history.Add(new EstimatePoint(now, haut.Value, bas.Value));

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
                SousLoin: sousLoin && !fastProche,
                ConfirmEcoule: elapsed,
                ConfirmRequis: needed,
                TendanceDescendante: trendDown,
                HampelRejects: hampelRejects);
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

    public EstimatePoint[] GetHistory(double now, double span)
    {
        lock (_lock) return _history.Where(p => now - p.T <= span).ToArray();
    }
}
