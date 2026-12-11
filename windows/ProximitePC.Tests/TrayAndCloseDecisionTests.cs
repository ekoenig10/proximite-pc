using ProximitePC.Engine;
using Xunit;

namespace ProximitePC.Tests;

public class TrayAndCloseDecisionTests
{
    [Theory]
    [InlineData(false, false, CloseAction.HideToTray)]
    [InlineData(true, false, CloseAction.Exit)]
    [InlineData(false, true, CloseAction.Exit)]
    [InlineData(true, true, CloseAction.Exit)]
    public void Fermeture_utilisateur_vers_tray_sinon_quitte(bool isExiting, bool sessionEnding, CloseAction expected)
    {
        Assert.Equal(expected, CloseDecision.ForClose(isExiting, sessionEnding));
    }

    [Fact]
    public void AppExitGate_arme_idempotent()
    {
        var g = new AppExitGate();
        Assert.False(g.IsExiting);
        Assert.True(g.TryArm());
        Assert.True(g.IsExiting);
        Assert.False(g.TryArm());
        Assert.True(g.IsExiting);
    }

    [Fact]
    public void Tooltip_et_menu_libellés_français()
    {
        Assert.Equal("ProximitePC — Proche", TrayPresentation.Tooltip(ProximityState.Proche));
        Assert.Equal("ProximitePC — Loin", TrayPresentation.Tooltip(ProximityState.Loin));
        Assert.Equal("ProximitePC — Perdu", TrayPresentation.Tooltip(ProximityState.Perdu));
        Assert.Equal("État : Proche", TrayPresentation.MenuStateLine(ProximityState.Proche));
        Assert.Equal("Ouvrir ProximitePC", TrayPresentation.OpenLabel);
        Assert.Equal("Quitter", TrayPresentation.QuitLabel);
        Assert.Contains("zone de notification", TrayPresentation.FirstHideBalloonText);
    }

    [Fact]
    public void Deuxieme_instance_signale_la_premiere()
    {
        var name = @"Local\ProximitePC.ShowWindow.Test." + Guid.NewGuid().ToString("N");
        using var first = new SingleInstanceSignal(name);
        Assert.True(SingleInstanceSignal.TryRequestShow(name));
        Assert.True(first.WaitForShowRequest(TimeSpan.FromSeconds(2)));
        Assert.False(first.WaitForShowRequest(TimeSpan.FromMilliseconds(50)));
    }

    [Fact]
    public void Signal_inexistant_ne_plante_pas()
    {
        var name = @"Local\ProximitePC.ShowWindow.Absent." + Guid.NewGuid().ToString("N");
        Assert.False(SingleInstanceSignal.TryRequestShow(name));
    }
}
