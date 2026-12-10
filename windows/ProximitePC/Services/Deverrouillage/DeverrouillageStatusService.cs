using System.Collections.Generic;
using Microsoft.Win32;
using ProximitePC.Engine;

namespace ProximitePC.Services.Deverrouillage;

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
    IReadOnlyList<string> Missing,
    bool CanInstall,
    bool CanSealPassword,
    bool CanEnableOption,
    bool CanRevoke,
    bool CanUninstall,
    bool CanTestSeal,
    string ResumeText);

/// <summary>Calcule l'état affiché (détection lecture seule + « prêt / ce qui manque »).</summary>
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

        var missing = new List<string>();
        if (!module) missing.Add("module non installé");
        if (!sealedPwd) missing.Add("mot de passe non autorisé (scellé)");
        if (!pipe) missing.Add("clé pipe absente");
        if (!option) missing.Add("option « Déverrouillage automatique » décochée");
        if (!phoneProcheAuthRecent) missing.Add("téléphone non PROCHE (authentifié récent)");

        bool ready = module && sealedPwd && pipe && option && phoneProcheAuthRecent;
        bool canEnable = module && sealedPwd && pipe;
        bool canSeal = module && pub;
        bool canTest = sealedPwd && pub;
        bool canRevoke = sealedPwd || pipe;
        bool canUninstall = module;
        bool canInstall = !module || true; // toujours possible (réinstall / maj paquet)

        string resume = ready
            ? "Prêt à déverrouiller"
            : "Pas prêt — manque : " + string.Join(", ", missing);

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
