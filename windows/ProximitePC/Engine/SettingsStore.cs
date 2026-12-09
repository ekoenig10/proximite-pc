using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ProximitePC.Engine;

/// <summary>Reglages utilisateur (seuils du moteur et options). Le mode reel n'est JAMAIS persiste.</summary>
public sealed class ProximitySettings
{
    public const string DefaultApkUrl = "https://drive.google.com/file/d/1U6iqGrziwp8c89uK5qDgCpxDsWTUSJsw/view?usp=drivesdk";
    internal const string LegacyApkUrlV10 = "https://drive.google.com/file/d/1AzuQ4xwSd18XEdTmFEz-rCuk8JdvZ33v/view?usp=drivesdk";

    /// <summary>Quantile haut (estimation de la proximite : robuste aux creux dus au corps / a la main).</summary>
    public const double QuantileHaut = 0.75;
    /// <summary>Quantile bas (estimation pour la decision LOIN).</summary>
    public const double QuantileBas = 0.45;

    public double EntreeProche { get; set; } = -66;
    public double SortieProche { get; set; } = -70;
    public double Loin { get; set; } = -80;
    public double ConfirmLoinSec { get; set; } = 5;
    public double ConfirmTendanceSec { get; set; } = 3;
    public double FenetreSec { get; set; } = 8;
    public double PerduApresSec { get; set; } = 8;
    public double PenteTendance { get; set; } = -1.5;

    public string ApkUrl { get; set; } = DefaultApkUrl;

    public ProximitySettings Clone() => (ProximitySettings)MemberwiseClone();

    /// <summary>Retourne null si les reglages sont coherents, sinon un message d'erreur en francais.</summary>
    public string? Validate()
    {
        if (!(EntreeProche is >= -100 and <= -30)) return "Entrée PROCHE : valeur attendue entre -100 et -30 dBm.";
        if (!(SortieProche is >= -100 and <= -30)) return "Sortie PROCHE : valeur attendue entre -100 et -30 dBm.";
        if (!(Loin is >= -110 and <= -30)) return "Seuil LOIN : valeur attendue entre -110 et -30 dBm.";
        if (SortieProche >= EntreeProche) return "La sortie PROCHE doit être strictement inférieure à l'entrée PROCHE.";
        if (Loin >= SortieProche) return "Le seuil LOIN doit être strictement inférieur à la sortie PROCHE.";
        if (!(ConfirmLoinSec is >= 1 and <= 120)) return "Confirmation LOIN : entre 1 et 120 s.";
        if (!(ConfirmTendanceSec is >= 1 and <= 120)) return "Confirmation tendance : entre 1 et 120 s.";
        if (ConfirmTendanceSec > ConfirmLoinSec) return "La confirmation tendance ne peut pas dépasser la confirmation LOIN.";
        if (!(FenetreSec is >= 2 and <= 60)) return "Fenêtre : entre 2 et 60 s.";
        if (!(PerduApresSec is >= 2 and <= 120)) return "PERDU après : entre 2 et 120 s.";
        if (!(PenteTendance is >= -20 and <= -0.1)) return "Pente de tendance : entre -20 et -0,1 dB/s.";
        return null;
    }
}

public static class SettingsStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        PropertyNameCaseInsensitive = true,
    };

    public static string DataDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ble-proximite");

    public static string SettingsPath => Path.Combine(DataDirectory, "reglages.json");

    public static ProximitySettings Load(string? path = null)
    {
        path ??= SettingsPath;
        try
        {
            if (!File.Exists(path)) return new ProximitySettings();
            var s = JsonSerializer.Deserialize<ProximitySettings>(File.ReadAllText(path), Options);
            if (s is null || s.Validate() is not null) return new ProximitySettings();
            if (string.IsNullOrWhiteSpace(s.ApkUrl) ||
                string.Equals(s.ApkUrl.Trim(), ProximitySettings.LegacyApkUrlV10, StringComparison.OrdinalIgnoreCase))
            {
                s.ApkUrl = ProximitySettings.DefaultApkUrl;
                try { Save(s, path); } catch { /* reglages optionnels */ }
            }
            return s;
        }
        catch
        {
            return new ProximitySettings();
        }
    }

    public static void Save(ProximitySettings settings, string? path = null)
    {
        path ??= SettingsPath;
        var dir = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(dir);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(settings, Options));
        File.Move(tmp, path, overwrite: true);
    }
}
