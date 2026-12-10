using System.Net.Http;
using System.Text.Json;

namespace ProximitePC.Engine;

public sealed record ApkLatestInfo(int VersionCode, string VersionName);

/// <summary>Lit versionCode/versionName depuis version.json GitHub (hôtes autorisés).</summary>
public static class ApkLatestChecker
{
    public static async Task<ApkLatestInfo> FetchAsync(ProximitySettings? settings = null, CancellationToken ct = default)
    {
        var url = UpdateConfig.LatestDownloadUrl("version.json", settings)
                  ?? throw new InvalidOperationException("Compte GitHub non configuré.");
        if (!UpdateConfig.IsAllowedUpdateUrl(url))
            throw new InvalidOperationException("URL version.json non autorisée.");

        using var http = new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = false,
            CheckCertificateRevocationList = true,
        })
        { Timeout = TimeSpan.FromSeconds(20) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("ProximitePC/" + UpdateChecker.CurrentVersion);
        using var resp = await UpdateChecker.GetWithGuardedRedirectsAsync(
            http, url, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        return Parse(doc.RootElement);
    }

    public static ApkLatestInfo Parse(JsonElement root)
    {
        if (!root.TryGetProperty("versionCode", out var c) || !c.TryGetInt32(out var code))
            throw new InvalidOperationException("version.json : versionCode manquant.");
        var name = root.TryGetProperty("versionName", out var n) ? n.GetString() ?? "" : "";
        if (string.IsNullOrWhiteSpace(name))
            name = PxkApkVersion.NameFromCode(code);
        return new ApkLatestInfo(code, name);
    }
}
