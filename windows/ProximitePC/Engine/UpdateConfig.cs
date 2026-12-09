namespace ProximitePC.Engine;

/// <summary>
/// Source des mises a jour de l'exe : dernieres releases GitHub.
/// Constantes vides = repli (aucune URL GitHub) ; l'utilisateur peut surcharger
/// via <see cref="ProximitySettings.GithubOwner"/> / <see cref="ProximitySettings.GithubRepo"/>.
/// </summary>
public static class UpdateConfig
{
    /// <summary>Compte GitHub (paramètre unique, pas figé pour la publication).</summary>
    public const string GITHUB_OWNER = "";

    /// <summary>Nom du dépôt (par défaut proposé : proximite-pc).</summary>
    public const string GITHUB_REPO = "proximite-pc";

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
}
