namespace ProximitePC.Engine;

/// <summary>
/// Signal de demonstration (aucun Bluetooth) : cycle de 100 s -
/// assis (0-40 s), depart (40-52 s), loin (52-75 s), retour (75-88 s), assis.
/// Sert a verifier l'interface et le graphe sans telephone ; les actions reelles sont interdites avec ce signal.
/// </summary>
public sealed class SignalSimulator
{
    private readonly Random _rng;
    public const double CycleSec = 100;

    public SignalSimulator(int seed = 12345) => _rng = new Random(seed);

    public double Next(double t)
    {
        double p = t % CycleSec;
        double baseline;
        if (p < 40) baseline = -62;
        else if (p < 52) baseline = -62 - (p - 40) / 12.0 * 28;      // -62 -> -90
        else if (p < 75) baseline = -90;
        else if (p < 88) baseline = -90 + (p - 75) / 13.0 * 28;      // -90 -> -62
        else baseline = -62;

        double noise = Gaussian() * 2.5;
        double v = baseline + noise;
        // creux isolés (corps / main) et pics rares : cibles du filtre de Hampel
        if (_rng.NextDouble() < 0.06) v -= 8 + _rng.NextDouble() * 10;
        if (_rng.NextDouble() < 0.02) v += 10;
        return Math.Round(Math.Clamp(v, -100, -35));
    }

    private double Gaussian()
    {
        double u1 = 1.0 - _rng.NextDouble();
        double u2 = _rng.NextDouble();
        return Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2);
    }
}
