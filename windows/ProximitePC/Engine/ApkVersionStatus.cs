namespace ProximitePC.Engine;

public enum ApkInstalledKind
{
    /// <summary>Aucun signal PXK1 authentifié encore vu.</summary>
    NonDetectee,
    /// <summary>Scan response authentifiée sans section version (APK &lt; 1.6.0).</summary>
    Ancienne,
    /// <summary>versionCode lu et vérifié depuis la scan response.</summary>
    Detectee,
}

public enum ApkUpdateDecision
{
    AJour,
    MiseAJourOui,
    ADeterminer,
}

public enum ApkStatusTone
{
    Vert,
    Orange,
    Gris,
}

/// <summary>Entrées pour le libellé UI (classe pure, testable).</summary>
public readonly record struct ApkVersionInputs(
    ApkInstalledKind InstalledKind,
    int? InstalledCode,
    int? LatestCode,
    string? LatestName,
    bool LatestVerified);

public sealed record ApkVersionView(
    string Ligne,
    string MiseAJourLibelle,
    ApkUpdateDecision Decision,
    ApkStatusTone Tone);

/// <summary>Décision d'affichage version APK téléphone vs dernière disponible.</summary>
public static class ApkVersionStatus
{
    public static ApkVersionView Decide(ApkVersionInputs i)
    {
        string installed = i.InstalledKind switch
        {
            ApkInstalledKind.Detectee when i.InstalledCode is int code =>
                $"installée {PxkApkVersion.NameFromCode(code)} ({code})",
            ApkInstalledKind.Ancienne =>
                "inconnue (ancienne version)",
            _ =>
                "non détectée (téléphone non vu)",
        };

        string latest;
        if (!i.LatestVerified || i.LatestCode is null)
            latest = "non vérifiée";
        else
        {
            var name = string.IsNullOrWhiteSpace(i.LatestName)
                ? PxkApkVersion.NameFromCode(i.LatestCode.Value)
                : i.LatestName!;
            latest = $"{name} ({i.LatestCode.Value})";
        }

        ApkUpdateDecision decision;
        string maj;
        ApkStatusTone tone;

        if (i.InstalledKind == ApkInstalledKind.NonDetectee)
        {
            decision = ApkUpdateDecision.ADeterminer;
            maj = "à déterminer";
            tone = ApkStatusTone.Gris;
        }
        else if (i.InstalledKind == ApkInstalledKind.Ancienne)
        {
            // Ancienne APK (pas de section version) → mise à jour nécessaire, même sans réseau.
            decision = ApkUpdateDecision.MiseAJourOui;
            maj = "OUI";
            tone = ApkStatusTone.Orange;
        }
        else if (!i.LatestVerified || i.LatestCode is null)
        {
            decision = ApkUpdateDecision.ADeterminer;
            maj = "à déterminer";
            tone = ApkStatusTone.Gris;
        }
        else if (i.InstalledCode is int inst && inst >= i.LatestCode.Value)
        {
            decision = ApkUpdateDecision.AJour;
            maj = "NON";
            tone = ApkStatusTone.Vert;
        }
        else
        {
            decision = ApkUpdateDecision.MiseAJourOui;
            maj = "OUI";
            tone = ApkStatusTone.Orange;
        }

        // Textes exacts demandés
        string ligne = i.InstalledKind switch
        {
            ApkInstalledKind.Detectee =>
                $"APK du téléphone : {installed} — dernière disponible {latest} → Mise à jour : {maj}",
            ApkInstalledKind.Ancienne =>
                $"Version installée : {installed} — Mise à jour : {maj}",
            _ =>
                $"Version installée : {installed} — dernière version : {latest} — Mise à jour : {maj}",
        };

        return new ApkVersionView(ligne, maj, decision, tone);
    }
}
