using System.IO;
using ProximiteDeverrouillage.Protocol;
using ProximiteDeverrouillage.Seal;

namespace ProximitePC.Services.Deverrouillage;

/// <summary>Chemins et constantes du module (lecture seule côté détection).</summary>
public static class DeverrouillagePaths
{
    public const string Clsid = UnlockConstants.Clsid;
    public const string PackageFileName = "ProximitePC-Deverrouillage.zip";
    public const string PackageVersion = "1.5.0";

    public static string CredentialProviderRegPath =>
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\Authentication\Credential Providers\" + Clsid;

    public static string InstallDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            "ProximitePC", "Deverrouillage");

    public static string DataDir => PasswordSealer.DefaultDataDir;
    public static string SealedPasswordPath => PasswordSealer.DefaultBlobPath;
    public static string PublicKeyPath => PasswordSealer.DefaultPublicKeyPath;
    public static string StatePath => PasswordSealer.DefaultStatePath;
    public static string PipeKeyUserPath => PipeKeySealer.UserBlobPath;
    public static string SystemPipeKeyPath => PipeKeySealer.SystemBlobPath;

    public static string PackageExtractRoot =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ProximitePC", "deverrouillage-paquet");

    public static string PackageExtractDir(string version) =>
        Path.Combine(PackageExtractRoot, version);

    public static string InstallScriptPs1(string packageDir) =>
        Path.Combine(packageDir, "scripts", "Installer-Deverrouillage.ps1");

    public static string InstallScriptCmd(string packageDir) =>
        Path.Combine(packageDir, "Installer-Deverrouillage.cmd");

    public static string UninstallScriptPs1(string packageDir) =>
        Path.Combine(packageDir, "scripts", "Desinstaller-Deverrouillage.ps1");
}
