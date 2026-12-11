using System.Globalization;
using System.Windows.Media;
using ProximitePC.Engine;

namespace ProximitePC.ViewModels;

public readonly record struct ProximityDisplayContext(
    ProximitySettings Settings,
    bool Demo,
    bool ScannerOk,
    string ScannerMsg,
    PxkVerifier Verifier,
    ActionController Controller,
    int ActiveDeviceCount,
    double Now,
    bool Authenticated);

public static class ProximityDisplayMapper
{
    public static MainWindowViewModel Map(EngineSnapshot s, in ProximityDisplayContext ctx)
    {
        var vm = new MainWindowViewModel();

        (string text, Brush brush) = s.Etat switch
        {
            ProximityState.Proche => ("Proche", UiBrushes.Green),
            ProximityState.Hesitant => ("Signal intermédiaire", UiBrushes.Amber),
            ProximityState.Loin => ("Loin", UiBrushes.Red),
            ProximityState.Perdu => ("Téléphone non détecté", UiBrushes.Red),
            _ => ("Recherche", UiBrushes.Gray),
        };
        vm.StateText = text;
        vm.StateForeground = brush;
        vm.StateDotFill = brush;

        string detail;
        if (!ctx.Verifier.HasKey && !ctx.Demo)
            detail = "Aucune clé d'appairage : appairez le téléphone (panneau Appairage).";
        else if (s.Haut is null)
            detail = s.Etat == ProximityState.Perdu
                ? $"Plus de signal authentifié depuis {ctx.Settings.PerduApresSec:0} s."
                : "En attente d'une annonce authentifiée du téléphone…";
        else
            detail = s.Etat switch
            {
                ProximityState.Proche => "Téléphone à proximité, signal stable.",
                ProximityState.Hesitant => "Signal intermédiaire — ni proche ni loin confirmé.",
                ProximityState.Loin => "Téléphone éloigné — verrouillage si la confirmation aboutit.",
                ProximityState.Perdu => "Plus de signal authentifié.",
                _ => $"Signal {s.Haut:0.0} dBm · {s.AnnoncesFenetre} mesures sur {ctx.Settings.FenetreSec:0} s.",
            };
        if (ctx.Controller.LastBlockReason is { } why) detail += " · LOIN sans action : " + why;
        vm.DetailText = detail;

        vm.ScannerText = ctx.Demo ? "signal de démonstration (Bluetooth ignoré)"
            : ctx.ScannerOk ? "scanner BLE : " + ctx.ScannerMsg : "scanner BLE en erreur : " + ctx.ScannerMsg;
        vm.ScannerForeground = ctx.Demo || ctx.ScannerOk ? UiBrushes.Gray : UiBrushes.Red;

        var inv = CultureInfo.InvariantCulture;
        vm.StSignal = s.Dernier is null ? "–" : $"{s.Dernier:0} dBm";
        if (s.EcartType is null || s.AnnoncesFenetre < 3)
            vm.StStability = s.Haut is null ? "–" : "en cours";
        else if (s.EcartType <= 3)
            vm.StStability = "stable";
        else if (s.EcartType <= 6)
            vm.StStability = "variable";
        else
            vm.StStability = "instable";
        if (s.Etat is ProximityState.Perdu or ProximityState.Recherche || !s.SousLoin)
            vm.StLockCountdown = "–";
        else
        {
            double left = Math.Max(0, s.ConfirmRequis - s.ConfirmEcoule);
            vm.StLockCountdown = left <= 0.05 ? "imminent" : $"{left:0.0} s";
        }

        vm.StRate = s.AnnoncesParSec.ToString("0.0", inv);
        vm.StLast = s.Dernier is null ? "–" : $"{s.Dernier:0} dBm";
        vm.StMinMax = s.Min is null ? "–" : $"{s.Min:0} / {s.Max:0}";
        vm.StMean = s.Moyenne is null ? "–" : $"{s.Moyenne:0.0} ± {s.EcartType ?? 0:0.0}";
        vm.StSlope = s.Pente is null ? "–" : $"{s.Pente:+0.0;-0.0;0.0} dB/s";
        vm.StConfirm = s.SousLoin ? $"{s.ConfirmEcoule:0.0} / {s.ConfirmRequis:0} s" + (s.TendanceDescendante ? " ↓" : "") : "–";
        vm.StAuth = ctx.Authenticated ? "oui" : "non";
        vm.StAuthUseDefaultForeground = true;
        vm.AuthIconFill = ctx.Authenticated ? UiBrushes.Green : UiBrushes.Gray;
        vm.StSource = ctx.Demo ? "démo (simulé)" : ctx.Authenticated ? "BLE chiffré PXK1" : "–";
        vm.StSilence = s.SilenceSec is null ? "–" : $"{s.SilenceSec:0.0} s";
        vm.StRejects = ctx.Verifier.Rejects.ToString();
        vm.StDevices = ctx.ActiveDeviceCount.ToString();
        vm.StTotal = s.Total.ToString();

        return vm;
    }
}