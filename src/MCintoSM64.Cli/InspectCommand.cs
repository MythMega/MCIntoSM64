using MCintoSM64.Core.App;
using MCintoSM64.Core.Blocks;
using MCintoSM64.Core.Export;
using MCintoSM64.Core.Models;
using MCintoSM64.Core.Structures;

namespace MCintoSM64.Cli;

/// <summary>
/// <c>mcintosm64-cli inspect &lt;assetsDir&gt; &lt;file&gt;... [--export]</c>: shows the target
/// block chosen for every state of a structure file, and with <c>--export</c>
/// runs the exporter too so a missing texture or a bad shape shows up here.
/// </summary>
internal static class InspectCommand
{
    public static int Run(List<string> args)
    {
        bool export = args.Remove("--export");
        if (args.Count < 2)
        {
            Console.WriteLine("usage: mcintosm64-cli inspect <assetsDir> <fichier>... [--export]");
            return 2;
        }

        BlockCatalog.EnsureCatalog(args[0]);
        Console.WriteLine($"catalogue: {BlockCatalog.Catalog.Count} blocs");
        int failures = 0;
        foreach (string path in args.Skip(1))
        {
            Structure structure = StructureReader.Read(path);
            var zone = new Zone();
            zone.AttachStructure(structure, File.ReadAllBytes(path), Path.GetFileName(path));
            Console.WriteLine($"== {Path.GetFileName(path)} {structure.Size.X}x{structure.Size.Y}x{structure.Size.Z}");
            foreach (BlockState state in structure.Palette)
            {
                Mapping mapping = zone.Mapping[state.Short];
                Console.WriteLine($"   {mapping.Target,-28} {mapping.Shape,-10} {state.Name}");
                if (mapping.Target is BlockCatalog.NoneTarget or BlockCatalog.IgnoreTarget)
                {
                    failures++;
                }
            }

            if (export)
            {
                failures += Export(zone, structure, args[0]);
            }
        }

        return failures == 0 ? 0 : 1;
    }

    private static int Export(Zone zone, Structure structure, string assetsDir)
    {
        var project = Project.CreateEmpty();
        project.AssetsDir = assetsDir;
        Zone target = project.CurrentZone;
        target.AttachStructure(structure, zone.StructureBytes, zone.StructureName);

        string outDir = Path.Combine(Path.GetTempPath(), "mcintosm64-inspect");
        if (Directory.Exists(outDir))
        {
            Directory.Delete(outDir, true);
        }

        ExportReport report = ModExporter.Export(
            project, outDir, coinGround: CoinGroundSettings.FromFolders(Folders.Load()));
        Console.WriteLine($"export: {report.Files.Count} fichiers, {report.Warnings.Count} avertissements");
        foreach (string warning in report.Warnings.Take(40))
        {
            Console.WriteLine("   warning: " + warning);
        }

        Directory.Delete(outDir, true);
        return report.Warnings.Count;
    }
}
