using Microsoft.Win32;

namespace ProximitePC.Services.Deverrouillage;

public enum RegistryWriteStatus
{
    Ok,
    KeyMissing,
    AccessDenied,
    Failed,
}

public readonly record struct RegistryValueWrite(string Name, object Value, RegistryValueKind Kind);

public readonly record struct RegistryWriteResult(RegistryWriteStatus Status, string Message)
{
    public bool Ok => Status == RegistryWriteStatus.Ok;

    public static RegistryWriteResult Success() => new(RegistryWriteStatus.Ok, "");

    public static RegistryWriteResult KeyMissing() =>
        new(RegistryWriteStatus.KeyMissing, "clé registre absente");

    public static RegistryWriteResult AccessDenied(string message) =>
        new(RegistryWriteStatus.AccessDenied, message);

    public static RegistryWriteResult Failed(string message) =>
        new(RegistryWriteStatus.Failed, message);
}

/// <summary>
/// Sync identité Actif/BesoinResaisie comme le provider C++ (HKLM prioritaire, sinon HKCU).
/// Écriture HKLM avec SetValue|QueryValues uniquement (ACL Setup : pas CreateSubKey).
/// </summary>
public static class DeverrouillageRegistry
{
    public const string SubKey = @"SOFTWARE\ProximitePC\Deverrouillage";

    public const string AccessDeniedUserMessage =
        "réglages Windows non mis à jour : accès refusé — réessayez via le bouton d'activation";

    public static RegistryWriteResult TryWriteIdentity(
        IRegistryProbe registry,
        int actif,
        int besoinResaisie,
        string? domain,
        string? user)
    {
        var values = BuildValues(actif, besoinResaisie, domain, user);
        bool hklmExists = registry.KeyExists(RegistryHive.LocalMachine, SubKey);
        var machine = registry.TryWriteValues(
            RegistryHive.LocalMachine, SubKey, values, createIfMissing: false);

        if (hklmExists && machine.Status != RegistryWriteStatus.Ok)
        {
            return machine.Status == RegistryWriteStatus.AccessDenied
                ? machine
                : RegistryWriteResult.AccessDenied(AccessDeniedUserMessage);
        }

        var userWrite = registry.TryWriteValues(
            RegistryHive.CurrentUser, SubKey, values, createIfMissing: true);
        if (!userWrite.Ok && !hklmExists)
            return userWrite;

        return RegistryWriteResult.Success();
    }

    public static bool TryReadEffectiveFlags(
        IRegistryProbe registry,
        out int actif,
        out int besoinResaisie,
        out bool fromMachine)
    {
        actif = 0;
        besoinResaisie = 0;
        fromMachine = false;
        if (registry.KeyExists(RegistryHive.LocalMachine, SubKey))
        {
            fromMachine = true;
            registry.TryGetDword(RegistryHive.LocalMachine, SubKey, "Actif", out actif);
            registry.TryGetDword(RegistryHive.LocalMachine, SubKey, "BesoinResaisie", out besoinResaisie);
            return true;
        }
        if (registry.KeyExists(RegistryHive.CurrentUser, SubKey))
        {
            registry.TryGetDword(RegistryHive.CurrentUser, SubKey, "Actif", out actif);
            registry.TryGetDword(RegistryHive.CurrentUser, SubKey, "BesoinResaisie", out besoinResaisie);
            return true;
        }
        return false;
    }

    public static bool TryReadIdentity(
        IRegistryProbe registry,
        out string? domaine,
        out string? utilisateur)
    {
        domaine = null;
        utilisateur = null;
        if (registry.KeyExists(RegistryHive.LocalMachine, SubKey))
        {
            registry.TryGetString(RegistryHive.LocalMachine, SubKey, "Domaine", out domaine);
            registry.TryGetString(RegistryHive.LocalMachine, SubKey, "Utilisateur", out utilisateur);
            return !string.IsNullOrWhiteSpace(utilisateur);
        }
        if (registry.KeyExists(RegistryHive.CurrentUser, SubKey))
        {
            registry.TryGetString(RegistryHive.CurrentUser, SubKey, "Domaine", out domaine);
            registry.TryGetString(RegistryHive.CurrentUser, SubKey, "Utilisateur", out utilisateur);
            return !string.IsNullOrWhiteSpace(utilisateur);
        }
        return false;
    }

    private static IReadOnlyList<RegistryValueWrite> BuildValues(
        int actif, int besoinResaisie, string? domain, string? user)
    {
        var list = new List<RegistryValueWrite>
        {
            new("Actif", actif, RegistryValueKind.DWord),
            new("BesoinResaisie", besoinResaisie, RegistryValueKind.DWord),
        };
        if (!string.IsNullOrEmpty(domain))
            list.Add(new("Domaine", domain, RegistryValueKind.String));
        if (!string.IsNullOrEmpty(user))
            list.Add(new("Utilisateur", user, RegistryValueKind.String));
        return list;
    }
}
