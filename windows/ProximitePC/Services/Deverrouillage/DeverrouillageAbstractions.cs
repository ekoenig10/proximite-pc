using System.IO;
using System.Security;
using System.Security.AccessControl;
using Microsoft.Win32;

namespace ProximitePC.Services.Deverrouillage;

/// <summary>Existence de fichiers / dossiers (injectable — jamais ProgramData réel en tests).</summary>
public interface IFileSystemProbe
{
    bool FileExists(string path);
    bool DirectoryExists(string path);
    long? FileLength(string path);
}

/// <summary>Registre injectable (détection CLSID + identité déverrouillage HKLM/HKCU).</summary>
public interface IRegistryProbe
{
    bool KeyExists(RegistryHive hive, string subKey);
    bool TryGetDword(RegistryHive hive, string subKey, string name, out int value);
    bool TryGetString(RegistryHive hive, string subKey, string name, out string? value);
    /// <summary>
    /// Écriture. createIfMissing=false → ouverture SetValue|QueryValues uniquement (ACL Setup HKLM).
    /// createIfMissing=true → CreateSubKey (HKCU).
    /// </summary>
    RegistryWriteResult TryWriteValues(
        RegistryHive hive,
        string subKey,
        IReadOnlyList<RegistryValueWrite> values,
        bool createIfMissing);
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

    public bool TryGetDword(RegistryHive hive, string subKey, string name, out int value)
    {
        value = 0;
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
            using var k = baseKey.OpenSubKey(subKey, writable: false);
            if (k is null) return false;
            var raw = k.GetValue(name);
            if (raw is int i) { value = i; return true; }
            if (raw is long l) { value = (int)l; return true; }
            return false;
        }
        catch { return false; }
    }

    public bool TryGetString(RegistryHive hive, string subKey, string name, out string? value)
    {
        value = null;
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
            using var k = baseKey.OpenSubKey(subKey, writable: false);
            if (k is null) return false;
            if (k.GetValue(name) is string s)
            {
                value = s;
                return true;
            }
            return false;
        }
        catch { return false; }
    }

    public RegistryWriteResult TryWriteValues(
        RegistryHive hive,
        string subKey,
        IReadOnlyList<RegistryValueWrite> values,
        bool createIfMissing)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
            RegistryKey? key;
            if (createIfMissing)
            {
                key = baseKey.CreateSubKey(subKey, writable: true);
            }
            else
            {
                // Droits minimaux = ACL Setup (SetValue + ReadKey), sans CreateSubKey.
                key = baseKey.OpenSubKey(
                    subKey,
                    RegistryKeyPermissionCheck.ReadWriteSubTree,
                    RegistryRights.SetValue | RegistryRights.QueryValues);
                if (key is null)
                    return RegistryWriteResult.KeyMissing();
            }

            if (key is null)
                return RegistryWriteResult.Failed("ouverture registre impossible");

            using (key)
            {
                foreach (var v in values)
                    key.SetValue(v.Name, v.Value, v.Kind);
            }
            return RegistryWriteResult.Success();
        }
        catch (UnauthorizedAccessException)
        {
            return RegistryWriteResult.AccessDenied(DeverrouillageRegistry.AccessDeniedUserMessage);
        }
        catch (SecurityException)
        {
            return RegistryWriteResult.AccessDenied(DeverrouillageRegistry.AccessDeniedUserMessage);
        }
        catch (Exception ex)
        {
            return RegistryWriteResult.Failed("écriture registre échouée : " + ex.GetType().Name);
        }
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
