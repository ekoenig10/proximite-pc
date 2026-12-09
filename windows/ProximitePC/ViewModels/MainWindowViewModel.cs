using System.Windows.Media;

namespace ProximitePC.ViewModels;

/// <summary>État affiché du panneau principal (mis à jour à chaque tick UI).</summary>
public sealed class MainWindowViewModel
{
    public string StateText { get; set; } = "RECHERCHE";
    public Brush StateForeground { get; set; } = UiBrushes.Gray;
    public Brush StateDotFill { get; set; } = UiBrushes.Gray;
    public string DetailText { get; set; } = "";
    public string ScannerText { get; set; } = "";
    public Brush ScannerForeground { get; set; } = UiBrushes.Gray;

    public string StSignal { get; set; } = "–";
    public string StStability { get; set; } = "–";
    public string StLockCountdown { get; set; } = "–";
    public string StRate { get; set; } = "–";
    public string StLast { get; set; } = "–";
    public string StMinMax { get; set; } = "–";
    public string StMean { get; set; } = "–";
    public string StSlope { get; set; } = "–";
    public string StConfirm { get; set; } = "–";
    public string StAuth { get; set; } = "–";
    public bool StAuthUseDefaultForeground { get; set; } = true;
    public Brush AuthIconFill { get; set; } = UiBrushes.Gray;
    public string StSource { get; set; } = "–";
    public string StSilence { get; set; } = "–";
    public string StRejects { get; set; } = "0";
    public string StDevices { get; set; } = "0";
    public string StTotal { get; set; } = "0";
}