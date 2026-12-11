using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ProximitePC.Engine;

public enum UiThemeKind { Dark, Light, System }

/// <summary>Reglages utilisateur (seuils du moteur et options). ModeReel est persisté (défaut true).</summary>
public sealed class ProximitySettings
{
    /// <summary>Quantile haut (estimation de la proximite : robuste aux creux dus au corps / a la main).</summary>
    public const double QuantileHaut = 0.75;
    /// <summary>Quantile bas (estimation pour la decision LOIN).</summary>
    public const double QuantileBas = 0.45;

    // Valeurs prudentes sans mesures 5 m / 10 m :
    // collé ~ -55…-65, bureau ~ -60…-75, 1–2 m souvent -75…-90.
    // ≤ 2 m doit rester PROCHE → entrée assez basse ; LOIN seulement au-delà ~5 m → -88.
    public double EntreeProche { get; set; } = -72;
    public double SortieProche { get; set; } = -78;
    public double Loin { get; set; } = -88;
    /// <summary>Confirmation LOIN (~4–5 s). Ne change pas les seuils dBm.</summary>
    public double ConfirmLoinSec { get; set; } = 4.5;
    public double ConfirmTendanceSec { get; set; } = 3;
    /// <summary>Fenêtre d'estimation courte pour réactivité (~3 s).</summary>
    public double FenetreSec { get; set; } = 3;
    public double PerduApresSec { get; set; } = 8;
    public double PenteTendance { get; set; } = -1.5;

    /// <summary>URL APK (Releases GitHub). Vide si le compte GitHub n'est pas configuré.</summary>
    public string ApkUrl { get; set; } = "";

    /// <summary>Échelle Y du graphe adaptée aux données (sinon fixe -35…-105).</summary>
    public bool GraphAutoScale { get; set; } = true;

    public UiThemeKind Theme { get; set; } = UiThemeKind.Dark;

    /// <summary>Niveau de journal : Info ou Détaillé (défaut — forensic complet).</summary>
    public LogLevel JournalLevel { get; set; } = LogLevel.Detailed;

    /// <summary>
    /// True si l'utilisateur a choisi explicitement le niveau de journal dans l'UI.
    /// Absent/false + Info → migration douce vers Détaillé (fichiers hérités).
    /// </summary>
    public bool JournalLevelUserChosen { get; set; }

    /// <summary>Surcharge utilisateur du propriétaire GitHub (vide = constante UpdateConfig).</summary>
    public string GithubOwner { get; set; } = "";

    /// <summary>Surcharge utilisateur du dépôt GitHub (vide = constante UpdateConfig).</summary>
    public string GithubRepo { get; set; } = "";

    /// <summary>
    /// Option expérimentale : serveur de pipe de déverrouillage (off par défaut).
    /// Requiert <c>%APPDATA%\ble-proximite\cle-pipe.dpapi</c> (consentement installateur D).
    /// Fonctionne aussi en mode simulation (Win+L manuel) — le mode réel n'est pas requis pour émettre un jeton.
    /// </summary>
    public bool DeverrouillageAutomatiqueExperimental { get; set; }

    /// <summary>
    /// Installer automatiquement les mises à jour exe signées (défaut true).
    /// Absent d'un ancien reglages.json → true (rétro-compatible).
    /// </summary>
    public bool AutoUpdate { get; set; } = true;

    /// <summary>
    /// Mode réel (verrouillage LockWorkStation). Défaut true ; absent d'un ancien
    /// reglages.json → true. Un choix volontaire « simulation » (false) est conservé.
    /// </summary>
    public bool ModeReel { get; set; } = true;

    /// <summary>
    /// Préférence utilisateur : panneau de droite (réglages) replié.
    /// Défaut false = déplié. Absent d'un ancien reglages.json → false.
    /// L'auto-dépliage sur action requise n'écrit pas cette clé.
    /// </summary>
    public bool PanneauReglagesReplie { get; set; }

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

    /// <summary>
    /// Corrige les calibrages trop serrés (ex. LOIN -71 après l'ancien assistant) qui provoquent
    /// des verrouillages téléphone collé. Ne touche pas à ApkUrl / Theme / GraphAutoScale.
    /// </summary>
    public bool SanitizeAggressiveThresholds()
    {
        // Ne corriger que les calibrages clairement dangereux (ex. incident LOIN -71).
        // Un LOIN à -80 reste acceptable ; les défauts prudents sont à -88.
        bool aggressive = Loin >= -75 || (SortieProche - Loin) < 4;
        if (!aggressive) return false;
        var fresh = new ProximitySettings();
        EntreeProche = fresh.EntreeProche;
        SortieProche = fresh.SortieProche;
        Loin = fresh.Loin;
        ConfirmLoinSec = Math.Max(ConfirmLoinSec, fresh.ConfirmLoinSec);
        ConfirmTendanceSec = Math.Max(ConfirmTendanceSec, fresh.ConfirmTendanceSec);
        if (ConfirmTendanceSec > ConfirmLoinSec) ConfirmTendanceSec = Math.Min(5, ConfirmLoinSec);
        return true;
    }

    /// <summary>Recalcule ApkUrl depuis le compte GitHub effectif (peut rester vide).</summary>
    public void SyncApkUrlFromGithub() =>
        ApkUrl = UpdateConfig.DefaultApkUrl(this);
}

public static class SettingsStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private static string? _dataDirectoryOverride;

    /// <summary>Pour instances de test / capture : isole le dossier données (pas le profil Enzo).</summary>
    public static void SetDataDirectoryOverride(string? path) =>
        _dataDirectoryOverride = string.IsNullOrWhiteSpace(path) ? null : Path.GetFullPath(path.Trim());

    public static string DataDirectory =>
        _dataDirectoryOverride
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ble-proximite");

    public static string SettingsPath => Path.Combine(DataDirectory, "reglages.json");

    public static ProximitySettings Load(string? path = null)
    {
        path ??= SettingsPath;
        try
        {
            if (!File.Exists(path)) return new ProximitySettings();
            var s = JsonSerializer.Deserialize<ProximitySettings>(File.ReadAllText(path), Options);
            if (s is null || s.Validate() is not null) return new ProximitySettings();
            bool dirty = false;
            if (UpdateConfig.NeedsApkUrlMigration(s.ApkUrl))
            {
                // Sans compte saisi dans reglages.json : vider l'URL tierce (pas d'invention d'owner embarqué).
                if (string.IsNullOrWhiteSpace(s.GithubOwner))
                    s.ApkUrl = "";
                else
                    s.SyncApkUrlFromGithub();
                dirty = true;
            }
            if (s.SanitizeAggressiveThresholds()) dirty = true;
            if (MigrateJournalLevelDefault(s)) dirty = true;
            if (dirty)
            {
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

    /// <summary>
    /// Si le niveau est encore Info sans choix UI explicite, bascule vers Détaillé
    /// sans toucher aux autres réglages. Ne lit/écrit pas le profil Enzo hors Load.
    /// </summary>
    internal static bool MigrateJournalLevelDefault(ProximitySettings s)
    {
        if (s.JournalLevelUserChosen) return false;
        if (s.JournalLevel == LogLevel.Detailed) return false;
        s.JournalLevel = LogLevel.Detailed;
        return true;
    }
}
