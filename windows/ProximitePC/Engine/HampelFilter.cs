namespace ProximitePC.Engine;

/// <summary>
/// Filtre de Hampel : un point est une valeur aberrante s'il s'ecarte de la mediane locale
/// de plus de <c>nSigmas</c> x 1,4826 x MAD (ecart absolu median).
/// Le MAD est plafonne par le bas (<c>minSigma</c>) pour ne pas rejeter un signal tres stable.
/// </summary>
public static class HampelFilter
{
    public const double MadToSigma = 1.4826;

    /// <summary>Retourne, pour chaque point, true si c'est une valeur aberrante.</summary>
    public static bool[] Outliers(IReadOnlyList<double> x, int halfWindow = 3, double nSigmas = 3.0, double minSigma = 1.0)
    {
        int n = x.Count;
        var flags = new bool[n];
        if (n < 5) return flags; // trop peu de points pour juger
        var win = new List<double>(2 * halfWindow + 1);
        for (int i = 0; i < n; i++)
        {
            win.Clear();
            int lo = Math.Max(0, i - halfWindow);
            int hi = Math.Min(n - 1, i + halfWindow);
            for (int j = lo; j <= hi; j++) win.Add(x[j]);
            double med = Stats.Median(win);
            for (int j = 0; j < win.Count; j++) win[j] = Math.Abs(win[j] - med);
            double mad = Stats.Median(win);
            double sigma = Math.Max(MadToSigma * mad, minSigma);
            flags[i] = Math.Abs(x[i] - med) > nSigmas * sigma;
        }
        return flags;
    }

    /// <summary>Valeurs sans les points aberrants.</summary>
    public static double[] Filter(IReadOnlyList<double> x, int halfWindow = 3, double nSigmas = 3.0, double minSigma = 1.0)
    {
        var flags = Outliers(x, halfWindow, nSigmas, minSigma);
        var res = new List<double>(x.Count);
        for (int i = 0; i < x.Count; i++)
            if (!flags[i]) res.Add(x[i]);
        return res.ToArray();
    }
}
