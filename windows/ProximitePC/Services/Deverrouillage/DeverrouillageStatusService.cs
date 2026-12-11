using System.Collections.Generic;
using Microsoft.Win32;
using ProximitePC.Engine;

namespace ProximitePC.Services.Deverrouillage;

public enum DeverrouillageStatusKind
{
    ModuleNonInstalle,
    MotDePasseAEnregistrer,
    Desactive,
    ActifEtPret,
}

public sealed record DeverrouillageUiState(
    bool ClsidPresent,
    bool InstallDirPresent,
    bool ModuleInstalled,
    bool PublicKeyPresent,
    bool SealedPasswordPresent,
    bool PipeKeyPresent,
    bool OptionEnabled,
    bool PhoneProcheAuthRecent,
    string ProximityLabel,
    string? RssiText,
    bool ReadyToUnlock,
    bool ConfiguredReady,
    DeverrouillageStatusKind StatusKind,
    int? EffectiveActif,
    int? EffectiveBesoinResaisie,
    IReadOnlyList<string> Missing,
    bool CanInstall,
    bool CanSealPassword,
    bool CanEnableOption,
    bool CanRevoke,
    bool CanUninstall,
    bool CanTestSeal,
    string ResumeText);

/// <summary>Calcule l'état affiché (comme le provider : HKLM prioritaire, sinon HKCU).</summary>
public sealed class DeverrouillageStatusService
{
    public static readonly TimeSpan ProcheAuthMaxAge = TimeSpan.FromSeconds(2);

    private readonly IFileSystemProbe _files;
    private readonly IRegistryProbe _registry;

    public DeverrouillageStatusService(IFileSystemProbe files, IRegistryProbe registry)
    {
        _files = files;
        _registry = registry;
    }

    public DeverrouillageUiState Evaluate(
        ProximitySettings settings,
        string proximityLabel,
        double? rssiFiltered,
        bool phoneProcheAuthRecent)
    {
        bool clsid = _registry.KeyExists(RegistryHive.LocalMachine, DeverrouillagePaths.CredentialProviderRegPath);
        bool installDir = _files.DirectoryExists(DeverrouillagePaths.InstallDir);
        bool module = clsid || installDir;
        bool pub = _files.FileExists(DeverrouillagePaths.PublicKeyPath);
        bool sealedPwd = (_files.FileLength(DeverrouillagePaths.SealedPasswordPath) ?? 0) > 0;
        bool pipe = _files.FileExists(DeverrouillagePaths.PipeKeyUserPath);
        bool option = settings.DeverrouillageAutomatiqueExperimental;

        int? effActif = null;
        int? effBesoin = null;
        bool regReady = false;
        if (DeverrouillageRegistry.TryReadEffectiveFlags(_registry, out var actif, out var besoin, out _))
        {
            effActif = actif;
            effBesoin = besoin;
            regReady = actif == 1 && besoin == 0;
        }
        else
        {
            // Pas de clé registre : prêt config seulement si artefacts présents (première install).
            regReady = sealedPwd && pipe;
        }

        bool configuredReady = module && sealedPwd && pipe && regReady;

        DeverrouillageStatusKind kind;
        string resume;
        if (!module)
        {
            kind = DeverrouillageStatusKind.ModuleNonInstalle;
            resume = "Module non installé";
        }
        else if (!configuredReady)
        {
            kind = DeverrouillageStatusKind.MotDePasseAEnregistrer;
            resume = "Mot de passe à enregistrer";
        }
        else if (!option)
        {
            kind = DeverrouillageStatusKind.Desactive;
            resume = "Désactivé";
        }
        else
        {
            kind = DeverrouillageStatusKind.ActifEtPret;
            resume = "Actif et prêt";
        }

        var missing = new List<string>();
        if (!module) missing.Add("module non installé");
        if (!sealedPwd) missing.Add("mot de passe non enregistré");
        if (!pipe) missing.Add("clé de communication absente");
        if (module && sealedPwd && pipe && !regReady) missing.Add("registre machine à mettre à jour");
        if (!option) missing.Add("option « Déverrouillage automatique » décochée");
        if (!phoneProcheAuthRecent) missing.Add("téléphone non PROCHE (authentifié récent)");

        bool ready = configuredReady && option && phoneProcheAuthRecent;
        bool canEnable = configuredReady;
        bool canSeal = module && pub;
        bool canTest = sealedPwd && pub;
        bool canRevoke = sealedPwd || pipe;
        bool canUninstall = module;
        bool canInstall = true;

        string? rssiText = rssiFiltered is double r ? $"{r:0.0} dBm" : null;

        return new DeverrouillageUiState(
            ClsidPresent: clsid,
            InstallDirPresent: installDir,
            ModuleInstalled: module,
            PublicKeyPresent: pub,
            SealedPasswordPresent: sealedPwd,
            PipeKeyPresent: pipe,
            OptionEnabled: option,
            PhoneProcheAuthRecent: phoneProcheAuthRecent,
            ProximityLabel: proximityLabel,
            RssiText: rssiText,
            ReadyToUnlock: ready,
            ConfiguredReady: configuredReady,
            StatusKind: kind,
            EffectiveActif: effActif,
            EffectiveBesoinResaisie: effBesoin,
            Missing: missing,
            CanInstall: canInstall,
            CanSealPassword: canSeal,
            CanEnableOption: canEnable,
            CanRevoke: canRevoke,
            CanUninstall: canUninstall,
            CanTestSeal: canTest,
            ResumeText: resume);
    }
}
