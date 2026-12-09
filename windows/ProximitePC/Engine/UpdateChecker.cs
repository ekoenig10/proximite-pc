using System.Net.Http;
using System.Reflection;
using System.Text.Json;

namespace ProximitePC.Engine;

public sealed record UpdateInfo(bool Available, string CurrentVersion, string LatestVersion, string? ReleaseUrl, string? DownloadUrl, string? Notes);

/// <summary>
/// Verifie la derniere release GitHub (une seule requete, uniquement sur action de l'utilisateur).
/// N'installe RIEN : propose seulement d'ouvrir la page / le telechargement.
/// </summary>
public static class UpdateChecker
{
    public static string CurrentVersion =>
        Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "0.0.0";

    public static async Task<UpdateInfo> CheckAsync(CancellationToken ct = default)
    {
        if (!UpdateConfig.Enabled)
            throw new InvalidOperationException("Source de mise à jour non configurée (GITHUB_OWNER / GITHUB_REPO vides).");

        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("ProximitePC/" + CurrentVersion);
        http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        var url = $"https://api.github.com/repos/{Uri.EscapeDataString(UpdateConfig.GITHUB_OWNER)}/{Uri.EscapeDataString(UpdateConfig.GITHUB_REPO)}/releases/latest";
        using var resp = await http.GetAsync(url, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        return Parse(doc.RootElement, CurrentVersion);
    }

    public static UpdateInfo Parse(JsonElement root, string current)
    {
        string tag = root.TryGetProperty("tag_name", out var t) ? t.GetString() ?? "" : "";
        string? page = root.TryGetProperty("html_url", out var h) ? h.GetString() : null;
        string? notes = root.TryGetProperty("body", out var b) ? b.GetString() : null;
        string? exe = null;
        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var a in assets.EnumerateArray())
            {
                var name = a.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    exe = a.TryGetProperty("browser_download_url", out var d) ? d.GetString() : null;
                    break;
                }
            }
        }
        bool newer = TryVersion(tag, out var latest) && TryVersion(current, out var cur) && latest > cur;
        return new UpdateInfo(newer, current, tag.TrimStart('v', 'V'), page, exe, notes);
    }

    public static bool TryVersion(string text, out Version version)
    {
        text = text.Trim().TrimStart('v', 'V');
        int dash = text.IndexOfAny(new[] { '-', '+' });
        if (dash >= 0) text = text[..dash];
        return Version.TryParse(text, out version!);
    }
}
