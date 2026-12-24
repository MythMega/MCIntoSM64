using MCintoSM64.Core.App;
using MCintoSM64.Core.Export;
using MCintoSM64.Core.Models;

namespace MCintoSM64.Cli;

/// <summary>
/// Headless companion: <c>mcintosm64-cli selftest</c> checks the readers, the mesher
/// and the exporter without a window. Used by the build scripts and by CI.
/// </summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        Log.Setup(AppPaths.LogDir());
        string command = args.Length > 0 ? args[0].ToLowerInvariant() : "help";
        try
        {
            return command switch
            {
                "selftest" => SelfTest.Run(args.Skip(1).ToList()),
                "export" => ExportCommand(args.Skip(1).ToList()),
                "import" => ImportCommand.Run(args.Skip(1).ToList()),
                "bench" => BenchCommand.Run(args.Skip(1).ToList()),
                "vulkan" => BenchCommand.VulkanCommand(args.Skip(1).ToList()),
                "icons" => IconCommand.Run(args.Skip(1).ToList()),
                "inspect" => InspectCommand.Run(args.Skip(1).ToList()),
                _ => Help(),
            };
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine("error: " + exception.Message);
            if (Environment.GetEnvironmentVariable("MCINTOSM64_TRACE") == "1")
            {
                Console.Error.WriteLine(exception);
            }

            return 2;
        }
    }

    private static int Help()
    {
        Console.WriteLine("mcintosm64-cli selftest [fixtures-dir]");
        Console.WriteLine("mcintosm64-cli export <projet.sm64proj> <dossier-sortie>");
        Console.WriteLine("mcintosm64-cli import <assetsDir> <structure> <projet.sm64proj> [dossier-sortie]");
        Console.WriteLine("mcintosm64-cli icons [dossier-sortie]");
        Console.WriteLine("mcintosm64-cli inspect <assetsDir> <fichier>... [--export]");
        Console.WriteLine("mcintosm64-cli bench [taille]");
        Console.WriteLine("mcintosm64-cli vulkan [capture.png]");
        return 0;
    }

    private static int ExportCommand(List<string> args)
    {
        if (args.Count < 2)
        {
            return Help();
        }

        Project project = Project.Load(args[0]);
        ExportReport report = ModExporter.Export(
            project, args[1], coinGround: CoinGroundSettings.FromFolders(Folders.Load()));
        Console.WriteLine($"mod: {report.ModDir} ({report.Files.Count} files)");
        foreach (string warning in report.Warnings)
        {
            Console.WriteLine("warning: " + warning);
        }

        return 0;
    }
}
