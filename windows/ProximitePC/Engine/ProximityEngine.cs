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
    int HampelRejects = 0,
    /// <summary>Raison lisible quand Decision=LOIN (silence ou p75 intermittent).</summary>
    string? RaisonLoin = null);

/// <summary>Horloge monotone en secondes (independante de l'heure murale).</summary>
public static class MonoClock
{
    public static double Now => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
}

/// <summary>
/// Moteur de proximite : Hampel + p75, retour PROCHE quasi immédiat (1 annonce ≥ entrée après LOIN),
/// confirmation LOIN sur p75 &lt; seuil Loin pendant ConfirmLoinSec (annonces intermittentes OK),
/// silence ≥ PerduApresSec → décision LOIN si le téléphone a déjà été vu PROCHE.
/// Thread-safe.
/// </summary>
public sealed class ProximityEngine
{
    public const double RetentionSec = 120.0;
    public const double RechercheSec = 5.0;
    public const double FastProcheWindowSec = 2.0;
    /// <summary>1re annonce authentifiée au-dessus de l'entrée suffit pour revenir PROCHE depuis LOIN.</summary>
    public const int FastProcheMinCount = 1;
    /// <summary>Historique (doc) : ancien min. d'échantillons ; plus exigé pour confirmer LOIN.</summary>
    public const int MinLoinSamples = 6;
    /// <summary>Historique (doc) : ancienne couverture minimale ; plus exigée.</summary>
    public const double MinLoinCoverageSec = 4.5;
    /// <summary>Historique : ancien max trou ; un trou n'annule plus la confirmation LOIN.</summary>
    public const double MaxGapInWindowSec = 1.5;
    /// <summary>Garde « PROCHE récent » : clôture LOIN exige aussi p75 &lt; Loin (pas un creux isolé).</summary>
    public const double RecentProcheGuardSec = 60.0;
    /// <summary>
    /// Trou BLE Windows (~2 s) téléphone collé : ne pas traiter comme LOIN.
    /// Silence plus long seulement si la dernière annonce était encore PROCHE.
    /// </summary>
    public const double MinSilenceWhenLastWasProcheSec = 6.0;

    private readonly object _lock = new();
    private readonly List<(double T, double Rssi)> _samples = new();
    private readonly List<EstimatePoint> _history = new();
    private ProximitySettings _s;
    private readonly double _t0;
    private double? _lastT;
    private double? _lastRssi;
    private long _total;
    private Decision _decision = Decision.Hesitant;
    private double? _belowSince;
    private double? _confirmNeeded;
    private double? _lastProcheT;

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
            _lastRssi = null;
            _total = 0;
            _decision = Decision.Hesitant;
            _belowSince = null;
            _confirmNeeded = null;
            _lastProcheT = null;
        }
    }

    /// <summary>
    /// Après veille / trou de minuteur : le temps passé endormi n'est pas du silence téléphone.
    /// Remet l'horloge de silence et annule une confirmation LOIN en cours ; conserve _lastProcheT.
    /// </summary>
    public void IgnoreSleepSilence(double now)
    {
        lock (_lock)
        {
            if (_lastT is not null)
                _lastT = now;
            _belowSince = null;
            _confirmNeeded = null;
        }
    }

    /// <summary>Ajoute une mesure RSSI issue d'une annonce AUTHENTIFIEE.</summary>
    public void AddSample(double t, double rssi)
    {
        lock (_lock)
        {
            _samples.Add((t, rssi));
            _lastT = _lastT is null ? t : Math.Max(_lastT.Value, t);
            _lastRssi = rssi;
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
            double perduNeed = s.PerduApresSec;
            if (_lastRssi is not null && _lastRssi.Value >= s.EntreeProche)
                perduNeed = Math.Max(perduNeed, MinSilenceWhenLastWasProcheSec);
            bool absent = _lastT is null || silence > perduNeed;

            // Fenêtre glissante ConfirmLoinSec : p75 des annonces authentifiées reçues (trous ignorés).
            double confirmWin = Math.Max(s.ConfirmLoinSec, s.FenetreSec);
            var cT = new List<double>();
            var cV = new List<double>();
            foreach (var (t, r) in _samples)
            {
                if (now - t <= confirmWin && t <= now + 0.001)
                {
                    cT.Add(t);
                    cV.Add(r);
                }
            }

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
            }

            double? p75Loin = null;
            if (cV.Count > 0)
            {
                var cFlags = HampelFilter.Outliers(cV);
                var loinVals = new List<double>();
                for (int i = 0; i < cV.Count; i++)
                {
                    if (!cFlags[i]) loinVals.Add(cV[i]);
                }
                if (loinVals.Count == 0) loinVals = cV;
                // Affichage / hystérésis : médiane ; décision LOIN : p75.
                bas = Stats.Median(loinVals);
                p75Loin = Stats.Quantile(loinVals, ProximitySettings.QuantileHaut);

                if (!absent)
                {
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
            }

            bool trendDown = pente is not null && pente.Value <= s.PenteTendance;
            bool recherche = _lastT is null && now - _t0 <= RechercheSec;
            bool sousLoin = false;
            double elapsed = 0, needed = s.ConfirmLoinSec;
            string? raisonLoin = null;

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

            // Retour PROCHE : p75 fenêtre affichage ≥ entrée ; depuis LOIN, 1 annonce forte suffit.
            bool goProche = !absent && (
                (haut is not null && haut.Value >= s.EntreeProche) ||
                (_decision == Decision.Loin && fastProche));

            if (!recherche)
            {
                if (absent)
                {
                    // Silence ≥ PerduApresSec : décision LOIN si déjà vu PROCHE (sinon Hésitant).
                    // Un trou n'est pas une RAZ : on ne touche pas _belowSince ici de façon bloquante.
                    if (_lastProcheT is not null)
                    {
                        _decision = Decision.Loin;
                        double sil = silence ?? s.PerduApresSec;
                        raisonLoin =
                            $"LOIN confirmé : silence {sil:0.0} s sans annonce authentifiée";
                    }
                    _belowSince = null;
                    _confirmNeeded = null;
                }
                else if (goProche)
                {
                    _decision = Decision.Proche;
                    _belowSince = null;
                    _confirmNeeded = null;
                    _lastProcheT = now;
                }
                else
                {
                    // p75 des annonces reçues sur ConfirmLoinSec (fenêtre glissante).
                    // Absence partielle = pas de remise à zéro (le timer continue).
                    bool p75SousLoin = p75Loin is not null && p75Loin.Value < s.Loin;

                    if (p75SousLoin)
                    {
                        // Plus de garde « pente obligatoire si PROCHE récent » : p75 &lt; Loin
                        // sur ConfirmLoinSec suffit (trous autorisés). La pente raccourcit seulement.
                        sousLoin = true;
                        if (_belowSince is null)
                        {
                            _belowSince = now;
                            _confirmNeeded = trendDown ? s.ConfirmTendanceSec : s.ConfirmLoinSec;
                        }
                        else if (trendDown && (_confirmNeeded ?? s.ConfirmLoinSec) > s.ConfirmTendanceSec)
                        {
                            // La pente peut raccourcir une confirm déjà ouverte (pas l'allonger).
                            _confirmNeeded = s.ConfirmTendanceSec;
                        }
                        elapsed = now - _belowSince.Value;
                        needed = _confirmNeeded ?? s.ConfirmLoinSec;
                        if (elapsed >= needed)
                        {
                            _decision = Decision.Loin;
                            raisonLoin =
                                $"LOIN confirmé : p75 {p75Loin!.Value:0} < seuil loin {s.Loin:0} " +
                                $"sur {needed:0.#} s (annonces intermittentes)";
                        }
                        else if (_decision == Decision.Proche)
                            _decision = Decision.Hesitant;
                    }
                    else if (p75Loin is null)
                    {
                        // Trou court (&lt; PerduApresSec) : conserver la confirmation en cours.
                        if (_belowSince is not null)
                        {
                            sousLoin = true;
                            elapsed = now - _belowSince.Value;
                            needed = _confirmNeeded ?? s.ConfirmLoinSec;
                            if (_decision == Decision.Proche)
                                _decision = Decision.Hesitant;
                        }
                        else if (_decision == Decision.Proche && haut is not null && haut.Value < s.SortieProche)
                        {
                            _decision = Decision.Hesitant;
                        }
                    }
                    else
                    {
                        // p75 ≥ Loin : signal pas assez faible → RAZ confirmation (sauf déjà LOIN).
                        _belowSince = null;
                        _confirmNeeded = null;
                        if (_decision == Decision.Proche && haut is not null && haut.Value < s.SortieProche)
                            _decision = Decision.Hesitant;
                        // Decision.Loin conserve l'hystérésis jusqu'à goProche.
                    }
                }
            }

            if (_decision == Decision.Proche)
                _lastProcheT = now;

            if (_decision == Decision.Loin && raisonLoin is null)
            {
                if (absent && silence is not null)
                    raisonLoin = $"LOIN confirmé : silence {silence.Value:0.0} s sans annonce authentifiée";
                else if (p75Loin is not null)
                    raisonLoin =
                        $"LOIN confirmé : p75 {p75Loin.Value:0} < seuil loin {s.Loin:0} " +
                        $"sur {needed:0.#} s (annonces intermittentes)";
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
            else if (haut is not null)
                _history.Add(new EstimatePoint(now, haut.Value, haut.Value));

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
                TendanceDescendante: trendDown,
                HampelRejects: hampelRejects,
                RaisonLoin: raisonLoin);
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
