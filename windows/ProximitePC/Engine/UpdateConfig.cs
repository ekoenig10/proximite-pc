namespace ProximitePC.Engine;

/// <summary>
/// Source des mises a jour : dernières releases GitHub uniquement.
/// Constantes vides = aucune URL ; l'utilisateur peut surcharger
/// via <see cref="ProximitySettings.GithubOwner"/> / <see cref="ProximitySettings.GithubRepo"/>.
/// </summary>
public static class UpdateConfig
{
    /// <summary>Compte GitHub (paramètre unique, pas figé pour la publication).</summary>
#pragma warning disable CA1707 // identifiant figé partagé avec Android UpdateConfig
    public const string GITHUB_OWNER = "ekoenig10";

    /// <summary>Nom du dépôt (par défaut proposé : proximite-pc).</summary>
    public const string GITHUB_REPO = "proximite-pc";
#pragma warning restore CA1707

    /// <summary>
    /// Hôtes HTTPS autorisés pour version.json / APK / exe / redirections de téléchargement.
    /// </summary>
    public static readonly string[] AllowedHosts =
    {
        "github.com",
        "api.github.com",
        "objects.githubusercontent.com",
        "release-assets.githubusercontent.com",
    };

    public static string EffectiveOwner(ProximitySettings? settings = null)
    {
        var o = settings?.GithubOwner?.Trim();
        if (!string.IsNullOrEmpty(o)) return o;
        return GITHUB_OWNER.Trim();
    }

    public static string EffectiveRepo(ProximitySettings? settings = null)
    {
        var r = settings?.GithubRepo?.Trim();
        if (!string.IsNullOrEmpty(r)) return r;
        return GITHUB_REPO.Trim();
    }

    public static bool IsConfigured(ProximitySettings? settings = null) =>
        !string.IsNullOrWhiteSpace(EffectiveOwner(settings)) &&
        !string.IsNullOrWhiteSpace(EffectiveRepo(settings));

    /// <summary>Conservé pour l'UI historique ; préférer <see cref="IsConfigured"/>.</summary>
    public static bool Enabled => IsConfigured(null);

    public static string? LatestDownloadUrl(string fileName, ProximitySettings? settings = null)
    {
        if (!IsConfigured(settings)) return null;
        return $"https://github.com/{EffectiveOwner(settings)}/{EffectiveRepo(settings)}/releases/latest/download/{fileName}";
    }

    /// <summary>URL APK par défaut (Releases) ou chaîne vide si le compte GitHub n'est pas renseigné.</summary>
    public static string DefaultApkUrl(ProximitySettings? settings = null) =>
        LatestDownloadUrl("ProximitePC.apk", settings) ?? "";

    public static bool IsAllowedHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host)) return false;
        var h = host.Trim().TrimEnd('.').ToLowerInvariant();
        foreach (var allowed in AllowedHosts)
        {
            if (h.Equals(allowed, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    public static bool IsAllowedUpdateUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)) return false;
        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) return false;
        return IsAllowedHost(uri.Host);
    }

    /// <summary>True si l'URL n'est pas une source Releases GitHub (à migrer ou vider).</summary>
    public static bool NeedsApkUrlMigration(string? url) =>
        string.IsNullOrWhiteSpace(url) || !IsAllowedUpdateUrl(url);
}
