using System.IO;
using Microsoft.Win32;

namespace ProximitePC.Services.Deverrouillage;

/// <summary>État binaire installé vs embarqué (SHA InprocServer32).</summary>
public static class ModuleStatusProbe
{
    public static string? TryReadInprocServer32Path(IRegistryProbe registry)
    {
        // Lecture via Win32 dans Real path — ici on expose un helper fichier pour tests.
        _ = registry;
        return TryReadInprocServer32PathFromHive();
    }

    public static string? TryReadInprocServer32PathFromHive()
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var k = baseKey.OpenSubKey(
                ModuleInstallPlanner.ClsidRegRelativePrefix + DeverrouillagePaths.Clsid + @"\InprocServer32",
                writable: false);
            return k?.GetValue(null) as string;
        }
        catch { return null; }
    }

    public static ModuleBinaryState Evaluate(
        bool moduleInstalled,
        string? installedDllPath,
        Func<string, string?>? shaOfFile = null,
        string? embeddedSha = null)
    {
        if (!moduleInstalled)
            return ModuleBinaryState.NonInstalle;

        embeddedSha ??= ModuleEmbeddedResource.ExpectedSha256Hex;
        string? sha = null;
        if (!string.IsNullOrWhiteSpace(installedDllPath) && File.Exists(installedDllPath!))
        {
            sha = shaOfFile is not null
                ? shaOfFile(installedDllPath!)
                : ModuleInstallPlanner.Sha256File(installedDllPath!);
        }
        else if (!string.IsNullOrWhiteSpace(installedDllPath))
        {
            var side = installedDllPath + ".sha256";
            if (File.Exists(side))
                sha = File.ReadAllText(side).Trim().Split(' ')[0];
        }

        return ModuleInstallPlanner.CompareInstalledToEmbedded(
            installedDllPath, sha, embeddedSha, moduleRegistered: moduleInstalled);
    }

    public static string LabelFr(ModuleBinaryState state) => state switch
    {
        ModuleBinaryState.NonInstalle => "Non installé",
        ModuleBinaryState.MiseAJourDisponible => "Mise à jour disponible",
        ModuleBinaryState.AJour => "À jour",
        _ => "État inconnu",
    };

    /// <summary>Dernière ligne utile de events.log (sans secret).</summary>
    public static string? TryReadLastUsefulEventLine(string? eventsLogPath = null)
    {
        var path = eventsLogPath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "ProximitePC", "Deverrouillage", "events.log");
        try
        {
            if (!File.Exists(path)) return null;
            var lines = File.ReadAllLines(path);
            for (int i = lines.Length - 1; i >= 0; i--)
            {
                var line = lines[i].Trim();
                if (line.Length == 0) continue;
                if (ContainsSecretHint(line)) continue;
                if (line.Contains("GetSerialization", StringComparison.OrdinalIgnoreCase) &&
                    line.Contains("CPGSR=2", StringComparison.OrdinalIgnoreCase))
                    return "dernier essai : déverrouillage demandé";
                if (line.Contains("ReportResult", StringComparison.OrdinalIgnoreCase) &&
                    line.Contains("echec", StringComparison.OrdinalIgnoreCase))
                    return "dernier essai : refusé";
                if (line.Contains("CredentialsChanged", StringComparison.OrdinalIgnoreCase) &&
                    line.Contains("pret", StringComparison.OrdinalIgnoreCase))
                    return "dernier essai : tuile prête";
                if (line.Contains("install-machine OK", StringComparison.OrdinalIgnoreCase))
                    return "module installé sur cette machine";
                if (line.Contains("SetSelected", StringComparison.OrdinalIgnoreCase))
                    return "dernier essai : tuile sélectionnée";
            }
        }
        catch { /* lecture seule best-effort */ }
        return null;
    }

    private static bool ContainsSecretHint(string line)
    {
        // Ne jamais remonter une ligne qui pourrait contenir un secret.
        return line.Contains("password", StringComparison.OrdinalIgnoreCase)
            || line.Contains("motdepasse", StringComparison.OrdinalIgnoreCase)
            || line.Contains("sealed", StringComparison.OrdinalIgnoreCase);
    }
}
