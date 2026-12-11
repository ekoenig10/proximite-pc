using System.Security.Principal;

namespace ProximitePC.Services.Deverrouillage;

/// <summary>Points d'entrée CLI élevés (--installer-module / --desinstaller-module).</summary>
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
                Console.Error.WriteLine("ERREUR : élévation administrateur requise.");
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
                Console.WriteLine("OK install-machine dest=" + dest);
                return 0;
            }

            if (args.Any(a => a.Equals(ModuleMachineInstaller.UninstallArg, StringComparison.OrdinalIgnoreCase)))
            {
                var installer = new ModuleMachineInstaller(new RealModuleMachineIo());
                installer.ExecuteUninstall();
                Console.WriteLine("OK uninstall-machine");
                return 0;
            }

            Console.Error.WriteLine("Commande module inconnue.");
            return 1;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("ERREUR " + ex.GetType().Name + ": " + ex.Message);
            return 1;
        }
    }

    public static bool TryLaunchSelfElevated(string argument, string? userSid, out string? errorMessage)
    {
        var exe = Environment.ProcessPath
            ?? throw new InvalidOperationException("Chemin exe introuvable.");
        var args = argument;
        if (!string.IsNullOrWhiteSpace(userSid))
            args += " --utilisateur-sid " + userSid;
        var launcher = new ShellExecuteElevatedLauncher();
        return launcher.TryLaunchElevated(exe, args, out errorMessage);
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
