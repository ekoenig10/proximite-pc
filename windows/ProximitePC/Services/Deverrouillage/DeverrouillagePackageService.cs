using System.IO;
using System.IO.Compression;
using System.Security;
using System.Security.Cryptography;
using ProximitePC.Engine;

namespace ProximitePC.Services.Deverrouillage;

/// <summary>Télécharge / vérifie / extrait le zip module ; lance install/désinstall via runas.</summary>
public sealed class DeverrouillagePackageService
{
    public const long MaxPackageBytes = 200L * 1024 * 1024;

    private readonly IElevatedProcessLauncher _elevated;
    private readonly IFileSystemProbe _files;

    public DeverrouillagePackageService(IElevatedProcessLauncher elevated, IFileSystemProbe files)
    {
        _elevated = elevated;
        _files = files;
    }

    public static string ExtractDir => DeverrouillagePaths.PackageExtractDir(DeverrouillagePaths.PackageVersion);

    /// <summary>
    /// Vérifie un zip local (minisign + SHA-256). Refuse si signature invalide.
    /// </summary>
    public static void VerifyPackageZip(
        string zipPath,
        string minisigText,
        string version,
        string? expectedSha256Hex,
        string? publicKeyBase64 = null)
    {
        var pk = publicKeyBase64 ?? UpdateTrust.MinisignPublicKeyBase64;
        Minisign.VerifyFile(zipPath, minisigText, pk,
            DeverrouillagePaths.PackageFileName, version);
        if (string.IsNullOrWhiteSpace(expectedSha256Hex)) return;
        using var sha = SHA256.Create();
        using var fs = File.OpenRead(zipPath);
        var got = Convert.ToHexString(sha.ComputeHash(fs)).ToLowerInvariant();
        var exp = expectedSha256Hex.Trim().ToLowerInvariant();
        if (exp.Contains(' ')) exp = exp.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
        if (!string.Equals(got, exp, StringComparison.Ordinal))
            throw new SecurityException("SHA-256 du paquet Déverrouillage différent de celui annoncé.");
    }

    /// <summary>
    /// Vérifie un dossier paquet local déjà extrait via SHA-256 des fichiers listés (*.sha256).
    /// </summary>
    public static void VerifyExtractedPackageByManifest(string packageDir)
    {
        if (!Directory.Exists(packageDir))
            throw new DirectoryNotFoundException("Dossier paquet introuvable.");
        var bin = Path.Combine(packageDir, "bin");
        if (!Directory.Exists(bin))
            throw new InvalidOperationException("Dossier bin\\ manquant dans le paquet.");
        foreach (var shaFile in Directory.EnumerateFiles(bin, "*.sha256"))
        {
            var target = shaFile[..^".sha256".Length];
            if (!File.Exists(target))
                throw new FileNotFoundException("Fichier listé manquant : " + Path.GetFileName(target));
            var expected = File.ReadAllText(shaFile).Trim().ToLowerInvariant();
            if (expected.Contains(' ')) expected = expected.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
            using var sha = SHA256.Create();
            using var fs = File.OpenRead(target);
            var got = Convert.ToHexString(sha.ComputeHash(fs)).ToLowerInvariant();
            if (!string.Equals(got, expected, StringComparison.Ordinal))
                throw new SecurityException("SHA-256 invalide : " + Path.GetFileName(target));
        }
    }

    public static void ExtractZipToVersionDir(string zipPath, string version)
    {
        var dest = DeverrouillagePaths.PackageExtractDir(version);
        if (Directory.Exists(dest))
            Directory.Delete(dest, recursive: true);
        Directory.CreateDirectory(dest);
        ZipFile.ExtractToDirectory(zipPath, dest);
    }

    public static async Task DownloadVerifyAndExtractAsync(
        ProximitySettings? settings,
        string version,
        CancellationToken ct = default)
    {
        var owner = UpdateConfig.EffectiveOwner(settings);
        var repo = UpdateConfig.EffectiveRepo(settings);
        var baseUrl = $"https://github.com/{owner}/{repo}/releases/latest/download/";
        var zipUrl = baseUrl + DeverrouillagePaths.PackageFileName;
        var minisigUrl = zipUrl + ".minisig";
        var shaUrl = zipUrl + ".sha256";

        var cacheDir = Path.Combine(DeverrouillagePaths.PackageExtractRoot, "_cache");
        Directory.CreateDirectory(cacheDir);
        var zipPath = Path.Combine(cacheDir, DeverrouillagePaths.PackageFileName);

        string? shaHex = null;
        try
        {
            using var http = CreateHttpsClient();
            http.DefaultRequestHeaders.UserAgent.ParseAdd("ProximitePC/" + UpdateChecker.CurrentVersion);
            using var shaResp = await UpdateChecker.GetWithGuardedRedirectsAsync(
                http, shaUrl, System.Net.Http.HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false);
            if (shaResp.IsSuccessStatusCode)
                shaHex = (await shaResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false)).Trim();
        }
        catch
        {
            shaHex = null;
        }

        await UpdateChecker.DownloadAndVerifyAsync(
            zipUrl, zipPath, shaHex, minisigUrl,
            DeverrouillagePaths.PackageFileName, version, ct).ConfigureAwait(false);

        ExtractZipToVersionDir(zipPath, version);
    }

    public static bool TryUseLocalPackageDir(string packageDir, out string? error)
    {
        try
        {
            VerifyExtractedPackageByManifest(packageDir);
            error = null;
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public bool TryLaunchInstall(string packageDir, out string? errorMessage)
    {
        var cmd = DeverrouillagePaths.InstallScriptCmd(packageDir);
        var ps1 = DeverrouillagePaths.InstallScriptPs1(packageDir);
        if (_files.FileExists(cmd))
            return _elevated.TryLaunchElevated(cmd, "", out errorMessage);
        if (_files.FileExists(ps1))
        {
            var args = $"-NoProfile -ExecutionPolicy Bypass -File \"{ps1}\" -ConfirmerExplicitement";
            return _elevated.TryLaunchElevated("powershell.exe", args, out errorMessage);
        }
        errorMessage = "Script d'installation introuvable dans le paquet.";
        return false;
    }

    public bool TryLaunchUninstall(string packageDir, out string? errorMessage)
    {
        var ps1 = DeverrouillagePaths.UninstallScriptPs1(packageDir);
        if (!_files.FileExists(ps1))
        {
            errorMessage = "Script de désinstallation introuvable. Placez d'abord le paquet (Installer).";
            return false;
        }
        var args = $"-NoProfile -ExecutionPolicy Bypass -File \"{ps1}\" -Oui";
        return _elevated.TryLaunchElevated("powershell.exe", args, out errorMessage);
    }

    private static System.Net.Http.HttpClient CreateHttpsClient()
    {
        var handler = new System.Net.Http.HttpClientHandler
        {
            AllowAutoRedirect = false,
            CheckCertificateRevocationList = true,
        };
        return new System.Net.Http.HttpClient(handler) { Timeout = TimeSpan.FromMinutes(5) };
    }
}
