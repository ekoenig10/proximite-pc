using System.Windows;
using ProximitePC.Engine;
using ProximitePC.Views;

namespace ProximitePC;

public partial class App : Application
{
    private SingleInstanceMutex? _singleInstance;
    private SingleInstanceSignal? _showSignal;

    /// <summary>Signal pour réafficher la fenêtre (1ʳᵉ instance).</summary>
    internal SingleInstanceSignal? ShowSignal => _showSignal;

    protected override void OnStartup(StartupEventArgs e)
    {
        // Une exception non geree est journalisee (jamais de cle : seules les traces de pile le sont).
        DispatcherUnhandledException += (_, args) =>
        {
            Log("ERREUR non geree (UI) : " + args.Exception);
            StyledDialog.ShowError(
                MainWindow,
                "ProximitePC",
                "Erreur inattendue : " + args.Exception.Message + "\n\nDétails dans le journal.");
            args.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) => Log("ERREUR fatale : " + args.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            Log("ERREUR tache : " + args.Exception);
            args.SetObserved();
        };

        // Accusé --apres-maj AVANT l'attente du mutex (sinon interblocage avec l'ancien processus).
        _singleInstance = new SingleInstanceMutex();
        bool acquired = AfterUpdateBootstrap.TryAcquireInstance(
            e.Args,
            _ =>
            {
                // Même logique de dossier que LiveUpdateHost (exe courant après swap).
                var host = new LiveUpdateHost(() => false, () => { });
                return host.UpdateDirectory;
            },
            _singleInstance,
            out _);

        if (!acquired)
        {
            // 2ᵉ instance : demander à la 1ʳᵉ de réafficher, puis quitter silencieusement.
            _ = SingleInstanceSignal.TryRequestShow();
            Shutdown();
            return;
        }

        _showSignal = new SingleInstanceSignal();
        base.OnStartup(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _showSignal?.Dispose();
        _singleInstance?.Dispose();
        base.OnExit(e);
    }

    private static void Log(string text)
    {
        try { new Journal().Write(text.Replace("\r\n", " | ").Replace("\n", " | ")); }
        catch { /* rien de plus a faire */ }
    }
}
