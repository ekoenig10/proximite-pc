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
        var auto = settings.AutoUpdate ? "auto on" : "auto off";
        var verif = lastCheckUtc is DateTime t
            ? $" · vérif. {t.ToLocalTime():dd/MM HH:mm}"
            : "";
        var pending = string.IsNullOrWhiteSpace(pendingReadyVersion)
            ? ""
            : $" · {pendingReadyVersion} prête";
        return new UpdatePanelState(
            VersionText: $"ProximitePC {UpdateChecker.CurrentVersion} · mises à jour : " +
                         (majOk
                             ? $"{UpdateConfig.EffectiveOwner(settings)}/{UpdateConfig.EffectiveRepo(settings)} ({auto}){verif}{pending}"
                             : "Compte GitHub non configuré"),
            UpdateButtonEnabled: true,
            UpdateButtonToolTip: majOk
                ? (settings.AutoUpdate
                    ? "Vérifie GitHub et applique la mise à jour signée si disponible (simulation) ou la prépare (mode réel)."
                    : "Interroge la dernière release GitHub (une seule requête HTTPS).")
                : "Compte GitHub non configuré — cliquer pour renseigner le compte.");
    }
}