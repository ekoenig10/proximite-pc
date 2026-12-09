using ProximitePC.Engine;

namespace ProximitePC.Services;

public readonly record struct UpdatePanelState(
    string VersionText,
    bool UpdateButtonEnabled,
    string UpdateButtonToolTip);

public static class UpdateUiService
{
    public static UpdatePanelState BuildPanel(ProximitySettings settings)
    {
        var majOk = UpdateConfig.IsConfigured(settings);
        return new UpdatePanelState(
            VersionText: $"ProximitePC {UpdateChecker.CurrentVersion} · mises à jour : " +
                         (majOk
                             ? $"{UpdateConfig.EffectiveOwner(settings)}/{UpdateConfig.EffectiveRepo(settings)}"
                             : "Compte GitHub non configuré"),
            UpdateButtonEnabled: true,
            UpdateButtonToolTip: majOk
                ? "Interroge la dernière release GitHub (une seule requête HTTPS)."
                : "Compte GitHub non configuré — cliquer pour renseigner le compte.");
    }
}