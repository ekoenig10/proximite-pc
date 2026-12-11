using System.Globalization;
using System.IO;
using System.Security.Cryptography;

namespace ProximitePC.Services.Deverrouillage;

public enum ModuleDllCopyStrategy
{
    ReplaceCanonical,
    VersionedCopy,
}

public enum ModuleBinaryState
{
    NonInstalle,
    MiseAJourDisponible,
    AJour,
    Inconnu,
}

public sealed record SavedDeverrouillageFlags(
    bool HadKey,
    int? Actif,
    int? BesoinResaisie,
    string? Domaine,
    string? Utilisateur);

public sealed record ModuleInstallPlan(
    string InstallDir,
    string CanonicalDllPath,
    string DestDllPath,
    ModuleDllCopyStrategy CopyStrategy,
    string ExpectedSha256Hex,
    string Clsid,
    string CredentialProviderRegPath,
    string ClsidRegPath,
    string OurRegPath,
    string BackupDir,
    SavedDeverrouillageFlags PreserveFlags,
    bool CreateRsaKeyIfMissing,
    bool CreatePublicKeyIfMissing,
    IReadOnlyList<string> OldDllsToCleanup);

public sealed record ModuleUninstallPlan(
    string InstallDir,
    string Clsid,
    string CredentialProviderRegPath,
    string ClsidRegPath,
    string OurRegPath,
    bool SetActifZero);

/// <summary>
/// Plan d'installation machine (testable, sans toucher le système).
/// Conserve Actif/BesoinResaisie/Domaine/Utilisateur ; ne recrée pas la clé TPM si présente.
/// </summary>
public static class ModuleInstallPlanner
{
    public const string ProviderFileName = "ProximiteDeverrouillageProvider.dll";
    public const string OurRegRelative = @"SOFTWARE\ProximitePC\Deverrouillage";
    public const string ClsidRegRelativePrefix = @"SOFTWARE\Classes\CLSID\";
    public const string CpRegRelativePrefix =
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\Authentication\Credential Providers\";

    public static ModuleInstallPlan PlanInstall(
        string installDir,
        string expectedSha256Hex,
        string clsid,
        SavedDeverrouillageFlags existingFlags,
        bool rsaKeyExists,
        bool publicKeyExists,
        bool canonicalDllLocked,
        DateTime utcNow,
        IReadOnlyList<string>? existingDllNamesInInstallDir = null)
    {
        var stamp = utcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var canonical = Path.Combine(installDir, ProviderFileName);
        string dest;
        ModuleDllCopyStrategy strategy;
        if (canonicalDllLocked)
        {
            dest = Path.Combine(installDir, $"ProximiteDeverrouillageProvider-{stamp}.dll");
            strategy = ModuleDllCopyStrategy.VersionedCopy;
        }
        else
        {
            dest = canonical;
            strategy = ModuleDllCopyStrategy.ReplaceCanonical;
        }

        var cleanup = new List<string>();
        if (existingDllNamesInInstallDir is not null)
        {
            foreach (var name in existingDllNamesInInstallDir)
            {
                if (name.StartsWith("ProximiteDeverrouillageProvider-", StringComparison.OrdinalIgnoreCase) &&
                    name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) &&
                    !name.Equals(Path.GetFileName(dest), StringComparison.OrdinalIgnoreCase))
                    cleanup.Add(Path.Combine(installDir, name));
                if (name.Contains(".bak-", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains(".old-", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("pending-delete", StringComparison.OrdinalIgnoreCase))
                    cleanup.Add(Path.Combine(installDir, name));
            }
        }

        return new ModuleInstallPlan(
            InstallDir: installDir,
            CanonicalDllPath: canonical,
            DestDllPath: dest,
            CopyStrategy: strategy,
            ExpectedSha256Hex: expectedSha256Hex.Trim().ToLowerInvariant(),
            Clsid: clsid,
            CredentialProviderRegPath: CpRegRelativePrefix + clsid,
            ClsidRegPath: ClsidRegRelativePrefix + clsid,
            OurRegPath: OurRegRelative,
            BackupDir: Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "ProximitePC", "Deverrouillage", "backup-" + stamp),
            PreserveFlags: existingFlags,
            CreateRsaKeyIfMissing: !rsaKeyExists,
            CreatePublicKeyIfMissing: !publicKeyExists,
            OldDllsToCleanup: cleanup);
    }

    public static ModuleUninstallPlan PlanUninstall(string installDir, string clsid) =>
        new(
            InstallDir: installDir,
            Clsid: clsid,
            CredentialProviderRegPath: CpRegRelativePrefix + clsid,
            ClsidRegPath: ClsidRegRelativePrefix + clsid,
            OurRegPath: OurRegRelative,
            SetActifZero: true);

    public static ModuleBinaryState CompareInstalledToEmbedded(
        string? installedDllPath,
        string? installedSha256Hex,
        string embeddedSha256Hex,
        bool moduleRegistered = false)
    {
        var got = installedSha256Hex?.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(got))
        {
            if (moduleRegistered || !string.IsNullOrWhiteSpace(installedDllPath))
                return ModuleBinaryState.Inconnu;
            return ModuleBinaryState.NonInstalle;
        }
        var emb = embeddedSha256Hex.Trim().ToLowerInvariant();
        return string.Equals(got, emb, StringComparison.Ordinal)
            ? ModuleBinaryState.AJour
            : ModuleBinaryState.MiseAJourDisponible;
    }

    public static string Sha256Hex(byte[] data)
    {
        var hash = SHA256.HashData(data);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public static string Sha256File(string path)
    {
        using var fs = File.OpenRead(path);
        var hash = SHA256.HashData(fs);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }
}
