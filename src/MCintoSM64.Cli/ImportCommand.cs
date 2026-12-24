using MCintoSM64.Core.App;
using MCintoSM64.Core.Blocks;
using MCintoSM64.Core.Export;
using MCintoSM64.Core.Models;
using MCintoSM64.Core.Structures;

namespace MCintoSM64.Cli;

/// <summary>
/// <c>mcintosm64-cli import &lt;assetsDir&gt; &lt;structure&gt; &lt;projet.sm64proj&gt; [dossier-sortie]</c>:
/// imports a structure the way the editor does (auto mapping + marker
/// objects), saves the project, and optionally exports the mod.
/// </summary>
internal static class ImportCommand
{
    public static int Run(List<string> args)
    {
        if (args.Count < 3)
        {
            Console.WriteLine("usage: mcintosm64-cli import <assetsDir> <structure> <projet.sm64proj> [dossier-sortie]");
            return 2;
        }

        string assetsDir = args[0];
        string structurePath = args[1];
        string projectPath = args[2];
        BlockCatalog.EnsureCatalog(assetsDir);
        Structure structure = StructureReader.Read(structurePath);
        var project = Project.CreateEmpty();
        project.Name = Path.GetFileNameWithoutExtension(structurePath);
        project.AssetsDir = Path.GetFullPath(assetsDir);
        project.Textures = true;
        project.CurrentZone.AttachStructure(structure, File.ReadAllBytes(structurePath), Path.GetFileName(structurePath), project);
        string? folder = Path.GetDirectoryName(Path.GetFullPath(projectPath));
        if (!string.IsNullOrEmpty(folder))
        {
            Directory.CreateDirectory(folder);
        }

        project.Save(projectPath);
        Console.WriteLine($"project: {projectPath}");
        Console.WriteLine($"structure: {structure.Size.X}x{structure.Size.Y}x{structure.Size.Z}, " +
                          $"{structure.Palette.Count} states, {structure.Markers.Count} markers");
        Console.WriteLine($"objects: {project.CurrentZone.Objects.Count}");
        foreach (IGrouping<string, PlacedObject> group in project.CurrentZone.Objects
                     .GroupBy(obj => obj.Kind).OrderBy(group => group.Key, StringComparer.Ordinal))
        {
            Console.WriteLine($"   {group.Key}: {group.Count()}");
        }

        if (args.Count > 3)
        {
            ExportReport report = ModExporter.Export(
                project, args[3], coinGround: CoinGroundSettings.FromFolders(Folders.Load()));
            Console.WriteLine($"mod: {report.ModDir} ({report.Files.Count} files)");
            foreach (string warning in report.Warnings)
            {
                Console.WriteLine("warning: " + warning);
            }
        }

        return 0;
    }
}
