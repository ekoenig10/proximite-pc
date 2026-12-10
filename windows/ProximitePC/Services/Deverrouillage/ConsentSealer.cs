using System.IO;
using System.Security;
using System.Security.Cryptography;
using Microsoft.Win32;
using ProximiteDeverrouillage.Seal;

namespace ProximitePC.Services.Deverrouillage;

/// <summary>
/// Même logique que Config.exe : publique machine + DPAPI LM + clé pipe user/system.
/// Session utilisateur non élevée. Aucun journal du secret.
/// </summary>
public sealed class ConsentSealer : IPasswordConsentSealer
{
    private readonly string _blobPath;
    private readonly string _pubKeyPath;
    private readonly string _statePath;

    public ConsentSealer(
        string? blobPath = null,
        string? pubKeyPath = null,
        string? statePath = null)
    {
        _blobPath = blobPath ?? DeverrouillagePaths.SealedPasswordPath;
        _pubKeyPath = pubKeyPath ?? DeverrouillagePaths.PublicKeyPath;
        _statePath = statePath ?? DeverrouillagePaths.StatePath;
    }

    public PasswordSealResult SealWithConsent(SecureString password, bool consentGiven)
    {
        if (!consentGiven)
            return new PasswordSealResult(false, "Cochez la case de consentement pour continuer.");
        if (password.Length == 0)
            return new PasswordSealResult(false, "Saisissez votre mot de passe.");
        if (!File.Exists(_pubKeyPath))
            return new PasswordSealResult(false, "Clé publique absente. Installez d'abord le module.");

        var user = Environment.UserName;
        var domain = Environment.UserDomainName;
        if (!PasswordValidator.ValidateOnce(user, domain, password, out var msg))
            return new PasswordSealResult(false, msg);

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_blobPath)!);
            var spki = File.ReadAllBytes(_pubKeyPath);
            var sealedResult = PasswordSealer.SealPasswordWithPublicKey(password, spki, "public-spki+dpapi-lm");
            File.WriteAllBytes(_blobPath, sealedResult.Blob);

            var pipeKey = PipeKeySealer.Generate();
            try
            {
                PipeKeySealer.SealForSystemWithPublicKey(pipeKey, spki, "public-spki+dpapi-lm");
                PipeKeySealer.SealForUser(pipeKey);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(pipeKey);
            }

            var state = DeverrouillageState.Load(_statePath);
            state.Actif = true;
            state.BesoinResaisie = false;
            state.DomaineNetBios = domain;
            state.Utilisateur = user;
            state.KeyBackend = sealedResult.KeyBackend;
            state.UsedTpm = sealedResult.UsedTpm;
            state.Message = "Mot de passe scellé depuis ProximitePC.";
            state.Save(_statePath);
            TryWriteRegistryIdentity(1, 0, domain, user);
            return new PasswordSealResult(true, "Mot de passe autorisé et scellé.");
        }
        catch (UnauthorizedAccessException)
        {
            return new PasswordSealResult(false,
                "Accès refusé sur donnees\\. Relancez l'installateur (ACL utilisateur cible).");
        }
        catch (Exception ex)
        {
            return new PasswordSealResult(false, "Échec du scellement : " + ex.GetType().Name);
        }
    }

    public PasswordSealTestResult TestSealedArtifacts()
    {
        if (!File.Exists(_pubKeyPath))
            return new PasswordSealTestResult(false, "Clé publique machine absente.");
        if (!File.Exists(_blobPath))
            return new PasswordSealTestResult(false, "Blob scellé absent.");
        var len = new FileInfo(_blobPath).Length;
        if (len < 64)
            return new PasswordSealTestResult(false, "Blob scellé trop court (format invalide).");
        if (!File.Exists(PipeKeySealer.UserBlobPath))
            return new PasswordSealTestResult(false, "Clé pipe utilisateur absente.");
        // Ne desceller JAMAIS en clair — présence + taille seulement.
        return new PasswordSealTestResult(true,
            $"Scellement OK (blob {len} o, clé publique et clé pipe présentes).");
    }

    public PasswordRevokeResult RevokeUserArtifacts()
    {
        bool deletedBlob = false, deletedPipeUser = false;
        string? adminHint = null;
        try
        {
            if (File.Exists(_blobPath))
            {
                File.Delete(_blobPath);
                deletedBlob = true;
            }
        }
        catch (UnauthorizedAccessException)
        {
            adminHint = "Le blob machine exige parfois les droits admin (désinstaller le module).";
        }
        catch { /* ignore */ }

        try
        {
            if (File.Exists(PipeKeySealer.UserBlobPath))
            {
                File.Delete(PipeKeySealer.UserBlobPath);
                deletedPipeUser = true;
            }
        }
        catch { /* ignore */ }

        try
        {
            if (File.Exists(PipeKeySealer.SystemBlobPath))
                File.Delete(PipeKeySealer.SystemBlobPath);
        }
        catch (UnauthorizedAccessException)
        {
            adminHint ??= "cle-pipe-system.bin non effaçable sans admin — utilisez « Désinstaller le module ».";
        }
        catch { /* ignore */ }

        var state = DeverrouillageState.Load(_statePath);
        state.Actif = false;
        state.BesoinResaisie = false;
        state.KeyBackend = null;
        state.UsedTpm = false;
        state.Message = "Révocation utilisateur.";
        try { state.Save(_statePath); } catch { /* ignore */ }
        TryWriteRegistryIdentity(0, 0, null, null);

        bool ok = deletedBlob || deletedPipeUser || !File.Exists(_blobPath);
        var msg = ok
            ? "Blob et/ou clé pipe utilisateur effacés."
            : "Rien à effacer ou accès refusé.";
        if (adminHint is not null) msg += " " + adminHint;
        return new PasswordRevokeResult(ok, msg, NeedsAdminForRemainder: adminHint is not null);
    }

    private static void TryWriteRegistryIdentity(int actif, int besoinResaisie, string? domain, string? user)
    {
        void Write(RegistryKey? k)
        {
            if (k is null) return;
            using (k)
            {
                k.SetValue("Actif", actif, RegistryValueKind.DWord);
                k.SetValue("BesoinResaisie", besoinResaisie, RegistryValueKind.DWord);
                if (!string.IsNullOrEmpty(domain))
                    k.SetValue("Domaine", domain, RegistryValueKind.String);
                if (!string.IsNullOrEmpty(user))
                    k.SetValue("Utilisateur", user, RegistryValueKind.String);
            }
        }

        try { Write(Registry.LocalMachine.OpenSubKey(@"SOFTWARE\ProximitePC\Deverrouillage", writable: true)); }
        catch { /* ACL absente */ }
        try { Write(Registry.CurrentUser.CreateSubKey(@"SOFTWARE\ProximitePC\Deverrouillage")); }
        catch { /* silencieux */ }
    }
}
