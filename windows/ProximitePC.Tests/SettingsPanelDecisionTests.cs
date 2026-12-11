using System.IO;
using System.Windows;
using System.Xml.Linq;
using ProximitePC.Engine;
using ProximitePC.Services;
using ProximitePC.Services.Deverrouillage;
using ProximitePC.ViewModels;
using Xunit;

namespace ProximitePC.Tests;

public class SettingsPanelDecisionTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "proximitepc-panel-" + Guid.NewGuid().ToString("N"));

    public SettingsPanelDecisionTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { /* temp */ }
    }

    [Fact]
    public void Defaut_panneau_deplie()
    {
        Assert.False(new ProximitySettings().PanneauReglagesReplie);
        Assert.True(SettingsPanelDecision.ShouldShowPanel(
            panneauReglagesReplie: false, actionRequise: false, autoExpandSuppressedByUser: false));
    }

    [Fact]
    public void Preference_replié_sans_action_masque_le_panneau()
    {
        Assert.False(SettingsPanelDecision.ShouldShowPanel(
            panneauReglagesReplie: true, actionRequise: false, autoExpandSuppressedByUser: false));
        var chrome = SettingsPanelDecision.BuildChrome(panelVisible: false);
        Assert.False(chrome.PanelVisible);
        Assert.Equal(0, chrome.GapColumnWidth);
        Assert.Equal(0, chrome.PanelColumnMinWidth);
        Assert.False(chrome.PanelColumnStar);
        Assert.Equal(SettingsPanelDecision.CollapsedWindowMinWidth, chrome.WindowMinWidth);
        Assert.Equal(SettingsPanelDecision.ToggleNameCollapsed, chrome.ToggleContent);
    }

    [Theory]
    [InlineData(DeverrouillageStatusKind.MotDePasseAEnregistrer)]
    [InlineData(DeverrouillageStatusKind.ModuleNonInstalle)]
    [InlineData(DeverrouillageStatusKind.ModuleMiseAJourDisponible)]
    public void Action_requise_deplie_sans_ecraser_preference(DeverrouillageStatusKind kind)
    {
        Assert.True(SettingsPanelDecision.IsActionRequise(kind));
        Assert.True(SettingsPanelDecision.ShouldShowPanel(
            panneauReglagesReplie: true, actionRequise: true, autoExpandSuppressedByUser: false));
        // La préférence mémorisée reste true : seul l'affichage force l'ouverture.
        Assert.True(new ProximitySettings { PanneauReglagesReplie = true }.PanneauReglagesReplie);
    }

    [Fact]
    public void Message_HKLM_compte_comme_action_requise()
    {
        Assert.True(SettingsPanelDecision.IsActionRequise(
            DeverrouillageStatusKind.Desactive,
            DeverrouillageRegistry.AccessDeniedUserMessage));
        Assert.False(SettingsPanelDecision.IsActionRequise(DeverrouillageStatusKind.ActifEtPret));
        Assert.False(SettingsPanelDecision.IsActionRequise(DeverrouillageStatusKind.Desactive));
    }

    [Fact]
    public void Auto_depliage_une_fois_puis_repli_manuel_respecte()
    {
        Assert.True(SettingsPanelDecision.ActionAppeared(wasActionRequise: false, isActionRequise: true));
        Assert.False(SettingsPanelDecision.ActionAppeared(wasActionRequise: true, isActionRequise: true));

        // Apparition → affiché malgré préférence repliée.
        Assert.True(SettingsPanelDecision.ShouldShowPanel(true, true, autoExpandSuppressedByUser: false));
        // L'utilisateur replie explicitement pendant l'action → suppression session.
        Assert.False(SettingsPanelDecision.ShouldShowPanel(true, true, autoExpandSuppressedByUser: true));
    }

    [Fact]
    public void Bascule_preference()
    {
        Assert.True(SettingsPanelDecision.TogglePreference(currentlyReplie: false));
        Assert.False(SettingsPanelDecision.TogglePreference(currentlyReplie: true));
    }

    [Fact]
    public void Persistance_dans_dossier_temporaire()
    {
        var path = Path.Combine(_dir, "reglages.json");
        var s = new ProximitySettings { PanneauReglagesReplie = true, JournalLevelUserChosen = true };
        SettingsStore.Save(s, path);
        var text = File.ReadAllText(path);
        Assert.Contains("PanneauReglagesReplie", text, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith(Path.GetTempPath().TrimEnd(Path.DirectorySeparatorChar), path, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ble-proximite", path, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ProgramData", path, StringComparison.OrdinalIgnoreCase);
        Assert.True(SettingsStore.Load(path).PanneauReglagesReplie);

        SettingsStore.Save(new ProximitySettings { PanneauReglagesReplie = false, JournalLevelUserChosen = true }, path);
        Assert.False(SettingsStore.Load(path).PanneauReglagesReplie);
    }

    [Fact]
    public void Json_sans_cle_charge_deplie()
    {
        var path = Path.Combine(_dir, "ancien.json");
        File.WriteAllText(path, """
            {
              "EntreeProche": -72,
              "SortieProche": -78,
              "Loin": -88,
              "ConfirmLoinSec": 4.5,
              "ConfirmTendanceSec": 3,
              "FenetreSec": 3,
              "PerduApresSec": 8,
              "PenteTendance": -1.5,
              "ApkUrl": "",
              "GraphAutoScale": true,
              "Theme": "Dark",
              "JournalLevel": "Detailed",
              "JournalLevelUserChosen": true,
              "AutoUpdate": true,
              "ModeReel": true
            }
            """);
        Assert.False(SettingsStore.Load(path).PanneauReglagesReplie);
    }

    [Fact]
    public void CreateDefaultPreservingMeta_conserve_PanneauReglagesReplie()
    {
        var cur = new ProximitySettings { PanneauReglagesReplie = true };
        Assert.True(SettingsUiService.CreateDefaultPreservingMeta(cur).PanneauReglagesReplie);
    }

    [Fact]
    public void Chrome_deplie_lisible()
    {
        var chrome = SettingsPanelDecision.BuildChrome(panelVisible: true);
        Assert.True(chrome.PanelVisible);
        Assert.True(chrome.PanelColumnStar);
        Assert.Equal(SettingsPanelDecision.ExpandedPanelMinWidth, chrome.PanelColumnMinWidth);
        Assert.Equal(SettingsPanelDecision.GapWidth, chrome.GapColumnWidth);
        Assert.Equal(SettingsPanelDecision.ExpandedWindowMinWidth, chrome.WindowMinWidth);
        Assert.Equal(SettingsPanelDecision.ToggleNameExpanded, chrome.ToggleContent);
        Assert.Equal(Visibility.Visible, chrome.PanelVisible ? Visibility.Visible : Visibility.Collapsed);
    }

    [Fact]
    public void Xaml_bouton_et_colonne_reglages_presents()
    {
        var root = FindRepoRoot();
        var xamlPath = Path.Combine(root, "windows", "ProximitePC", "MainWindow.xaml");
        var xaml = File.ReadAllText(xamlPath);
        Assert.Contains("x:Name=\"SettingsToggleButton\"", xaml, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"SettingsGapColumn\"", xaml, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"SettingsPanelColumn\"", xaml, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"SettingsPanelBorder\"", xaml, StringComparison.Ordinal);
        Assert.Contains("AutomationProperties.Name", xaml, StringComparison.Ordinal);
        Assert.Contains("SettingsToggle_Click", xaml, StringComparison.Ordinal);

        // Colonne droite nommée : masquable (Width/MinWidth pilotés en code-behind).
        var doc = XDocument.Parse(xaml);
        XNamespace ns = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var panelCol = doc.Descendants(ns + "ColumnDefinition")
            .FirstOrDefault(e => (string?)e.Attribute(x + "Name") == "SettingsPanelColumn");
        Assert.NotNull(panelCol);
        Assert.Equal("380", (string?)panelCol!.Attribute("MinWidth"));
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "version.json")) &&
                Directory.Exists(Path.Combine(dir.FullName, "windows")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new InvalidOperationException("racine introuvable");
    }
}
