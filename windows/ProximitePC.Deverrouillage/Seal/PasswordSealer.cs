using System.Runtime.InteropServices;
using System.Security;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;

namespace ProximiteDeverrouillage.Seal;

/// <summary>
/// Scellement mot de passe : RSA machine (TPM Platform Crypto Provider + NCRYPT_MACHINE_KEY_FLAG
/// si dispo, sinon Software KSP machine) puis couche DPAPI LocalMachine + entropie fixe.
/// Nom fixe documenté : <see cref="TpmKeyName"/>.
/// </summary>
public static class PasswordSealer
{
    public const string TpmKeyName = "ProximitePC-Deverrouillage-RSA";
    public const string TestKeyNamePrefix = "ProximitePC-TEST-";
    public static readonly byte[] DpapiEntropy = Encoding.UTF8.GetBytes("ProximitePC-Deverrouillage-DPAPI-v1");

    public sealed record SealResult(byte[] Blob, string KeyBackend, string KeyName, bool UsedTpm);

    public static bool TryProbePlatformCrypto(out string detail)
    {
        try
        {
            CngKey? probe = null;
            try
            {
                var name = TestKeyNamePrefix + Guid.NewGuid().ToString("N")[..8];
                var creation = new CngKeyCreationParameters
                {
                    Provider = new CngProvider("Microsoft Platform Crypto Provider"),
                    KeyCreationOptions = CngKeyCreationOptions.None,
                    ExportPolicy = CngExportPolicies.None,
                };
                creation.Parameters.Add(new CngProperty(
                    "Length",
                    BitConverter.GetBytes(2048),
                    CngPropertyOptions.None));
                probe = CngKey.Create(CngAlgorithm.Rsa, name, creation);
                detail = "TPM/Platform Crypto Provider accessible (clé de test utilisateur créée).";
                return true;
            }
            finally
            {
                if (probe is not null)
                {
                    probe.Delete();
                    probe.Dispose();
                }
            }
        }
        catch (Exception ex)
        {
            detail = "TPM/Platform Crypto Provider indisponible ici : " + ex.GetType().Name + " — repli logiciel prévu.";
            return false;
        }
    }

    /// <param name="machineKey">true = production (NCRYPT_MACHINE_KEY_FLAG). false = clé de TEST utilisateur.</param>
    public static SealResult SealPassword(SecureString password, string preferredKeyName = TpmKeyName, bool machineKey = true)
    {
        var plain = SecureStringToBytes(password);
        try
        {
            return SealBytes(plain, preferredKeyName, machineKey);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    public static SealResult SealBytes(byte[] plain, string preferredKeyName, bool machineKey)
    {
        bool usedTpm = false;
        string backend;
        CngKey key;
        // Clés de test : jamais TPM/Platform Crypto — Create() peut bloquer sans UI (CI GitHub).
        bool allowTpm = !preferredKeyName.StartsWith(TestKeyNamePrefix, StringComparison.Ordinal);
        try
        {
            key = OpenOrCreateRsaKey(preferredKeyName, preferTpm: allowTpm, machineKey, out usedTpm, out backend);
        }
        catch
        {
            key = OpenOrCreateRsaKey(preferredKeyName, preferTpm: false, machineKey, out usedTpm, out backend);
        }

        using (key)
        using (var rsa = new RSACng(key))
        {
            var encrypted = rsa.Encrypt(plain, RSAEncryptionPadding.OaepSHA256);
            try
            {
                var wrapped = ProtectedData.Protect(encrypted, DpapiEntropy, DataProtectionScope.LocalMachine);
                return new SealResult(wrapped, backend, preferredKeyName, usedTpm);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(encrypted);
            }
        }
    }

    public static byte[] UnsealPassword(byte[] blob, string keyName = TpmKeyName, bool machineKey = true)
    {
        var encrypted = ProtectedData.Unprotect(blob, DpapiEntropy, DataProtectionScope.LocalMachine);
        try
        {
            using var key = OpenExistingRsaKey(keyName, machineKey);
            using var rsa = new RSACng(key);
            return rsa.Decrypt(encrypted, RSAEncryptionPadding.OaepSHA256);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(encrypted);
        }
    }

    public static void DestroyKeyAndBlob(string keyName, string? blobPath, bool machineKey = true)
    {
        var openOpts = machineKey ? CngKeyOpenOptions.MachineKey : CngKeyOpenOptions.None;
        try
        {
            var provider = new CngProvider("Microsoft Platform Crypto Provider");
            if (CngKey.Exists(keyName, provider, openOpts))
            {
                using var k = CngKey.Open(keyName, provider, openOpts);
                k.Delete();
            }
        }
        catch { /* ignore */ }

        try
        {
            if (CngKey.Exists(keyName, CngProvider.MicrosoftSoftwareKeyStorageProvider, openOpts))
            {
                using var k = CngKey.Open(keyName, CngProvider.MicrosoftSoftwareKeyStorageProvider, openOpts);
                k.Delete();
            }
        }
        catch { /* ignore */ }

        if (!string.IsNullOrEmpty(blobPath) && File.Exists(blobPath))
        {
            try { File.Delete(blobPath); } catch { /* ignore */ }
        }
    }

    /// <summary>Racine machine (journaux, backups). Les secrets vont sous <see cref="DefaultDataDir"/>.</summary>
    public static string DefaultRootDir =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "ProximitePC", "Deverrouillage");

    /// <summary>Sous-dossier données (ACL Modifier pour l'utilisateur cible).</summary>
    public static string DefaultDataDir => Path.Combine(DefaultRootDir, "donnees");

    public static string DefaultBlobPath => Path.Combine(DefaultDataDir, "sealed-password.bin");

    public static string DefaultPublicKeyPath => Path.Combine(DefaultDataDir, "cle-rsa-publique.spki");

    public static string DefaultStatePath => Path.Combine(DefaultDataDir, "state.json");

    /// <summary>
    /// Chiffre avec une clé publique exportée (SPKI) — utilisable sans accès à la privée machine.
    /// Couche DPAPI LocalMachine + entropie ensuite (même format que <see cref="SealBytes"/>).
    /// </summary>
    public static SealResult SealBytesWithPublicKey(byte[] plain, byte[] subjectPublicKeyInfo, string backendLabel = "public-spki")
    {
        using var rsa = RSA.Create();
        rsa.ImportSubjectPublicKeyInfo(subjectPublicKeyInfo, out _);
        var encrypted = rsa.Encrypt(plain, RSAEncryptionPadding.OaepSHA256);
        try
        {
            var wrapped = ProtectedData.Protect(encrypted, DpapiEntropy, DataProtectionScope.LocalMachine);
            return new SealResult(wrapped, backendLabel, TpmKeyName, backendLabel.Contains("Platform", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(encrypted);
        }
    }

    public static SealResult SealPasswordWithPublicKey(SecureString password, byte[] subjectPublicKeyInfo, string backendLabel = "public-spki")
    {
        var plain = SecureStringToBytes(password);
        try
        {
            return SealBytesWithPublicKey(plain, subjectPublicKeyInfo, backendLabel);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    /// <summary>Exporte la publique SPKI d'une clé CNG existante (machine ou user).</summary>
    public static byte[] ExportSubjectPublicKeyInfo(string keyName, bool machineKey)
    {
        using var key = OpenExistingRsaKey(keyName, machineKey);
        using var rsa = new RSACng(key);
        return rsa.ExportSubjectPublicKeyInfo();
    }

    private static CngKey OpenOrCreateRsaKey(string name, bool preferTpm, bool machineKey, out bool usedTpm, out string backend)
    {
        usedTpm = false;
        var createOpts = machineKey ? CngKeyCreationOptions.MachineKey : CngKeyCreationOptions.None;
        var openOpts = machineKey ? CngKeyOpenOptions.MachineKey : CngKeyOpenOptions.None;

        if (preferTpm)
        {
            try
            {
                var provider = new CngProvider("Microsoft Platform Crypto Provider");
                if (CngKey.Exists(name, provider, openOpts))
                {
                    usedTpm = true;
                    backend = "Microsoft Platform Crypto Provider";
                    return CngKey.Open(name, provider, openOpts);
                }

                var creation = new CngKeyCreationParameters
                {
                    Provider = provider,
                    KeyCreationOptions = createOpts,
                    ExportPolicy = CngExportPolicies.None,
                };
                creation.Parameters.Add(new CngProperty(
                    "Length", BitConverter.GetBytes(2048), CngPropertyOptions.None));
                usedTpm = true;
                backend = "Microsoft Platform Crypto Provider";
                return CngKey.Create(CngAlgorithm.Rsa, name, creation);
            }
            catch
            {
                // fall through
            }
        }

        backend = "Microsoft Software Key Storage Provider";
        usedTpm = false;
        var soft = CngProvider.MicrosoftSoftwareKeyStorageProvider;
        if (CngKey.Exists(name, soft, openOpts))
            return CngKey.Open(name, soft, openOpts);

        var softCreation = new CngKeyCreationParameters
        {
            Provider = soft,
            KeyCreationOptions = createOpts,
            ExportPolicy = CngExportPolicies.None,
        };
        softCreation.Parameters.Add(new CngProperty(
            "Length", BitConverter.GetBytes(2048), CngPropertyOptions.None));
        return CngKey.Create(CngAlgorithm.Rsa, name, softCreation);
    }

    private static CngKey OpenExistingRsaKey(string name, bool machineKey)
    {
        var openOpts = machineKey ? CngKeyOpenOptions.MachineKey : CngKeyOpenOptions.None;
        try
        {
            var provider = new CngProvider("Microsoft Platform Crypto Provider");
            if (CngKey.Exists(name, provider, openOpts))
                return CngKey.Open(name, provider, openOpts);
        }
        catch { /* ignore */ }

        return CngKey.Open(name, CngProvider.MicrosoftSoftwareKeyStorageProvider, openOpts);
    }

    private static byte[] SecureStringToBytes(SecureString ss)
    {
        var bstr = Marshal.SecureStringToBSTR(ss);
        try
        {
            var len = ss.Length;
            var bytes = new byte[len * 2];
            Marshal.Copy(bstr, bytes, 0, bytes.Length);
            var utf8 = Encoding.Unicode.GetString(bytes);
            CryptographicOperations.ZeroMemory(bytes);
            return Encoding.UTF8.GetBytes(utf8);
        }
        finally
        {
            Marshal.ZeroFreeBSTR(bstr);
        }
    }
}

/// <summary>
/// Clé de pipe aléatoire 32 o : (a) scellée pour SYSTEM (RSA machine + DPAPI LM sous ProgramData),
/// (b) scellée pour l'exe (DPAPI CurrentUser sous %APPDATA%\ble-proximite\cle-pipe.dpapi).
/// </summary>
public static class PipeKeySealer
{
    public static readonly byte[] UserEntropy = Encoding.UTF8.GetBytes("ProximitePC-PipeKey-User-v1");

    public static string SystemBlobPath =>
        Path.Combine(PasswordSealer.DefaultDataDir, "cle-pipe-system.bin");

    /// <summary>Scelle la clé de pipe avec la publique SPKI (sans ouvrir la privée machine).</summary>
    public static void SealForSystemWithPublicKey(byte[] pipeKey32, byte[] subjectPublicKeyInfo, string backendLabel = "public-spki")
    {
        if (pipeKey32.Length != 32) throw new ArgumentException("32 octets", nameof(pipeKey32));
        var sealedResult = PasswordSealer.SealBytesWithPublicKey(pipeKey32, subjectPublicKeyInfo, backendLabel);
        var dir = Path.GetDirectoryName(SystemBlobPath)!;
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(SystemBlobPath, sealedResult.Blob);
    }

    /// <summary>
    /// Override du chemin utilisateur (tests uniquement : dossier temporaire).
    /// Null = %APPDATA%\ble-proximite\cle-pipe.dpapi. Jamais ProgramData.
    /// </summary>
    public static string? UserBlobPathOverride { get; set; }

    public static string UserBlobPath =>
        UserBlobPathOverride
        ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "ble-proximite", "cle-pipe.dpapi");

    public static byte[] Generate() => RandomNumberGenerator.GetBytes(32);

    public static void SealForSystem(byte[] pipeKey32, string? rsaKeyName = null, bool machineKey = true)
    {
        if (pipeKey32.Length != 32) throw new ArgumentException("32 octets", nameof(pipeKey32));
        var keyName = rsaKeyName ?? PasswordSealer.TpmKeyName;
        var sealedResult = PasswordSealer.SealBytes(pipeKey32, keyName, machineKey);
        var dir = Path.GetDirectoryName(SystemBlobPath)!;
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(SystemBlobPath, sealedResult.Blob);
        TryRestrictAclToSystemAndAdmins(dir);
        TryRestrictAclToSystemAndAdmins(SystemBlobPath);
    }

    public static void SealForUser(byte[] pipeKey32)
    {
        if (pipeKey32.Length != 32) throw new ArgumentException("32 octets", nameof(pipeKey32));
        var wrapped = ProtectedData.Protect(pipeKey32, UserEntropy, DataProtectionScope.CurrentUser);
        var dir = Path.GetDirectoryName(UserBlobPath)!;
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(UserBlobPath, wrapped);
    }

    public static byte[] UnsealForSystem(string? rsaKeyName = null, bool machineKey = true)
    {
        var blob = File.ReadAllBytes(SystemBlobPath);
        try
        {
            return PasswordSealer.UnsealPassword(blob, rsaKeyName ?? PasswordSealer.TpmKeyName, machineKey);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(blob);
        }
    }

    public static byte[] UnsealForUser()
    {
        var blob = File.ReadAllBytes(UserBlobPath);
        try
        {
            return ProtectedData.Unprotect(blob, UserEntropy, DataProtectionScope.CurrentUser);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(blob);
        }
    }

    public static void DestroyAll(string? rsaKeyName = null, bool machineKey = true, bool destroyRsa = false)
    {
        try { if (File.Exists(SystemBlobPath)) File.Delete(SystemBlobPath); } catch { /* ignore */ }
        try { if (File.Exists(UserBlobPath)) File.Delete(UserBlobPath); } catch { /* ignore */ }
        if (destroyRsa)
            PasswordSealer.DestroyKeyAndBlob(rsaKeyName ?? PasswordSealer.TpmKeyName, null, machineKey);
    }

    /// <summary>ACL SYSTEM + Administrateurs (best-effort ; ignore si non admin).</summary>
    public static void TryRestrictAclToSystemAndAdmins(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                var ds = new DirectorySecurity();
                ds.SetAccessRuleProtection(true, false);
                var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
                var admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
                ds.AddAccessRule(new FileSystemAccessRule(system, FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
                ds.AddAccessRule(new FileSystemAccessRule(admins, FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
                new DirectoryInfo(path).SetAccessControl(ds);
                return;
            }
            if (File.Exists(path))
            {
                var fs = new FileSecurity();
                fs.SetAccessRuleProtection(true, false);
                var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
                var admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
                fs.AddAccessRule(new FileSystemAccessRule(system, FileSystemRights.FullControl, AccessControlType.Allow));
                fs.AddAccessRule(new FileSystemAccessRule(admins, FileSystemRights.FullControl, AccessControlType.Allow));
                new FileInfo(path).SetAccessControl(fs);
            }
        }
        catch
        {
            // hors admin : fichier créé quand même ; ACL posée à l'install
        }
    }
}

/// <summary>Validation unique du mot de passe contre le domaine / machine (LogonUser).</summary>
public static class PasswordValidator
{
    public const int Logon32LogonNetwork = 3;
    public const int Logon32ProviderDefault = 0;

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool LogonUser(
        string lpszUsername,
        string? lpszDomain,
        string lpszPassword,
        int dwLogonType,
        int dwLogonProvider,
        out IntPtr phToken);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    public static bool ValidateOnce(string user, string? domain, SecureString password, out string message)
    {
        var bstr = Marshal.SecureStringToBSTR(password);
        try
        {
            var plain = Marshal.PtrToStringBSTR(bstr) ?? "";
            try
            {
                if (!LogonUser(user, domain, plain, Logon32LogonNetwork, Logon32ProviderDefault, out var token))
                {
                    message = "Mot de passe refusé par Windows (une seule tentative). Aucune sauvegarde.";
                    return false;
                }
                CloseHandle(token);
                message = "Mot de passe accepté.";
                return true;
            }
            finally
            {
                plain = new string('\0', plain.Length);
            }
        }
        finally
        {
            Marshal.ZeroFreeBSTR(bstr);
        }
    }
}

/// <summary>État persistant (sans secret).</summary>
public sealed class DeverrouillageState
{
    public bool Actif { get; set; }
    public bool BesoinResaisie { get; set; }
    public bool AppairageLimiteActif { get; set; }
    public long AppairageExpireUnixMs { get; set; }
    public string? DerniereUtilisationUtc { get; set; }
    public string? KeyBackend { get; set; }
    public bool UsedTpm { get; set; }
    public string? Message { get; set; }
    public string? DomaineNetBios { get; set; }
    public string? Utilisateur { get; set; }

    public static DeverrouillageState Load(string path)
    {
        if (!File.Exists(path)) return new DeverrouillageState();
        var json = File.ReadAllText(path);
        return System.Text.Json.JsonSerializer.Deserialize<DeverrouillageState>(json) ?? new DeverrouillageState();
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var json = System.Text.Json.JsonSerializer.Serialize(this, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(path, json);
    }
}
