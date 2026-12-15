using System.Text.RegularExpressions;
using Xunit;

namespace ProximitePC.Tests;

/// <summary>Règles sur le code source (équivalent des source_checks d'Arke, sans copier Arke).</summary>
public class SourceChecksTests
{
    private static string RepoRoot
    {
        get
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

    private static IEnumerable<string> CsFiles(string relativeDir) =>
        Directory.EnumerateFiles(Path.Combine(RepoRoot, relativeDir), "*.cs", SearchOption.AllDirectories)
            .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") &&
                        !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"));

    private static IEnumerable<string> XamlFiles(string relativeDir) =>
        Directory.EnumerateFiles(Path.Combine(RepoRoot, relativeDir), "*.xaml", SearchOption.AllDirectories)
            .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"));

    [Fact]
    public void Couleurs_litterales_hors_theme_interdites_dans_code_behind_hors_ThemeApplier()
    {
        // Autorisé : ThemeApplier, App.xaml (dictionnaires bandes GraphBand*), GraphRenderer lignes courbes.
        var hex = new Regex(@"#([0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})\b|Color\.FromRgb\s*\(|FromArgb\s*\(");
        var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "ThemeApplier.cs",
            "GraphRenderer.cs",
            "CalibrationWindow.xaml.cs", // assistant : palette locale documentée ; shortcut: rapatrier en P2
            "PairingWindow.xaml.cs",
            "MainWindow.xaml.cs", // brushes d'état ; shortcut: ViewModel/thème en P2
            "UiBrushes.cs", // palette état PROCHE/HÉSITANT/… (P1.9 ViewModel)
            "SoftLockOverlay.cs", // verrou logiciel : toujours noir/blanc (indépendant du thème UI)
        };

        var offenders = new List<string>();
        foreach (var path in CsFiles(Path.Combine("windows", "ProximitePC")))
        {
            var name = Path.GetFileName(path);
            if (allowed.Contains(name)) continue;
            var text = File.ReadAllText(path);
            if (hex.IsMatch(text))
                offenders.Add(Path.GetRelativePath(RepoRoot, path));
        }

        Assert.True(offenders.Count == 0,
            "Couleurs littérales hors thème :\n" + string.Join("\n", offenders));
    }

    [Fact]
    public void Ecran_principal_sans_jargon_technique()
    {
        var xaml = File.ReadAllText(Path.Combine(RepoRoot, "windows", "ProximitePC", "MainWindow.xaml"));
        foreach (var term in new[] { "p75", "Hampel", "PXK1" })
            Assert.DoesNotContain(term, xaml, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Aucune_api_veille_extinction_ecran_forcee()
    {
        // Motifs veille moderne / hibernation / arrêt machine (pas Shutdown() applicatif).
        var patterns = new (string Label, Regex Rx)[]
        {
            ("SC_MONITORPOWER", new Regex(@"SC_MONITORPOWER", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)),
            ("0xF170", new Regex(@"0xF170", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)),
            ("SetSuspendState", new Regex(@"SetSuspendState", RegexOptions.CultureInvariant)),
            ("powrprof", new Regex(@"powrprof", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)),
            ("shutdown.exe", new Regex(@"shutdown\.exe|\bshutdown\s+/", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)),
        };
        var roots = new[]
        {
            Path.Combine(RepoRoot, "windows", "ProximitePC"),
            Path.Combine(RepoRoot, "windows", "ProximitePC.Tests"),
        };
        var offenders = new List<string>();
        foreach (var root in roots)
        {
            foreach (var path in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
            {
                if (path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") ||
                    path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
                    continue;
                if (Path.GetFileName(path).Equals("SourceChecksTests.cs", StringComparison.OrdinalIgnoreCase))
                    continue;
                var text = File.ReadAllText(path);
                foreach (var (label, rx) in patterns)
                {
                    if (rx.IsMatch(text))
                        offenders.Add($"{Path.GetRelativePath(RepoRoot, path)} :: {label}");
                }
            }
        }

        Assert.True(offenders.Count == 0,
            "API veille / extinction forcée interdites :\n" + string.Join("\n", offenders));
    }

    [Fact]
    public void Aucun_MessageBox_natif_hors_composant_dialogue()
    {
        // Zéro System.Windows.MessageBox / Forms.MessageBox dans l'exe (StyledDialog à la place).
        var rx = new Regex(
            @"\b(System\.Windows\.Forms\.)?MessageBox\s*\.\s*Show\b|\bSystem\.Windows\.MessageBox\b",
            RegexOptions.CultureInvariant);
        var offenders = new List<string>();
        foreach (var path in CsFiles(Path.Combine("windows", "ProximitePC")))
        {
            var name = Path.GetFileName(path);
            // Le composant lui-même ne doit pas non plus appeler MessageBox.
            if (name.Equals("SourceChecksTests.cs", StringComparison.OrdinalIgnoreCase))
                continue;
            var text = File.ReadAllText(path);
            if (rx.IsMatch(text))
                offenders.Add(Path.GetRelativePath(RepoRoot, path));
        }

        Assert.True(offenders.Count == 0,
            "MessageBox natif interdit (utiliser StyledDialog) :\n" + string.Join("\n", offenders));
    }

    [Fact]
    public void Update_urls_limitees_a_github()
    {
        var files = new[]
        {
            Path.Combine(RepoRoot, "windows", "ProximitePC", "Engine", "UpdateConfig.cs"),
            Path.Combine(RepoRoot, "windows", "ProximitePC", "Engine", "UpdateChecker.cs"),
        };
        var forbiddenHost = new Regex(@"https?://(?!github\.com|api\.github\.com|objects\.githubusercontent\.com|release-assets\.githubusercontent\.com)[a-zA-Z0-9.-]+",
            RegexOptions.IgnoreCase);
        foreach (var f in files)
        {
            var text = File.ReadAllText(f);
            // Ignore commentaires et chaînes de message d'erreur génériques
            foreach (Match m in forbiddenHost.Matches(text))
            {
                var host = m.Value;
                Assert.Fail($"URL hors GitHub dans {Path.GetFileName(f)} : {host}");
            }
        }
    }

    [Fact]
    public void SoftLock_reste_opaque_topmost_et_fail_open()
    {
        var overlay = File.ReadAllText(Path.Combine(RepoRoot, "windows", "ProximitePC", "Engine", "SoftLockOverlay.cs"));
        var guard = File.ReadAllText(Path.Combine(RepoRoot, "windows", "ProximitePC", "Engine", "SoftLockInputGuard.cs"));
        Assert.Contains("StartKeepOnTop", overlay, StringComparison.Ordinal);
        Assert.Contains("SetWindowPos", overlay, StringComparison.Ordinal);
        Assert.Contains("AllowsTransparency = false", overlay, StringComparison.Ordinal);
        Assert.Contains("SoftLockInputGuard.Arm", overlay, StringComparison.Ordinal);
        Assert.Contains("EmergencyUnlock", overlay, StringComparison.Ordinal);
        Assert.Contains("WhMouseLl", guard, StringComparison.Ordinal);
        Assert.Contains("WindowFromPoint", guard, StringComparison.Ordinal);
        Assert.Contains("IsEmergencyChord", guard, StringComparison.Ordinal);
        Assert.Contains("_armed", guard, StringComparison.Ordinal);
        Assert.DoesNotContain("LockWorkStation", overlay, StringComparison.Ordinal);
        // Régression 1.8.3 : ne plus installer les hooks avant la fenêtre.
        Assert.DoesNotContain("SoftLockInputGuard.Install();", overlay, StringComparison.Ordinal);
    }

    [Fact]
    public void Aucun_lancement_shell_script_hors_build()
    {
        // Garde : zéro powershell / cmd / .ps1 / .cmd / reg.exe / icacls / sc.exe dans l'appli.
        var patterns = new (string Label, Regex Rx)[]
        {
            ("powershell", new Regex(@"powershell(\.exe)?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)),
            ("cmd.exe", new Regex(@"cmd\.exe", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)),
            (".ps1", new Regex(@"\.ps1\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)),
            (".cmd", new Regex(@"\.cmd\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)),
            ("reg.exe", new Regex(@"reg\.exe", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)),
            ("icacls", new Regex(@"\bicacls\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)),
            ("sc.exe", new Regex(@"\bsc\.exe\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)),
        };
        var root = Path.Combine(RepoRoot, "windows", "ProximitePC");
        var offenders = new List<string>();
        foreach (var path in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            if (path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") ||
                path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") ||
                path.Contains($"{Path.DirectorySeparatorChar}Generated{Path.DirectorySeparatorChar}"))
                continue;
            var text = File.ReadAllText(path);
            foreach (var (label, rx) in patterns)
            {
                if (rx.IsMatch(text))
                    offenders.Add($"{Path.GetRelativePath(RepoRoot, path)} :: {label}");
            }
        }

        Assert.True(offenders.Count == 0,
            "Scripts / outils shell interdits dans ProximitePC :\n" + string.Join("\n", offenders));
    }
}
