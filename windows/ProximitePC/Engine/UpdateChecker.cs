using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Security;
using System.Security.Cryptography;
using System.Text.Json;

namespace ProximitePC.Engine;

public sealed record UpdateInfo(
    bool Available,
    string CurrentVersion,
    string LatestVersion,
    string? ReleaseUrl,
    string? DownloadUrl,
    string? Notes,
    string? ExpectedSha256 = null);

/// <summary>
/// Verifie la derniere release GitHub (HTTPS uniquement, action utilisateur).
/// N'installe RIEN automatiquement : propose d'ouvrir le telechargement.
/// Si un asset .sha256 est present, le hash est expose pour verification manuelle / future.
/// </summary>
public static class UpdateChecker
{
    public const long MaxDownloadBytes = 120L * 1024 * 1024;

    public static string CurrentVersion =>
        Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "0.0.0";

    public static async Task<UpdateInfo> CheckAsync(ProximitySettings? settings = null, CancellationToken ct = default)
    {
        if (!UpdateConfig.IsConfigured(settings))
            throw new InvalidOperationException(
                "Source GitHub non configurée (GITHUB_OWNER vide et aucune surcharge utilisateur). Repli Drive pour l'APK via le QR.");

        using var http = CreateHttpsClient();
        http.DefaultRequestHeaders.UserAgent.ParseAdd("ProximitePC/" + CurrentVersion);
        http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        var owner = UpdateConfig.EffectiveOwner(settings);
        var repo = UpdateConfig.EffectiveRepo(settings);
        var url = $"https://api.github.com/repos/{Uri.EscapeDataString(owner)}/{Uri.EscapeDataString(repo)}/releases/latest";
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
        string? sha = null;
        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var a in assets.EnumerateArray())
            {
                var name = a.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                var dl = a.TryGetProperty("browser_download_url", out var d) ? d.GetString() : null;
                if (name.Equals("ProximitePC.exe", StringComparison.OrdinalIgnoreCase) ||
                    (exe is null && name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)))
                    exe = dl;
                if (name.Equals("ProximitePC.exe.sha256", StringComparison.OrdinalIgnoreCase) ||
                    name.EndsWith(".exe.sha256", StringComparison.OrdinalIgnoreCase))
                    sha = dl; // URL du fichier hash — le contenu sera lu a part si besoin
            }
        }
        bool newer = TryVersion(tag, out var latest) && TryVersion(current, out var cur) && latest > cur;
        return new UpdateInfo(newer, current, tag.TrimStart('v', 'V'), page, exe, notes, ExpectedSha256: sha);
    }

    /// <summary>Telecharge un fichier HTTPS, borne la taille, verifie le SHA-256 si fourni (64 hex).</summary>
    public static async Task DownloadAndVerifyAsync(
        string httpsUrl,
        string destPath,
        string? expectedSha256Hex,
        CancellationToken ct = default)
    {
        if (!httpsUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("HTTPS uniquement.");
        using var http = CreateHttpsClient();
        using var resp = await http.GetAsync(httpsUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        if (resp.Content.Headers.ContentLength is long len && len > MaxDownloadBytes)
            throw new InvalidOperationException("Fichier trop volumineux.");

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(destPath))!);
        var tmp = destPath + ".partial";
        await using (var input = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
        await using (var output = File.Create(tmp))
        {
            var buf = new byte[64 * 1024];
            long total = 0;
            using var sha = SHA256.Create();
            int n;
            while ((n = await input.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
            {
                total += n;
                if (total > MaxDownloadBytes)
                {
                    output.Dispose();
                    File.Delete(tmp);
                    throw new InvalidOperationException("Fichier trop volumineux.");
                }
                sha.TransformBlock(buf, 0, n, null, 0);
                await output.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(false);
            }
            sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
            if (!string.IsNullOrWhiteSpace(expectedSha256Hex))
            {
                var got = Convert.ToHexString(sha.Hash!).ToLowerInvariant();
                var exp = expectedSha256Hex.Trim().ToLowerInvariant();
                // le fichier .sha256 peut contenir "hash  nom"
                if (exp.Contains(' ')) exp = exp.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
                if (!string.Equals(got, exp, StringComparison.Ordinal))
                {
                    File.Delete(tmp);
                    throw new SecurityException("SHA-256 différent de celui annoncé.");
                }
            }
        }
        File.Move(tmp, destPath, overwrite: true);
    }

    public static bool TryVersion(string text, out Version version)
    {
        text = text.Trim().TrimStart('v', 'V');
        int dash = text.IndexOfAny(new[] { '-', '+' });
        if (dash >= 0) text = text[..dash];
        return Version.TryParse(text, out version!);
    }

    private static HttpClient CreateHttpsClient()
    {
        var handler = new HttpClientHandler
        {
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 5,
        };
        return new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
    }
}
