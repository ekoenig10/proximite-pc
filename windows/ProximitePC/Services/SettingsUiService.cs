using System.Globalization;
using ProximitePC.Engine;

namespace ProximitePC.Services;

public readonly record struct ThresholdFormTexts(
    string Entree,
    string Sortie,
    string Loin,
    string ConfirmLoin,
    string ConfirmTend,
    string Fenetre,
    string Perdu,
    string Pente);

public static class SettingsUiService
{
    public static ThresholdFormTexts Format(ProximitySettings s)
    {
        string F(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
        return new ThresholdFormTexts(
            F(s.EntreeProche), F(s.SortieProche), F(s.Loin), F(s.ConfirmLoinSec),
            F(s.ConfirmTendanceSec), F(s.FenetreSec), F(s.PerduApresSec), F(s.PenteTendance));
    }

    public static bool TryNum(string text, out double value) =>
        double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value);

    public static string? TryParseThresholds(in ThresholdFormTexts form, ProximitySettings basis, out ProximitySettings result)
    {
        var c = basis.Clone();
        var fields = new (string Name, string Text, Action<double> Set)[]
        {
            ("Seuil proche", form.Entree, v => c.EntreeProche = v),
            ("Seuil de sortie", form.Sortie, v => c.SortieProche = v),
            ("Seuil loin", form.Loin, v => c.Loin = v),
            ("Confirmation LOIN", form.ConfirmLoin, v => c.ConfirmLoinSec = v),
            ("Confirmation tendance", form.ConfirmTend, v => c.ConfirmTendanceSec = v),
            ("Fenêtre d'estimation", form.Fenetre, v => c.FenetreSec = v),
            ("Considéré perdu après", form.Perdu, v => c.PerduApresSec = v),
            ("Pente de tendance", form.Pente, v => c.PenteTendance = v),
        };
        foreach (var f in fields)
        {
            if (!TryNum(f.Text, out var v))
            {
                result = c;
                return $"{f.Name} : nombre invalide.";
            }
            f.Set(v);
        }
        var err = c.Validate();
        if (err is not null)
        {
            result = c;
            return err;
        }
        result = c;
        return null;
    }

    public static ProximitySettings CreateDefaultPreservingMeta(ProximitySettings current) => new()
    {
        ApkUrl = current.ApkUrl,
        GithubOwner = current.GithubOwner,
        GithubRepo = current.GithubRepo,
        Theme = current.Theme,
        GraphAutoScale = current.GraphAutoScale,
        JournalLevel = current.JournalLevel,
        JournalLevelUserChosen = current.JournalLevelUserChosen,
        DeverrouillageAutomatiqueExperimental = current.DeverrouillageAutomatiqueExperimental,
        AutoUpdate = current.AutoUpdate,
        ModeReel = current.ModeReel,
        PanneauReglagesReplie = current.PanneauReglagesReplie,
    };

    public static string SettingsChangeLog(string logText, ProximitySettings old, ProximitySettings s) =>
        $"{logText} : entrée {old.EntreeProche:0.##}→{s.EntreeProche:0.##}, sortie {old.SortieProche:0.##}→{s.SortieProche:0.##}, " +
        $"loin {old.Loin:0.##}→{s.Loin:0.##} dBm, confirm {old.ConfirmLoinSec:0.##}→{s.ConfirmLoinSec:0.##}/" +
        $"{old.ConfirmTendanceSec:0.##}→{s.ConfirmTendanceSec:0.##} s, fenêtre {old.FenetreSec:0.##}→{s.FenetreSec:0.##} s, " +
        $"perdu {old.PerduApresSec:0.##}→{s.PerduApresSec:0.##} s, pente {old.PenteTendance:0.##}→{s.PenteTendance:0.##} dB/s";

    public static string LevelLabel(LogLevel level) =>
        level == LogLevel.Info ? "Info" : "Détaillé";
}