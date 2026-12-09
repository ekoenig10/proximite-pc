namespace ProximitePC.Engine;

/// <summary>Statistiques robustes utilisees par le moteur (aucune dependance WPF).</summary>
public static class Stats
{
    /// <summary>Quantile par interpolation lineaire (methode 7). <paramref name="q"/> dans [0,1].</summary>
    public static double Quantile(IReadOnlyList<double> values, double q)
    {
        if (values.Count == 0) return double.NaN;
        var s = values.ToArray();
        Array.Sort(s);
        return QuantileSorted(s, q);
    }

    public static double QuantileSorted(double[] sorted, double q)
    {
        if (sorted.Length == 0) return double.NaN;
        if (sorted.Length == 1) return sorted[0];
        q = Math.Clamp(q, 0.0, 1.0);
        double pos = q * (sorted.Length - 1);
        int lo = (int)Math.Floor(pos);
        int hi = (int)Math.Ceiling(pos);
        if (lo == hi) return sorted[lo];
        return sorted[lo] + (sorted[hi] - sorted[lo]) * (pos - lo);
    }

    public static double Median(IReadOnlyList<double> values) => Quantile(values, 0.5);

    public static double Mean(IReadOnlyList<double> values)
    {
        if (values.Count == 0) return double.NaN;
        double s = 0;
        foreach (var v in values) s += v;
        return s / values.Count;
    }

    /// <summary>Ecart-type de population.</summary>
    public static double StdDev(IReadOnlyList<double> values)
    {
        if (values.Count < 2) return 0;
        double m = Mean(values);
        double acc = 0;
        foreach (var v in values) acc += (v - m) * (v - m);
        return Math.Sqrt(acc / values.Count);
    }

    /// <summary>
    /// Pente de Theil-Sen (mediane des pentes de toutes les paires), en unites de y par unite de x.
    /// Retourne null si moins de 3 points ou si l'etendue en x est trop faible.
    /// </summary>
    public static double? TheilSenSlope(IReadOnlyList<double> x, IReadOnlyList<double> y, double minSpan = 1.0)
    {
        int n = Math.Min(x.Count, y.Count);
        if (n < 3) return null;
        if (x[n - 1] - x[0] < minSpan) return null;

        // Limite le cout : au plus ~80 points (6 400 paires)
        int step = Math.Max(1, (int)Math.Ceiling(n / 80.0));
        var idx = new List<int>();
        for (int i = 0; i < n; i += step) idx.Add(i);
        if (idx[^1] != n - 1) idx.Add(n - 1);

        var slopes = new List<double>(idx.Count * idx.Count / 2);
        for (int a = 0; a < idx.Count; a++)
        {
            for (int b = a + 1; b < idx.Count; b++)
            {
                double dx = x[idx[b]] - x[idx[a]];
                if (dx < 0.05) continue;
                slopes.Add((y[idx[b]] - y[idx[a]]) / dx);
            }
        }
        if (slopes.Count == 0) return null;
        return Median(slopes);
    }
}
