using ProximitePC.Engine;

namespace ProximitePC.Services;

public readonly record struct UpdatePanelState(
    string VersionText,
    bool UpdateButtonEnabled,
    string UpdateButtonToolTip);

public static class UpdateUiService
{
    public static UpdatePanelState BuildPanel(
        ProximitySettings settings,
        DateTime? lastCheckUtc = null,
        string? pendingReadyVersion = null)
    {
        var majOk = UpdateConfig.IsConfigured(settings);
        var current = UpdateChecker.CurrentVersion;
        string suffix;
        if (!string.IsNullOrWhiteSpace(pendingReadyVersion))
            suffix = " · mise à jour disponible";
        else if (majOk && settings.AutoUpdate)
            suffix = " · à jour";
        else if (majOk)
            suffix = "";
        else
            suffix = "";

        var detailTip = majOk
            ? $"{UpdateConfig.EffectiveOwner(settings)}/{UpdateConfig.EffectiveRepo(settings)}"
              + (settings.AutoUpdate ? " · mises à jour auto" : "")
              + (lastCheckUtc is DateTime t ? $" · vérif. {t.ToLocalTime():dd/MM HH:mm}" : "")
            : "Compte GitHub non configuré";

        return new UpdatePanelState(
            VersionText: $"Version {current}{suffix}",
            UpdateButtonEnabled: true,
            UpdateButtonToolTip: majOk
                ? (settings.AutoUpdate
                    ? "Vérifie et applique la mise à jour signée si disponible. " + detailTip
                    : "Interroge la dernière version disponible. " + detailTip)
                : "Compte GitHub non configuré — cliquer pour renseigner le compte.");
    }
}
