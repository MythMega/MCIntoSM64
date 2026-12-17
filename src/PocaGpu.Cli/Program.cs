using PocaGpu.Core.App;
using PocaGpu.Core.Export;
using PocaGpu.Core.Models;

namespace PocaGpu.Cli;

/// <summary>
/// Headless companion: <c>pocagpu selftest</c> checks the readers, the mesher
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
            if (Environment.GetEnvironmentVariable("POCA_TRACE") == "1")
            {
                Console.Error.WriteLine(exception);
            }

            return 2;
        }
    }

    private static int Help()
    {
        Console.WriteLine("pocagpu selftest [fixtures-dir]");
        Console.WriteLine("pocagpu export <projet.sm64proj> <dossier-sortie>");
        Console.WriteLine("pocagpu import <assetsDir> <structure> <projet.sm64proj> [dossier-sortie]");
        Console.WriteLine("pocagpu icons [dossier-sortie]");
        Console.WriteLine("pocagpu inspect <assetsDir> <fichier>... [--export]");
        Console.WriteLine("pocagpu bench [taille]");
        Console.WriteLine("pocagpu vulkan [capture.png]");
        return 0;
    }

    private static int ExportCommand(List<string> args)
    {
        if (args.Count < 2)
        {
            return Help();
        }

        Project project = Project.Load(args[0]);
        ExportReport report = ModExporter.Export(project, args[1]);
        Console.WriteLine($"mod: {report.ModDir} ({report.Files.Count} files)");
        foreach (string warning in report.Warnings)
        {
            Console.WriteLine("warning: " + warning);
        }

        return 0;
    }
}
