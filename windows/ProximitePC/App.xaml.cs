using System.Windows;
using ProximitePC.Engine;

namespace ProximitePC;

public partial class App : Application
{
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
        base.OnStartup(e);
    }

    private static void Log(string text)
    {
        try { new Journal().Write(text.Replace("\r\n", " | ").Replace("\n", " | ")); }
        catch { /* rien de plus a faire */ }
    }
}
