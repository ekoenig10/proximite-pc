using System.IO;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using Microsoft.Win32;
using ProximiteDeverrouillage.Seal;

namespace ProximitePC.Services.Deverrouillage;

/// <summary>
/// Abstraction IO pour tests (aucun écriture réelle Program Files / HKLM en unit tests).
/// </summary>
public interface IModuleMachineIo
{
    bool FileExists(string path);
    bool DirectoryExists(string path);
    void CreateDirectory(string path);
    void WriteAllBytes(string path, byte[] data);
    void WriteAllText(string path, string text);
    byte[] ReadAllBytes(string path);
    void CopyFile(string source, string dest, bool overwrite);
    void TryDeleteFile(string path);
    bool TryMoveFile(string source, string dest);
    IReadOnlyList<string> EnumerateFileNames(string directory);
    SavedDeverrouillageFlags ReadOurFlags();
    void WriteOurFlags(SavedDeverrouillageFlags flags);
    void EnsureOurKeyDefaults();
    void RegisterComAndProvider(string clsid, string dllPath);
    void UnregisterComAndProvider(string clsid);
    void SetActifZero();
    bool RsaKeyExists();
    bool PublicKeyExists();
    void CreateRsaKeyAndPublicIfMissing(string userSid, bool createKey, bool createPublic);
    void ApplyInstallDirAcl(string installDir);
    void ApplyDataDirAcls(string userSid);
    void ApplyOurRegAcl(string userSid);
    void AppendEventsLog(string line);
    bool IsCanonicalDllLocked(string canonicalPath);
}

/// <summary>Installation / désinstallation machine (processus élevé uniquement).</summary>
public sealed class ModuleMachineInstaller
{
    public const string InstallArg = "--installer-module";
    public const string UninstallArg = "--desinstaller-module";

    private readonly IModuleMachineIo _io;

    public ModuleMachineInstaller(IModuleMachineIo io) => _io = io;

    public ModuleInstallPlan BuildPlan(byte[] dllBytes, string userSid, DateTime utcNow)
    {
        var sha = ModuleInstallPlanner.Sha256Hex(dllBytes);
        if (!string.Equals(sha, ModuleEmbeddedResource.ExpectedSha256Hex, StringComparison.OrdinalIgnoreCase))
            throw new CryptographicException("SHA-256 DLL ≠ métadonnée embarquée.");

        var installDir = DeverrouillagePaths.InstallDir;
        var names = _io.DirectoryExists(installDir)
            ? _io.EnumerateFileNames(installDir)
            : Array.Empty<string>();
        var canonical = Path.Combine(installDir, ModuleInstallPlanner.ProviderFileName);
        var locked = _io.FileExists(canonical) && _io.IsCanonicalDllLocked(canonical);

        return ModuleInstallPlanner.PlanInstall(
            installDir,
            sha,
            DeverrouillagePaths.Clsid,
            _io.ReadOurFlags(),
            _io.RsaKeyExists(),
            _io.PublicKeyExists(),
            locked,
            utcNow,
            names);
    }

    public string ExecuteInstall(byte[] dllBytes, string userSid, DateTime? utcNow = null)
    {
        var now = utcNow ?? DateTime.UtcNow;
        var plan = BuildPlan(dllBytes, userSid, now);

        _io.CreateDirectory(plan.InstallDir);
        _io.CreateDirectory(plan.BackupDir);
        _io.CreateDirectory(PasswordSealer.DefaultRootDir);
        _io.CreateDirectory(PasswordSealer.DefaultDataDir);

        // Nettoyage best-effort des anciennes copies versionnées si libres.
        foreach (var old in plan.OldDllsToCleanup)
            _io.TryDeleteFile(old);

        if (plan.CopyStrategy == ModuleDllCopyStrategy.ReplaceCanonical &&
            _io.FileExists(plan.CanonicalDllPath))
        {
            var bak = Path.Combine(plan.InstallDir,
                $"ProximiteDeverrouillageProvider.bak-{now:yyyyMMdd-HHmmss}.dll");
            if (!_io.TryMoveFile(plan.CanonicalDllPath, bak))
            {
                // Verrouillage apparu entre plan et exécution → bascule versionnée.
                plan = plan with
                {
                    DestDllPath = Path.Combine(plan.InstallDir,
                        $"ProximiteDeverrouillageProvider-{now:yyyyMMdd-HHmmss}.dll"),
                    CopyStrategy = ModuleDllCopyStrategy.VersionedCopy,
                };
            }
        }

        _io.WriteAllBytes(plan.DestDllPath, dllBytes);
        _io.WriteAllText(plan.DestDllPath + ".sha256", plan.ExpectedSha256Hex);

        _io.ApplyInstallDirAcl(plan.InstallDir);
        _io.RegisterComAndProvider(plan.Clsid, plan.DestDllPath);
        _io.ApplyOurRegAcl(userSid);
        _io.ApplyDataDirAcls(userSid);
        _io.WriteOurFlags(plan.PreserveFlags);
        _io.EnsureOurKeyDefaults();

        _io.CreateRsaKeyAndPublicIfMissing(
            userSid,
            plan.CreateRsaKeyIfMissing,
            plan.CreatePublicKeyIfMissing);

        // Re-poser les flags après création clé (ne jamais les perdre).
        _io.WriteOurFlags(plan.PreserveFlags);

        _io.AppendEventsLog(
            $"{now:o} INFO install-machine OK dll={plan.ExpectedSha256Hex} sid={userSid} dest={plan.DestDllPath}");
        return plan.DestDllPath;
    }

    public void ExecuteUninstall()
    {
        var plan = ModuleInstallPlanner.PlanUninstall(
            DeverrouillagePaths.InstallDir, DeverrouillagePaths.Clsid);
        _io.UnregisterComAndProvider(plan.Clsid);
        if (plan.SetActifZero)
            _io.SetActifZero();
        _io.AppendEventsLog($"{DateTime.UtcNow:o} INFO uninstall-machine OK");
    }
}

/// <summary>Implémentation réelle (uniquement dans le processus élevé).</summary>
public sealed class RealModuleMachineIo : IModuleMachineIo
{
    private static readonly SecurityIdentifier SidSystem = new(WellKnownSidType.LocalSystemSid, null);
    private static readonly SecurityIdentifier SidAdmins = new(WellKnownSidType.BuiltinAdministratorsSid, null);
    private static readonly SecurityIdentifier SidUsers = new(WellKnownSidType.BuiltinUsersSid, null);

    public bool FileExists(string path) => File.Exists(path);
    public bool DirectoryExists(string path) => Directory.Exists(path);
    public void CreateDirectory(string path) => Directory.CreateDirectory(path);
    public void WriteAllBytes(string path, byte[] data) => File.WriteAllBytes(path, data);
    public void WriteAllText(string path, string text) => File.WriteAllText(path, text);
    public byte[] ReadAllBytes(string path) => File.ReadAllBytes(path);
    public void CopyFile(string source, string dest, bool overwrite) => File.Copy(source, dest, overwrite);

    public void TryDeleteFile(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch { /* DLL peut rester verrouillée par LogonUI */ }
    }

    public bool TryMoveFile(string source, string dest)
    {
        try
        {
            if (File.Exists(dest)) File.Delete(dest);
            File.Move(source, dest);
            return true;
        }
        catch { return false; }
    }

    public IReadOnlyList<string> EnumerateFileNames(string directory)
    {
        if (!Directory.Exists(directory)) return Array.Empty<string>();
        return Directory.GetFiles(directory).Select(Path.GetFileName).Where(n => n is not null).Cast<string>().ToList();
    }

    public SavedDeverrouillageFlags ReadOurFlags()
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var k = baseKey.OpenSubKey(ModuleInstallPlanner.OurRegRelative, writable: false);
            if (k is null) return new SavedDeverrouillageFlags(false, null, null, null, null);
            return new SavedDeverrouillageFlags(
                true,
                k.GetValue("Actif") as int?,
                k.GetValue("BesoinResaisie") as int?,
                k.GetValue("Domaine") as string,
                k.GetValue("Utilisateur") as string);
        }
        catch
        {
            return new SavedDeverrouillageFlags(false, null, null, null, null);
        }
    }

    public void WriteOurFlags(SavedDeverrouillageFlags flags)
    {
        using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var k = baseKey.CreateSubKey(ModuleInstallPlanner.OurRegRelative, true)
            ?? throw new InvalidOperationException("HKLM Deverrouillage inaccessible.");
        if (flags.HadKey)
        {
            if (flags.Actif is int a) k.SetValue("Actif", a, RegistryValueKind.DWord);
            if (flags.BesoinResaisie is int b) k.SetValue("BesoinResaisie", b, RegistryValueKind.DWord);
            if (flags.Domaine is string d) k.SetValue("Domaine", d, RegistryValueKind.String);
            if (flags.Utilisateur is string u) k.SetValue("Utilisateur", u, RegistryValueKind.String);
        }
        else
        {
            if (k.GetValue("Actif") is null) k.SetValue("Actif", 0, RegistryValueKind.DWord);
            if (k.GetValue("BesoinResaisie") is null) k.SetValue("BesoinResaisie", 1, RegistryValueKind.DWord);
        }
    }

    public void EnsureOurKeyDefaults()
    {
        using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var k = baseKey.CreateSubKey(ModuleInstallPlanner.OurRegRelative, true);
        if (k is null) return;
        if (k.GetValue("Actif") is null) k.SetValue("Actif", 0, RegistryValueKind.DWord);
        if (k.GetValue("BesoinResaisie") is null) k.SetValue("BesoinResaisie", 1, RegistryValueKind.DWord);
    }

    public void RegisterComAndProvider(string clsid, string dllPath)
    {
        using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using (var clsidKey = baseKey.CreateSubKey(ModuleInstallPlanner.ClsidRegRelativePrefix + clsid, true)
               ?? throw new InvalidOperationException("CLSID"))
        {
            clsidKey.SetValue(null, "Proximite PC Deverrouillage Provider");
            using var inproc = clsidKey.CreateSubKey("InprocServer32", true)
                ?? throw new InvalidOperationException("InprocServer32");
            inproc.SetValue(null, dllPath);
            inproc.SetValue("ThreadingModel", "Apartment");
        }
        using var cp = baseKey.CreateSubKey(ModuleInstallPlanner.CpRegRelativePrefix + clsid, true)
            ?? throw new InvalidOperationException("Credential Provider");
        cp.SetValue(null, "Proximite PC Deverrouillage");
    }

    public void UnregisterComAndProvider(string clsid)
    {
        using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        baseKey.DeleteSubKeyTree(ModuleInstallPlanner.CpRegRelativePrefix + clsid, throwOnMissingSubKey: false);
        baseKey.DeleteSubKeyTree(ModuleInstallPlanner.ClsidRegRelativePrefix + clsid, throwOnMissingSubKey: false);
    }

    public void SetActifZero()
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var k = baseKey.OpenSubKey(ModuleInstallPlanner.OurRegRelative, writable: true);
            k?.SetValue("Actif", 0, RegistryValueKind.DWord);
        }
        catch { /* best-effort */ }
    }

    public bool RsaKeyExists()
    {
        try
        {
            var openOpts = CngKeyOpenOptions.MachineKey;
            if (CngKey.Exists(PasswordSealer.TpmKeyName, new CngProvider("Microsoft Platform Crypto Provider"), openOpts))
                return true;
            if (CngKey.Exists(PasswordSealer.TpmKeyName, CngProvider.MicrosoftSoftwareKeyStorageProvider, openOpts))
                return true;
        }
        catch { /* absent */ }
        return false;
    }

    public bool PublicKeyExists() =>
        File.Exists(PasswordSealer.DefaultPublicKeyPath) &&
        new FileInfo(PasswordSealer.DefaultPublicKeyPath).Length > 0;

    public void CreateRsaKeyAndPublicIfMissing(string userSid, bool createKey, bool createPublic)
    {
        if (!createKey && !createPublic) return;
        // shortcut: logique alignée Setup --installer-machine sans --force (n'écrase jamais une clé existante).
        if (!createKey && createPublic && RsaKeyExists())
        {
            ExportPublicIfMissing();
            return;
        }
        if (!createKey) return;

        bool usedTpm;
        using var key = OpenOrCreateRsa(out usedTpm);
        ApplyPrivateKeyAcl(key);
        if (createPublic || !PublicKeyExists())
        {
            Directory.CreateDirectory(PasswordSealer.DefaultDataDir);
            using var rsa = new RSACng(key);
            var spki = rsa.ExportSubjectPublicKeyInfo();
            File.WriteAllBytes(PasswordSealer.DefaultPublicKeyPath, spki);
            AllowUsersReadFile(PasswordSealer.DefaultPublicKeyPath);
        }
        _ = userSid;
        _ = usedTpm;
    }

    private void ExportPublicIfMissing()
    {
        if (PublicKeyExists()) return;
        var openOpts = CngKeyOpenOptions.MachineKey;
        CngKey? key = null;
        try
        {
            try
            {
                key = CngKey.Open(PasswordSealer.TpmKeyName,
                    new CngProvider("Microsoft Platform Crypto Provider"), openOpts);
            }
            catch
            {
                key = CngKey.Open(PasswordSealer.TpmKeyName,
                    CngProvider.MicrosoftSoftwareKeyStorageProvider, openOpts);
            }
            Directory.CreateDirectory(PasswordSealer.DefaultDataDir);
            using var rsa = new RSACng(key);
            File.WriteAllBytes(PasswordSealer.DefaultPublicKeyPath, rsa.ExportSubjectPublicKeyInfo());
            AllowUsersReadFile(PasswordSealer.DefaultPublicKeyPath);
        }
        finally { key?.Dispose(); }
    }

    private static CngKey OpenOrCreateRsa(out bool usedTpm)
    {
        var openOpts = CngKeyOpenOptions.MachineKey;
        var createOpts = CngKeyCreationOptions.MachineKey;
        try
        {
            var provider = new CngProvider("Microsoft Platform Crypto Provider");
            if (CngKey.Exists(PasswordSealer.TpmKeyName, provider, openOpts))
            {
                usedTpm = true;
                return CngKey.Open(PasswordSealer.TpmKeyName, provider, openOpts);
            }
            var creation = new CngKeyCreationParameters
            {
                Provider = provider,
                KeyCreationOptions = createOpts,
                ExportPolicy = CngExportPolicies.None,
            };
            creation.Parameters.Add(new CngProperty("Length", BitConverter.GetBytes(2048), CngPropertyOptions.None));
            usedTpm = true;
            return CngKey.Create(CngAlgorithm.Rsa, PasswordSealer.TpmKeyName, creation);
        }
        catch
        {
            usedTpm = false;
        }

        var soft = CngProvider.MicrosoftSoftwareKeyStorageProvider;
        if (CngKey.Exists(PasswordSealer.TpmKeyName, soft, openOpts))
            return CngKey.Open(PasswordSealer.TpmKeyName, soft, openOpts);
        var softCreation = new CngKeyCreationParameters
        {
            Provider = soft,
            KeyCreationOptions = createOpts,
            ExportPolicy = CngExportPolicies.None,
        };
        softCreation.Parameters.Add(new CngProperty("Length", BitConverter.GetBytes(2048), CngPropertyOptions.None));
        return CngKey.Create(CngAlgorithm.Rsa, PasswordSealer.TpmKeyName, softCreation);
    }

    private static void ApplyPrivateKeyAcl(CngKey key)
    {
        try
        {
            var sd = new RawSecurityDescriptor(ControlFlags.DiscretionaryAclPresent, SidSystem, SidSystem, null, null);
            var dacl = new RawAcl(2, 2);
            const int genericAll = unchecked((int)0xF0000000);
            dacl.InsertAce(0, new CommonAce(AceFlags.None, AceQualifier.AccessAllowed, genericAll, SidSystem, false, null));
            dacl.InsertAce(1, new CommonAce(AceFlags.None, AceQualifier.AccessAllowed, genericAll, SidAdmins, false, null));
            sd.DiscretionaryAcl = dacl;
            var binary = new byte[sd.BinaryLength];
            sd.GetBinaryForm(binary, 0);
            _ = NCryptSetProperty(key.Handle.DangerousGetHandle(), "Security Descr", binary, binary.Length, 0x4);
        }
        catch { /* WARN best-effort */ }
    }

    public void ApplyInstallDirAcl(string installDir)
    {
        var di = new DirectoryInfo(installDir);
        var ds = new DirectorySecurity();
        ds.SetAccessRuleProtection(true, false);
        ds.AddAccessRule(new FileSystemAccessRule(SidSystem, FileSystemRights.FullControl,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        ds.AddAccessRule(new FileSystemAccessRule(SidAdmins, FileSystemRights.FullControl,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        ds.AddAccessRule(new FileSystemAccessRule(SidUsers, FileSystemRights.ReadAndExecute,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        di.SetAccessControl(ds);
    }

    public void ApplyDataDirAcls(string userSid)
    {
        var user = new SecurityIdentifier(userSid);
        Directory.CreateDirectory(PasswordSealer.DefaultRootDir);
        Directory.CreateDirectory(PasswordSealer.DefaultDataDir);
        SetDirAcl(PasswordSealer.DefaultRootDir, includeUsersRead: true, targetModify: null);
        SetDirAcl(PasswordSealer.DefaultDataDir, includeUsersRead: false, targetModify: user);
    }

    public void ApplyOurRegAcl(string userSid)
    {
        var user = new SecurityIdentifier(userSid);
        using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var key = baseKey.CreateSubKey(ModuleInstallPlanner.OurRegRelative, true)
            ?? throw new InvalidOperationException("registre");
        var rs = key.GetAccessControl();
        rs.SetAccessRuleProtection(true, false);
        rs.AddAccessRule(new RegistryAccessRule(SidSystem, RegistryRights.FullControl,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        rs.AddAccessRule(new RegistryAccessRule(SidAdmins, RegistryRights.FullControl,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        rs.AddAccessRule(new RegistryAccessRule(user,
            RegistryRights.SetValue | RegistryRights.QueryValues | RegistryRights.ReadKey,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        key.SetAccessControl(rs);
    }

    public void AppendEventsLog(string line)
    {
        try
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "ProximitePC", "Deverrouillage");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "events.log"), line + Environment.NewLine);
        }
        catch { /* best-effort */ }
    }

    public bool IsCanonicalDllLocked(string canonicalPath)
    {
        try
        {
            using var fs = new FileStream(canonicalPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return false;
        }
        catch (IOException) { return true; }
        catch (UnauthorizedAccessException) { return true; }
        catch { return false; }
    }

    private static void SetDirAcl(string path, bool includeUsersRead, SecurityIdentifier? targetModify)
    {
        var di = new DirectoryInfo(path);
        var ds = new DirectorySecurity();
        ds.SetAccessRuleProtection(true, false);
        ds.AddAccessRule(new FileSystemAccessRule(SidSystem, FileSystemRights.FullControl,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        ds.AddAccessRule(new FileSystemAccessRule(SidAdmins, FileSystemRights.FullControl,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        if (includeUsersRead)
        {
            ds.AddAccessRule(new FileSystemAccessRule(SidUsers, FileSystemRights.ReadAndExecute,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        }
        if (targetModify is not null)
        {
            ds.AddAccessRule(new FileSystemAccessRule(targetModify, FileSystemRights.Modify,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        }
        di.SetAccessControl(ds);
    }

    private static void AllowUsersReadFile(string path)
    {
        var fi = new FileInfo(path);
        var fs = fi.GetAccessControl();
        fs.SetAccessRuleProtection(true, false);
        foreach (FileSystemAccessRule r in fs.GetAccessRules(true, true, typeof(SecurityIdentifier)))
            fs.RemoveAccessRule(r);
        fs.AddAccessRule(new FileSystemAccessRule(SidSystem, FileSystemRights.FullControl, AccessControlType.Allow));
        fs.AddAccessRule(new FileSystemAccessRule(SidAdmins, FileSystemRights.FullControl, AccessControlType.Allow));
        fs.AddAccessRule(new FileSystemAccessRule(SidUsers, FileSystemRights.ReadAndExecute, AccessControlType.Allow));
        fi.SetAccessControl(fs);
    }

    [System.Runtime.InteropServices.DllImport("ncrypt.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int NCryptSetProperty(IntPtr hObject, string pszProperty, byte[] pbInput, int cbInput, int dwFlags);
}
