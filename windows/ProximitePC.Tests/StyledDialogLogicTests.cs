using ProximitePC.Engine;
using Xunit;

namespace ProximitePC.Tests;

public class StyledDialogLogicTests
{
    [Theory]
    [InlineData(StyledDialogKind.Info, "AccentBrush", "i")]
    [InlineData(StyledDialogKind.Succes, "GreenBrush", "✓")]
    [InlineData(StyledDialogKind.Avertissement, "AmberBrush", "!")]
    [InlineData(StyledDialogKind.Erreur, "RedBrush", "✕")]
    [InlineData(StyledDialogKind.Question, "AccentBrush", "?")]
    public void Kind_definit_couleur_et_glyphe(StyledDialogKind kind, string brush, string glyph)
    {
        Assert.Equal(brush, StyledDialogLogic.AccentBrushKey(kind));
        Assert.Equal(glyph, StyledDialogLogic.Glyph(kind));
    }

    [Fact]
    public void Boutons_Ok_seul()
    {
        var (p, s) = StyledDialogLogic.ButtonLabels(StyledDialogButtons.Ok);
        Assert.Equal("OK", p);
        Assert.Null(s);
        Assert.Equal(StyledDialogResult.Ok, StyledDialogLogic.PrimaryResult(StyledDialogButtons.Ok));
        Assert.Equal(StyledDialogResult.Ok, StyledDialogLogic.CancelOrSecondaryResult(StyledDialogButtons.Ok));
    }

    [Fact]
    public void Boutons_OuiNon_et_OkAnnuler()
    {
        Assert.Equal(("Oui", "Non"), StyledDialogLogic.ButtonLabels(StyledDialogButtons.OuiNon));
        Assert.Equal(StyledDialogResult.Oui, StyledDialogLogic.PrimaryResult(StyledDialogButtons.OuiNon));
        Assert.Equal(StyledDialogResult.Non, StyledDialogLogic.CancelOrSecondaryResult(StyledDialogButtons.OuiNon));

        Assert.Equal(("OK", "Annuler"), StyledDialogLogic.ButtonLabels(StyledDialogButtons.OkAnnuler));
        Assert.Equal(StyledDialogResult.Annuler, StyledDialogLogic.CancelOrSecondaryResult(StyledDialogButtons.OkAnnuler));
    }

    [Theory]
    [InlineData(true, false, false, true)]   // owner null
    [InlineData(false, false, false, true)]  // non visible
    [InlineData(false, true, true, true)]    // minimisé
    [InlineData(false, true, false, false)]  // visible non minimisé → centre owner
    public void Centrage_ecran_si_owner_absent_ou_cache(
        bool ownerNull, bool visible, bool minimized, bool expectScreen)
    {
        Assert.Equal(expectScreen,
            StyledDialogLogic.ShouldCenterOnScreen(ownerNull, visible, minimized));
    }
}
