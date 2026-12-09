namespace ProximitePC.Engine;

public enum CalibrationStep { Colle = 0, Assis = 1, UnMetre = 2, DeuxMetres = 3 }

public sealed record StepStats(CalibrationStep Step, int N, double P10, double P25, double P50, double P90)
{
    public static StepStats From(CalibrationStep step, IReadOnlyList<double> raw)
    {
        // Les points aberrants (Hampel) ne font pas partie de la distribution retenue.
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
/// Calibrage personnel : 4 mesures (colle, assis, debout a 1 m, debout a 2 m).
/// Seuils proposes :
///  - EntreeProche = p25 « assis » (assis au bureau, on doit etre PROCHE) ;
///  - SortieProche = EntreeProche - 4 dB (hysteresis) ;
///  - Loin = milieu entre p10 « assis » et p90 « 1 m », plafonne a SortieProche - 3 dB.
/// L'utilisateur valide avant application.
/// </summary>
public static class Calibrator
{
    public const int MinSamplesPerStep = 8;

    public static string StepTitle(CalibrationStep s) => s switch
    {
        CalibrationStep.Colle => "Téléphone collé au PC",
        CalibrationStep.Assis => "Assis au bureau, téléphone à portée de main",
        CalibrationStep.UnMetre => "Debout à 1 mètre du PC",
        _ => "Debout à 2 mètres du PC",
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
        var assis = steps[(int)CalibrationStep.Assis];
        var un = steps[(int)CalibrationStep.UnMetre];
        var deux = steps[(int)CalibrationStep.DeuxMetres];

        if (assis.N >= MinSamplesPerStep && un.N >= MinSamplesPerStep)
        {
            double entree = Math.Round(assis.P25);
            double sortie = entree - 4;
            double loin = Math.Round((assis.P10 + un.P90) / 2.0);
            loin = Math.Min(loin, sortie - 3);

            proposed.EntreeProche = Math.Clamp(entree, -90, -40);
            proposed.SortieProche = Math.Clamp(sortie, -95, proposed.EntreeProche - 2);
            proposed.Loin = Math.Clamp(loin, -105, proposed.SortieProche - 2);

            if (un.P90 >= assis.P10)
                warnings.Add("Les distributions « assis » et « 1 m » se chevauchent : la séparation sera peu fiable. Refaites la mesure ou rapprochez la position assise.");
            if (deux.N >= MinSamplesPerStep && deux.P50 >= proposed.Loin)
                warnings.Add($"La médiane à 2 m ({deux.P50:0} dBm) n'est pas sous le seuil LOIN proposé ({proposed.Loin:0} dBm) : le départ risque de ne pas être détecté.");
        }
        else
        {
            warnings.Add("Mesures « assis » et « 1 m » insuffisantes : seuils inchangés.");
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
