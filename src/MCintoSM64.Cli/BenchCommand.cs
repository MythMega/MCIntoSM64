using System.Diagnostics;
using MCintoSM64.Core.Export;
using MCintoSM64.Core.Mesh;
using MCintoSM64.Core.Models;
using MCintoSM64.Core.Render;

namespace MCintoSM64.Cli;

/// <summary>
/// Headless measurements: <c>mcintosm64-cli bench</c> times the mesher and the software
/// preview on a synthetic zone, <c>mcintosm64-cli vulkan</c> renders one frame with the
/// Vulkan backend and prints what it got.
/// </summary>
internal static class BenchCommand
{
    /// <summary>A hilly zone with slabs, glass and a cave, built in memory.</summary>
    public static Project SyntheticProject(int size = 96, int height = 48)
    {
        var grid = new int[size * height * size];
        Array.Fill(grid, -1);
        var palette = new[]
        {
            new BlockState("minecraft:stone"),
            new BlockState("minecraft:dirt"),
            new BlockState("minecraft:grass_block"),
            new BlockState("minecraft:glass"),
        };

        int Index(int x, int y, int z) => (y * size + z) * size + x;
        for (int z = 0; z < size; z++)
        {
            for (int x = 0; x < size; x++)
            {
                double wave = (Math.Sin(x * 0.18) + Math.Cos(z * 0.14)) * 2.5;
                int top = Math.Clamp(12 + (int)wave, 1, height - 2);
                for (int y = 0; y <= top; y++)
                {
                    grid[Index(x, y, z)] = y == top ? 2 : (y > top - 4 ? 1 : 0);
                }

                // a glass tower every 16 blocks, so the alpha layer has work
                if (x % 16 == 0 && z % 16 == 0)
                {
                    for (int y = top + 1; y < Math.Min(height, top + 6); y++)
                    {
                        grid[Index(x, y, z)] = 3;
                    }
                }
            }
        }

        var structure = new Structure((size, height, size), palette, grid);
        Project project = Project.CreateEmpty();
        project.CurrentZone.AttachStructure(structure, Array.Empty<byte>(), "bench.schem");
        return project;
    }

    public static int Run(List<string> args)
    {
        int size = args.Count > 0 && int.TryParse(args[0], out int parsed) ? parsed : 96;
        Project project = SyntheticProject(size);
        Console.WriteLine($"zone {size}x48x{size} ({project.CurrentZone.Structure?.CellCount ?? 0} cells)");

        ZoneCompiler.BuildCells(project.CurrentZone, project.Surface);
        int frames = 5;

        var meshTimes = new List<double>();
        List<Face> faces = new();
        for (int i = 0; i < 3; i++)
        {
            var watch = Stopwatch.StartNew();
            (faces, MeshStats stats) = ZoneCompiler.CompileZone(project.CurrentZone, project, preview: true);
            meshTimes.Add(watch.Elapsed.TotalMilliseconds);
            if (i == 0)
            {
                Console.WriteLine($"mesh: {stats.Faces} faces, {stats.Tris} tris, {stats.Cells} cells");
            }
        }

        Console.WriteLine($"mesh   : best {meshTimes.Min():F1} ms, all [{string.Join(", ", meshTimes.Select(t => t.ToString("F1")))}]");

        var sizes = new[] { (640, 460), (1280, 960) };
        using var vulkan = VulkanPreviewRenderer.IsAvailable ? new VulkanPreviewRenderer() : null;
        foreach ((int width, int height) in sizes)
        {
            var scene = new PreviewScene { Faces = faces, Width = width, Height = height };
            var softwareTimes = new List<double>();
            for (int i = 0; i < frames; i++)
            {
                var watch = Stopwatch.StartNew();
                SoftwarePreviewRenderer.Render(scene);
                softwareTimes.Add(watch.Elapsed.TotalMilliseconds);
            }

            Console.WriteLine($"logiciel {width}x{height}: best {softwareTimes.Min():F1} ms, {1000 / softwareTimes.Min():F0} fps");

            if (vulkan is null)
            {
                continue;
            }

            vulkan.Render(scene);   // warm up: device creation is not a frame cost
            var vulkanTimes = new List<double>();
            TextureImage frame = null!;
            for (int i = 0; i < frames; i++)
            {
                // a hair of pan per frame, so the renderer cannot reuse the
                // previous frame from its cache
                scene.PanX = (i + 1) * 0.01;
                var watch = Stopwatch.StartNew();
                frame = vulkan.Render(scene);
                vulkanTimes.Add(watch.Elapsed.TotalMilliseconds);
            }

            scene.PanX = 0;

            Console.WriteLine($"vulkan   {width}x{height}: best {vulkanTimes.Min():F1} ms, {1000 / vulkanTimes.Min():F0} fps ({Painted(frame)} pixels peints)");
            Console.WriteLine($"         geometrie {vulkan.LastGeometryMs:F1} ms, dessin {vulkan.LastGpuMs:F1} ms, retour memoire {vulkan.LastReadbackMs:F1} ms");
        }

        if (vulkan is not null)
        {
            Console.WriteLine("adapter vulkan: " + vulkan.AdapterName);
        }
        else
        {
            Console.WriteLine("vulkan: not available on this machine");
        }

        return 0;
    }

    public static int VulkanCommand(List<string> args)
    {
        if (!VulkanPreviewRenderer.IsAvailable)
        {
            Console.WriteLine("vulkan: not available (no loader or no device)");
            return 1;
        }

        Project project = SyntheticProject(48);
        (List<Face> faces, MeshStats stats) = ZoneCompiler.CompileZone(project.CurrentZone, project, preview: true);
        var scene = new PreviewScene
        {
            Faces = faces,
            Width = 400,
            Height = 300,
        };

        using var renderer = new VulkanPreviewRenderer();
        TextureImage first = renderer.Render(scene);
        TextureImage second = renderer.Render(scene);
        int painted = Painted(first);
        bool same = first.Rgba.AsSpan().SequenceEqual(second.Rgba);
        Console.WriteLine($"adapter: {renderer.AdapterName}");
        Console.WriteLine($"frame: {first.Width}x{first.Height}, painted {painted}/{first.Rgba.Length / 4}, faces {stats.Faces}");
        Console.WriteLine($"stable between two frames: {same}");

        foreach (string path in args)
        {
            if (!path.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            using var bitmap = Core.Imaging.Bitmap.FromTextureImage(first);
            Console.WriteLine(Core.Imaging.Bitmap.SavePng(bitmap, path)
                ? "wrote " + path
                : "could not write " + path);
        }

        bool ok = painted > 1000;
        Console.WriteLine(ok ? "VULKAN OK" : "VULKAN EMPTY FRAME");
        return ok ? 0 : 1;
    }

    private static int Painted(TextureImage image)
    {
        int painted = 0;
        for (int i = 0; i < image.Rgba.Length; i += 4)
        {
            // the background is (32, 36, 44)
            if (image.Rgba[i] != 32 || image.Rgba[i + 1] != 36 || image.Rgba[i + 2] != 44)
            {
                painted++;
            }
        }

        return painted;
    }
}
