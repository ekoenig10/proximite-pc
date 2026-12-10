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
    string? ExpectedSha256 = null,
    string? MinisigUrl = null);

/// <summary>
/// Vérifie la dernière release GitHub (HTTPS uniquement, hôtes autorisés).
/// Le téléchargement signé et l'application sont gérés par <see cref="AutoUpdater"/>
/// (réglage AutoUpdate). Toute mise à jour exige une signature minisign valide
/// (commentaire = fichier + version) ; le SHA-256 reste un contrôle complémentaire.
/// </summary>
public static class UpdateChecker
{
    public const long MaxDownloadBytes = 120L * 1024 * 1024;
    public const int MaxRedirects = 5;

    public static string CurrentVersion =>
        Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "0.0.0";

    public static async Task<UpdateInfo> CheckAsync(ProximitySettings? settings = null, CancellationToken ct = default)
    {
        if (!UpdateConfig.IsConfigured(settings))
            throw new InvalidOperationException(
                "Compte GitHub non configuré (GITHUB_OWNER vide et aucune surcharge utilisateur).");

        using var http = CreateHttpsClient();
        http.DefaultRequestHeaders.UserAgent.ParseAdd("ProximitePC/" + CurrentVersion);
        http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        var owner = UpdateConfig.EffectiveOwner(settings);
        var repo = UpdateConfig.EffectiveRepo(settings);
        var url = $"https://api.github.com/repos/{Uri.EscapeDataString(owner)}/{Uri.EscapeDataString(repo)}/releases/latest";
        using var resp = await GetWithGuardedRedirectsAsync(http, url, HttpCompletionOption.ResponseContentRead, ct)
            .ConfigureAwait(false);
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
        string? minisig = null;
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
                    sha = dl;
                if (name.Equals("ProximitePC.exe.minisig", StringComparison.OrdinalIgnoreCase) ||
                    name.EndsWith(".exe.minisig", StringComparison.OrdinalIgnoreCase))
                    minisig = dl;
            }
        }
        bool newer = TryVersion(tag, out var latest) && TryVersion(current, out var cur) && latest > cur;
        return new UpdateInfo(newer, current, tag.TrimStart('v', 'V'), page, exe, notes,
            ExpectedSha256: sha, MinisigUrl: minisig);
    }

    /// <summary>
    /// Télécharge un fichier HTTPS (hôtes GitHub), borne la taille, exige .minisig valide,
    /// vérifie le SHA-256 si fourni (64 hex).
    /// </summary>
    public static async Task DownloadAndVerifyAsync(
        string httpsUrl,
        string destPath,
        string? expectedSha256Hex,
        string minisigUrl,
        string expectedFileName,
        string expectedVersion,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(minisigUrl))
            throw new SecurityException("Signature minisign obligatoire : URL .minisig manquante.");

        using var http = CreateHttpsClient();
        using var resp = await GetWithGuardedRedirectsAsync(http, httpsUrl, HttpCompletionOption.ResponseHeadersRead, ct)
            .ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        if (resp.Content.Headers.ContentLength is long len && len > MaxDownloadBytes)
            throw new InvalidOperationException("Fichier trop volumineux.");

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(destPath))!);
        var tmp = destPath + ".partial";
        byte[]? hash = null;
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
            hash = sha.Hash!;
        }

        string minisigText;
        using (var sigResp = await GetWithGuardedRedirectsAsync(http, minisigUrl, HttpCompletionOption.ResponseContentRead, ct)
                   .ConfigureAwait(false))
        {
            sigResp.EnsureSuccessStatusCode();
            minisigText = await sigResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        }

        try
        {
            Minisign.VerifyFile(tmp, minisigText, UpdateTrust.MinisignPublicKeyBase64,
                expectedFileName, expectedVersion);
        }
        catch
        {
            File.Delete(tmp);
            throw;
        }

        if (!string.IsNullOrWhiteSpace(expectedSha256Hex))
        {
            var got = Convert.ToHexString(hash!).ToLowerInvariant();
            var exp = expectedSha256Hex.Trim().ToLowerInvariant();
            if (exp.Contains(' ')) exp = exp.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
            if (!string.Equals(got, exp, StringComparison.Ordinal))
            {
                File.Delete(tmp);
                throw new SecurityException("SHA-256 différent de celui annoncé.");
            }
        }

        File.Move(tmp, destPath, overwrite: true);
    }

    /// <summary>Vérifie un fichier local déjà téléchargé (tests / outils).</summary>
    public static void VerifyLocalUpdate(
        string filePath,
        string minisigText,
        string expectedFileName,
        string expectedVersion,
        string? expectedSha256Hex = null)
    {
        Minisign.VerifyFile(filePath, minisigText, UpdateTrust.MinisignPublicKeyBase64,
            expectedFileName, expectedVersion);
        if (string.IsNullOrWhiteSpace(expectedSha256Hex)) return;
        using var sha = SHA256.Create();
        using var fs = File.OpenRead(filePath);
        var got = Convert.ToHexString(sha.ComputeHash(fs)).ToLowerInvariant();
        var exp = expectedSha256Hex.Trim().ToLowerInvariant();
        if (exp.Contains(' ')) exp = exp.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
        if (!string.Equals(got, exp, StringComparison.Ordinal))
            throw new SecurityException("SHA-256 différent de celui annoncé.");
    }

    public static bool TryVersion(string text, out Version version)
    {
        text = text.Trim().TrimStart('v', 'V');
        int dash = text.IndexOfAny(new[] { '-', '+' });
        if (dash >= 0) text = text[..dash];
        return Version.TryParse(text, out version!);
    }

    public static void EnsureAllowedUrl(string url)
    {
        if (!UpdateConfig.IsAllowedUpdateUrl(url))
            throw new InvalidOperationException(
                "URL refusée : HTTPS et hôte GitHub (github.com / objects.githubusercontent.com / release-assets.githubusercontent.com) requis.");
    }

    internal static async Task<HttpResponseMessage> GetWithGuardedRedirectsAsync(
        HttpClient http,
        string url,
        HttpCompletionOption completion,
        CancellationToken ct)
    {
        var current = url;
        for (int i = 0; i <= MaxRedirects; i++)
        {
            EnsureAllowedUrl(current);
            var resp = await http.GetAsync(current, completion, ct).ConfigureAwait(false);
            var code = (int)resp.StatusCode;
            if (code is >= 300 and < 400)
            {
                var loc = resp.Headers.Location
                    ?? throw new InvalidOperationException("Redirection sans Location.");
                resp.Dispose();
                current = (loc.IsAbsoluteUri ? loc : new Uri(new Uri(current), loc)).AbsoluteUri;
                continue;
            }
            return resp;
        }
        throw new InvalidOperationException("Trop de redirections.");
    }

    private static HttpClient CreateHttpsClient()
    {
        var handler = new HttpClientHandler
        {
            AllowAutoRedirect = false,
            CheckCertificateRevocationList = true,
        };
        return new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
    }
}
