using MCintoSM64.Core.Imaging;
using MCintoSM64.Core.Icons;
using MCintoSM64.Core.Render;
using SkiaSharp;

namespace MCintoSM64.Cli;

/// <summary>
/// <c>mcintosm64-cli icons [outDir]</c>: writes one 8x8 two-colour PNG per placeable
/// item. The palette reads only these files; the letter and the name it shows
/// come from <see cref="ItemIcons"/> at run time, so no index file is written.
/// </summary>
internal static class IconCommand
{
    public static int Run(List<string> args)
    {
        string outDir = args.Count > 0 ? Path.GetFullPath(args[0]) : DefaultDir();
        Directory.CreateDirectory(outDir);

        int objects = 0, blocks = 0;
        foreach (IconItem item in ItemIcons.All())
        {
            TextureImage png = ItemIcons.Png(item.Id);
            using SKBitmap bitmap = Bitmap.FromTextureImage(png);
            string path = Path.Combine(outDir, item.Id + ".png");
            if (!Bitmap.SavePng(bitmap, path))
            {
                Console.Error.WriteLine("cannot write " + path);
                return 1;
            }

            if (item.Family == IconFamily.Object)
            {
                objects++;
            }
            else
            {
                blocks++;
            }
        }

        Console.WriteLine($"icons: {objects + blocks} PNG ({objects} objets, {blocks} blocs) dans {outDir}");
        return 0;
    }

    /// <summary>Repo <c>assets/sm64icons</c> when the command runs from the tree, else the working directory.</summary>
    private static string DefaultDir()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        for (int i = 0; i < 8 && dir is not null; i++)
        {
            string candidate = Path.Combine(dir.FullName, "App", "MCintoSM64", "assets", "sm64icons");
            if (Directory.Exists(Path.Combine(dir.FullName, "App", "MCintoSM64")))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        return Path.Combine(Directory.GetCurrentDirectory(), "assets", "sm64icons");
    }
}
