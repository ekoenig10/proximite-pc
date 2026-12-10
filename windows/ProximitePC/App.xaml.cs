using System.Windows;
using ProximitePC.Engine;

namespace ProximitePC;

public partial class App : Application
{
    private SingleInstanceMutex? _singleInstance;

    protected override void OnStartup(StartupEventArgs e)
    {
        // Une exception non geree est journalisee (jamais de cle : seules les traces de pile le sont).
        DispatcherUnhandledException += (_, args) =>
        {
            Log("ERREUR non geree (UI) : " + args.Exception);
            MessageBox.Show("Erreur inattendue : " + args.Exception.Message + "\n\nDétails dans le journal.",
                "ProximitePC", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) => Log("ERREUR fatale : " + args.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            Log("ERREUR tache : " + args.Exception);
            args.SetObserved();
        };

        bool apresMaj = AutoUpdater.TryParseApresMaj(e.Args, out _);
        _singleInstance = new SingleInstanceMutex();
        if (!_singleInstance.TryAcquire(waitForPrevious: apresMaj,
                wait: apresMaj ? TimeSpan.FromSeconds(35) : TimeSpan.Zero, out _))
        {
            MessageBox.Show("ProximitePC est déjà en cours d'exécution.", "ProximitePC",
                MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        base.OnStartup(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _singleInstance?.Dispose();
        base.OnExit(e);
    }

    private static void Log(string text)
    {
        try { new Journal().Write(text.Replace("\r\n", " | ").Replace("\n", " | ")); }
        catch { /* rien de plus a faire */ }
    }
}
