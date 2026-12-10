using System.IO;
using System.Security;
using Microsoft.Win32;

namespace ProximitePC.Services.Deverrouillage;

/// <summary>Existence de fichiers / dossiers (injectable — jamais ProgramData réel en tests).</summary>
public interface IFileSystemProbe
{
    bool FileExists(string path);
    bool DirectoryExists(string path);
    long? FileLength(string path);
}

/// <summary>Lecture registre seule (détection CLSID).</summary>
public interface IRegistryProbe
{
    bool KeyExists(RegistryHive hive, string subKey);
}

/// <summary>ShellExecute verb runas — jamais appelé réellement dans les tests.</summary>
public interface IElevatedProcessLauncher
{
    bool TryLaunchElevated(string fileName, string arguments, out string? errorMessage);
}

/// <summary>Scellement mot de passe (faux en tests : aucun secret réel).</summary>
public interface IPasswordConsentSealer
{
    PasswordSealResult SealWithConsent(SecureString password, bool consentGiven);
    PasswordSealTestResult TestSealedArtifacts();
    PasswordRevokeResult RevokeUserArtifacts();
}

public sealed record PasswordSealResult(bool Ok, string Message);
public sealed record PasswordSealTestResult(bool Ok, string Message);
public sealed record PasswordRevokeResult(bool Ok, string Message, bool NeedsAdminForRemainder);

public sealed class RealFileSystemProbe : IFileSystemProbe
{
    public bool FileExists(string path) => File.Exists(path);
    public bool DirectoryExists(string path) => Directory.Exists(path);
    public long? FileLength(string path)
    {
        try { return File.Exists(path) ? new FileInfo(path).Length : null; }
        catch { return null; }
    }
}

public sealed class RealRegistryProbe : IRegistryProbe
{
    public bool KeyExists(RegistryHive hive, string subKey)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
            using var k = baseKey.OpenSubKey(subKey, writable: false);
            return k is not null;
        }
        catch { return false; }
    }
}

public sealed class ShellExecuteElevatedLauncher : IElevatedProcessLauncher
{
    public bool TryLaunchElevated(string fileName, string arguments, out string? errorMessage)
    {
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                UseShellExecute = true,
                Verb = "runas",
            };
            System.Diagnostics.Process.Start(psi);
            errorMessage = null;
            return true;
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            errorMessage = ex.NativeErrorCode == 1223
                ? "Élévation annulée (UAC)."
                : "Élévation refusée : " + ex.Message;
            return false;
        }
        catch (Exception ex)
        {
            errorMessage = "Lancement élevé échoué : " + ex.GetType().Name;
            return false;
        }
    }
}
