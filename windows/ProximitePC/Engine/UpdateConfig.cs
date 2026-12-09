namespace ProximitePC.Engine;

/// <summary>
/// Source des mises a jour de l'exe : dernieres releases GitHub.
/// Owner/repo vides = verification des mises a jour DESACTIVEE (aucun appel reseau).
/// </summary>
public static class UpdateConfig
{
    public const string GITHUB_OWNER = "";
    public const string GITHUB_REPO = "";

    public static bool Enabled => !string.IsNullOrWhiteSpace(GITHUB_OWNER) && !string.IsNullOrWhiteSpace(GITHUB_REPO);
}
