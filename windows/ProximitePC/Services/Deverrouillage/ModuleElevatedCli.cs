using System.IO;
using System.Security.Principal;
using ProximitePC.Engine;

namespace ProximitePC.Services.Deverrouillage;

/// <summary>Points d'entrée CLI élevés (--installer-module / --desinstaller-module) — silencieux.</summary>
public static class ModuleElevatedCli
{
    public static bool IsElevatedCommand(string[] args) =>
        args.Any(a =>
            a.Equals(ModuleMachineInstaller.InstallArg, StringComparison.OrdinalIgnoreCase) ||
            a.Equals(ModuleMachineInstaller.UninstallArg, StringComparison.OrdinalIgnoreCase));

    public static int Run(string[] args)
    {
        try
        {
            if (!IsAdministrator())
            {
                Log("ERREUR : élévation administrateur requise.");
                return 2;
            }

            if (args.Any(a => a.Equals(ModuleMachineInstaller.InstallArg, StringComparison.OrdinalIgnoreCase)))
            {
                var sid = WindowsIdentity.GetCurrent().User?.Value
                    ?? throw new InvalidOperationException("SID utilisateur introuvable.");
                // Si lancé via runas, l'identité est l'admin UAC — préférer le SID passé.
                var sidArg = TryGetArg(args, "--utilisateur-sid");
                if (!string.IsNullOrWhiteSpace(sidArg))
                    sid = sidArg;

                var bytes = ModuleEmbeddedResource.LoadAndVerify();
                var installer = new ModuleMachineInstaller(new RealModuleMachineIo());
                var dest = installer.ExecuteInstall(bytes, sid);
                Log("OK install-machine dest=" + dest);
                return 0;
            }

            if (args.Any(a => a.Equals(ModuleMachineInstaller.UninstallArg, StringComparison.OrdinalIgnoreCase)))
            {
                var installer = new ModuleMachineInstaller(new RealModuleMachineIo());
                installer.ExecuteUninstall();
                Log("OK uninstall-machine");
                return 0;
            }

            Log("Commande module inconnue.");
            return 1;
        }
        catch (Exception ex)
        {
            Log("ERREUR " + ex.GetType().Name + ": " + ex.Message);
            return 1;
        }
    }

    /// <summary>Lance l'exe courant en runas et attend le code de sortie (injectable pour tests).</summary>
    public static Task<ElevatedLaunchResult> LaunchSelfElevatedAndWaitAsync(
        string argument,
        string? userSid,
        IElevatedProcessLauncher? launcher = null,
        CancellationToken cancellationToken = default)
    {
        var exe = Environment.ProcessPath
            ?? throw new InvalidOperationException("Chemin exe introuvable.");
        var args = argument;
        if (!string.IsNullOrWhiteSpace(userSid))
            args += " --utilisateur-sid " + userSid;
        launcher ??= new ShellExecuteElevatedLauncher();
        return launcher.LaunchElevatedAndWaitAsync(exe, args, cancellationToken);
    }

    private static void Log(string line)
    {
        try
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "ProximitePC", "Deverrouillage");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, "events.log");
            var stamp = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture);
            File.AppendAllText(path, stamp + " elevated-cli " + line + Environment.NewLine);
        }
        catch
        {
            try { new Journal().Write("elevated-cli " + line); }
            catch { /* dernier recours silencieux */ }
        }
    }

    private static bool IsAdministrator()
    {
        using var id = WindowsIdentity.GetCurrent();
        var p = new WindowsPrincipal(id);
        return p.IsInRole(WindowsBuiltInRole.Administrator);
    }

    private static string? TryGetArg(string[] args, string name)
    {
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i].Equals(name, StringComparison.OrdinalIgnoreCase))
                return args[i + 1];
        }
        return null;
    }
}
