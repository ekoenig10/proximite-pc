namespace ProximitePC.Engine;

/// <summary>Étapes du calibrage personnel (≤ 2 m = PROCHE ; LOIN au-delà d'environ 5 m).</summary>
public enum CalibrationStep { Colle = 0, DeuxMetres = 1, CinqMetres = 2, DixMetres = 3 }

public sealed record StepStats(CalibrationStep Step, int N, double P10, double P25, double P50, double P90)
{
    public static StepStats From(CalibrationStep step, IReadOnlyList<double> raw)
    {
        var v = HampelFilter.Filter(raw);
        if (v.Length == 0) v = raw.ToArray();
        if (v.Length == 0) return new StepStats(step, 0, double.NaN, double.NaN, double.NaN, double.NaN);
        return new StepStats(step, v.Length,
            Stats.Quantile(v, 0.10), Stats.Quantile(v, 0.25), Stats.Quantile(v, 0.50), Stats.Quantile(v, 0.90));
    }
}

public sealed record CalibrationResult(
    IReadOnlyList<StepStats> Steps,
    ProximitySettings Proposed,
    IReadOnlyList<string> Warnings);

/// <summary>
/// Calibrage : collé, 2 m, 5 m, 10 m.
/// Objectif : tout ce qui est à 2 m ou moins reste PROCHE ; LOIN seulement au-delà d'environ 5 m.
///  - EntreeProche = p10 « 2 m » (même les creux à 2 m restent au-dessus du seuil d'entrée) ;
///  - SortieProche = EntreeProche - 5 dB ;
///  - Loin = milieu entre p10 « 2 m » et p90 « 5 m », plafonné à Sortie - 8 dB et ≤ -82 dBm.
/// </summary>
public static class Calibrator
{
    public const int MinSamplesPerStep = 8;
    /// <summary>Plafond de prudence : un seuil LOIN plus fort (moins négatif) que ça est trop serré pour un bureau.</summary>
    public const double LoinPrudentMax = -82;

    public static string StepTitle(CalibrationStep s) => s switch
    {
        CalibrationStep.Colle => "Téléphone collé au PC",
        CalibrationStep.DeuxMetres => "Debout à 2 mètres du PC",
        CalibrationStep.CinqMetres => "Debout à environ 5 mètres",
        _ => "Debout à environ 10 mètres (ou hors de portée claire)",
    };

    public static CalibrationResult Compute(
        IReadOnlyDictionary<CalibrationStep, List<double>> samples,
        ProximitySettings current)
    {
        var steps = new List<StepStats>();
        var warnings = new List<string>();
        foreach (CalibrationStep s in Enum.GetValues<CalibrationStep>())
        {
            samples.TryGetValue(s, out var raw);
            var st = StepStats.From(s, raw ?? new List<double>());
            steps.Add(st);
            if (st.N < MinSamplesPerStep)
                warnings.Add($"{StepTitle(s)} : seulement {st.N} mesure(s) (minimum {MinSamplesPerStep}).");
        }

        var proposed = current.Clone();
        var colle = steps[(int)CalibrationStep.Colle];
        var deux = steps[(int)CalibrationStep.DeuxMetres];
        var cinq = steps[(int)CalibrationStep.CinqMetres];
        var dix = steps[(int)CalibrationStep.DixMetres];

        if (deux.N >= MinSamplesPerStep && cinq.N >= MinSamplesPerStep)
        {
            // ≤ 2 m = PROCHE : le p10 à 2 m doit rester au-dessus du seuil d'entrée.
            double entree = Math.Floor(deux.P10);
            double sortie = entree - 5;
            // LOIN au-delà ~5 m : entre le bas de la distribution à 2 m et le haut à 5 m.
            double loin = Math.Round((deux.P10 + cinq.P90) / 2.0);
            loin = Math.Min(loin, sortie - 8);
            loin = Math.Min(loin, LoinPrudentMax);

            proposed.EntreeProche = Math.Clamp(entree, -90, -40);
            proposed.SortieProche = Math.Clamp(sortie, -100, proposed.EntreeProche - 3);
            proposed.Loin = Math.Clamp(loin, -110, Math.Min(proposed.SortieProche - 6, LoinPrudentMax));
            proposed.ConfirmLoinSec = Math.Max(proposed.ConfirmLoinSec, 8);
            proposed.ConfirmTendanceSec = Math.Min(proposed.ConfirmTendanceSec, proposed.ConfirmLoinSec);
            proposed.ConfirmTendanceSec = Math.Max(proposed.ConfirmTendanceSec, 5);

            if (cinq.P90 >= deux.P10 - 2)
                warnings.Add("Les distributions « 2 m » et « 5 m » se chevauchent fortement : éloignez-vous davantage à 5 m, ou refaites la mesure.");
            if (colle.N >= MinSamplesPerStep && colle.P50 < proposed.EntreeProche)
                warnings.Add($"La médiane « collé » ({colle.P50:0} dBm) est sous l'entrée PROCHE proposée ({proposed.EntreeProche:0} dBm) : mesures incohérentes.");
            if (dix.N >= MinSamplesPerStep && dix.P50 > proposed.Loin)
                warnings.Add($"À 10 m la médiane ({dix.P50:0} dBm) n'est pas sous le seuil LOIN ({proposed.Loin:0} dBm) : le départ lointain peut être lent.");
            if (proposed.Loin > LoinPrudentMax)
                warnings.Add($"Seuil LOIN plafonné à {LoinPrudentMax:0} dBm pour éviter les faux verrouillages au bureau.");
        }
        else
        {
            warnings.Add("Mesures « 2 m » et « 5 m » insuffisantes : seuils inchangés (conservez les valeurs prudentes par défaut).");
        }

        var err = proposed.Validate();
        if (err is not null)
        {
            warnings.Add("Seuils proposés incohérents (" + err + ") : seuils inchangés.");
            proposed = current.Clone();
        }
        return new CalibrationResult(steps, proposed, warnings);
    }
}
