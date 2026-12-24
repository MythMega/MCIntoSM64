using MCintoSM64.Core.Imaging;
using MCintoSM64.Core.Render;
using SkiaSharp;

namespace MCintoSM64.Core.Blocks;

/// <summary>
/// Minecraft texture loading, ported from <c>sm64editor.blocks</c>.
/// Every PNG is normalised to 16x16 RGBA16-compatible pixels; animated
/// textures keep their first frame.
/// </summary>
public static class BlockTextures
{
    public const int TexSize = 16;

    /// <summary>Opaque grass block side (dirt + baked green fringe).</summary>
    public const string GrassSideTexture = "grass_block_side";

    /// <summary>Grey fringe alpha-overlaid on the side, tinted per section.</summary>
    public const string GrassSideOverlayTexture = "grass_block_side_overlay";

    /// <summary>
    /// Locate the <c>minecraft</c> folder that holds <c>textures/block</c>.
    /// Accepts a resource-pack root, a bare <c>.../minecraft</c> folder, or a
    /// Minecraft install's <c>assets</c> directory.
    /// </summary>
    public static string? FindAssetsDir(string start)
    {
        string here;
        try
        {
            here = Path.GetFullPath(string.IsNullOrEmpty(start) ? "." : start);
        }
        catch (Exception)
        {
            return null;
        }

        var roots = new List<string> { here };
        for (int i = 0; i < 6; i++)
        {
            DirectoryInfo? parent = Directory.GetParent(here);
            if (parent is null)
            {
                break;
            }

            here = parent.FullName;
            roots.Add(here);
        }

        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        roots.Add(Path.Combine(home, ".minecraft", "assets"));
        roots.Add(Path.Combine(home, ".minecraft"));

        string[] relative = { "", "texture_minecraft", Path.Combine("texture_minecraft", "assets"), "assets" };
        foreach (string root in roots)
        {
            foreach (string rel in relative)
            {
                string baseDir = rel.Length == 0 ? root : Path.Combine(root, rel);
                foreach (string sub in new[] { "", "minecraft" })
                {
                    string candidate = sub.Length == 0 ? baseDir : Path.Combine(baseDir, sub);
                    if (Directory.Exists(Path.Combine(candidate, "textures", "block")))
                    {
                        return candidate;
                    }
                }
            }
        }

        return null;
    }

    /// <summary>The <c>textures/block</c> folder of an assets directory.</summary>
    public static string? BlockTextureDir(string assetsDir)
    {
        if (string.IsNullOrEmpty(assetsDir))
        {
            return null;
        }

        string direct = Path.Combine(assetsDir, "textures", "block");
        if (Directory.Exists(direct))
        {
            return direct;
        }

        string nested = Path.Combine(assetsDir, "minecraft", "textures", "block");
        return Directory.Exists(nested) ? nested : null;
    }

    /// <summary>Load and normalise every requested texture to 16x16 RGBA.</summary>
    public static TextureSet Load(string assetsDir, IEnumerable<string> names)
    {
        string? blockDir = BlockTextureDir(assetsDir);
        var result = new TextureSet();
        var wanted = names.Where(n => !string.IsNullOrEmpty(n)).Distinct(StringComparer.Ordinal)
            .OrderBy(n => n, StringComparer.Ordinal).ToList();
        if (blockDir is null)
        {
            result.Missing.AddRange(wanted);
            return result;
        }

        // The grass block side needs its grey fringe overlay to tint the grass
        // without touching the dirt. It is optional: a pack without it keeps
        // the base texture unchanged.
        if (wanted.Contains(GrassSideTexture) && !wanted.Contains(GrassSideOverlayTexture)
            && File.Exists(Path.Combine(blockDir, GrassSideOverlayTexture + ".png")))
        {
            wanted.Add(GrassSideOverlayTexture);
            wanted.Sort(StringComparer.Ordinal);
        }

        foreach (string name in wanted)
        {
            string path = Path.Combine(blockDir, name + ".png");
            if (!File.Exists(path))
            {
                result.Missing.Add(name);
                continue;
            }

            try
            {
                TextureImage image = LoadNormalized(path);
                result.Images[name] = image;
                result.Averages[name] = AverageColor(image);
            }
            catch (Exception)
            {
                result.Missing.Add(name);
            }
        }

        return result;
    }

    /// <summary>Read one PNG, keep the first frame of an animated strip, resize to 16x16.</summary>
    public static TextureImage LoadNormalized(string path)
    {
        using SKBitmap? source = Bitmap.Decode(path)
            ?? throw new InvalidDataException("cannot decode " + path);
        // Animated textures (water_still, lava_still, ...) are a vertical film
        // strip: keep the first frame instead of squeezing the whole strip.
        return Bitmap.Normalize(source, TexSize);
    }

    /// <summary>Average colour of a texture, alpha &gt; 8 only (4x4 tent downsample).</summary>
    public static (byte R, byte G, byte B) AverageColor(TextureImage image) => Bitmap.Average(image);

    /// <summary>Texture name -> final RGBA image, with the section's tints baked in.</summary>
    public static Dictionary<string, TextureImage> FinalImages(
        TextureSet assets, IEnumerable<string> names, BlockTints? tints = null)
    {
        var result = new Dictionary<string, TextureImage>(StringComparer.Ordinal);
        foreach (string name in names.Distinct(StringComparer.Ordinal))
        {
            TextureImage? source = assets.Get(name);
            if (source is null)
            {
                continue;
            }

            (byte R, byte G, byte B)? applied = AppliedTint(name, tints);
            if (name == GrassSideTexture)
            {
                TextureImage? overlay = assets.Get(GrassSideOverlayTexture);
                result[name] = overlay is null || applied is not { } sideTint
                    ? source
                    : CompositeGrassSide(source, overlay, sideTint);
                continue;
            }

            result[name] = applied is { } tint ? TintImage(source, tint) : source;
        }

        return result;
    }

    public static Dictionary<string, (byte R, byte G, byte B)> ImageAverages(
        IReadOnlyDictionary<string, TextureImage> images) =>
        images.ToDictionary(kv => kv.Key, kv => AverageColor(kv.Value), StringComparer.Ordinal);

    public static (byte R, byte G, byte B) GrassBlockTint(BlockTints? tints = null)
    {
        BlockTint tint = (tints ?? BlockTints.Default).GrassBlock;
        return (tint.R, tint.G, tint.B);
    }

    /// <summary>
    /// The RGB colour multiplied onto one texture by these tints, or null when
    /// the texture is not tinted. <paramref name="tinted"/> may pass a
    /// prebuilt <see cref="TintedTextures"/> table for these tints.
    /// </summary>
    public static (byte R, byte G, byte B)? AppliedTint(
        string name,
        BlockTints? tints = null,
        IReadOnlyDictionary<string, (byte R, byte G, byte B)>? tinted = null)
    {
        BlockTints colours = tints ?? BlockTints.Default;
        if (name == GrassSideTexture)
        {
            return GrassBlockTint(colours);
        }

        IReadOnlyDictionary<string, (byte R, byte G, byte B)> table = tinted ?? TintedTextures(colours);
        return table.TryGetValue(name, out (byte R, byte G, byte B) tint) ? tint : null;
    }

    /// <summary>
    /// Paste the opaque side texture and alpha-blend the grey overlay tinted by
    /// the grass_block colour on top: the dirt keeps its exact pixels and only
    /// the overlay fringe is multiplied by the colour.
    /// </summary>
    public static TextureImage CompositeGrassSide(
        TextureImage baseImage,
        TextureImage? overlay,
        (byte R, byte G, byte B) tint)
    {
        if (overlay is null)
        {
            return baseImage;
        }

        int width = baseImage.Width;
        int height = baseImage.Height;
        var data = new byte[baseImage.Rgba.Length];
        for (int y = 0; y < height; y++)
        {
            int oy = overlay.Height == height ? y : (y * overlay.Height) / Math.Max(1, height);
            for (int x = 0; x < width; x++)
            {
                int ox = overlay.Width == width ? x : (x * overlay.Width) / Math.Max(1, width);
                int bi = ((y * width) + x) * 4;
                int oi = ((oy * overlay.Width) + ox) * 4;
                int a = overlay.Rgba[oi + 3];
                int br = baseImage.Rgba[bi];
                int bg = baseImage.Rgba[bi + 1];
                int bb = baseImage.Rgba[bi + 2];
                int ba = baseImage.Rgba[bi + 3];
                int tr = overlay.Rgba[oi] * tint.R / 255;
                int tg = overlay.Rgba[oi + 1] * tint.G / 255;
                int tb = overlay.Rgba[oi + 2] * tint.B / 255;
                data[bi] = (byte)(((tr * a) + (br * (255 - a))) / 255);
                data[bi + 1] = (byte)(((tg * a) + (bg * (255 - a))) / 255);
                data[bi + 2] = (byte)(((tb * a) + (bb * (255 - a))) / 255);
                data[bi + 3] = (byte)(a + ((ba * (255 - a)) / 255));
            }
        }

        return new TextureImage(width, height, data);
    }

    /// <summary>Multiply every texel by a tint (integer division by 255, like PIL).</summary>
    public static TextureImage TintImage(TextureImage image, (byte R, byte G, byte B) tint)
    {
        var data = new byte[image.Rgba.Length];
        Array.Copy(image.Rgba, data, data.Length);
        for (int i = 0; i < data.Length; i += 4)
        {
            data[i] = (byte)(data[i] * tint.R / 255);
            data[i + 1] = (byte)(data[i + 1] * tint.G / 255);
            data[i + 2] = (byte)(data[i + 2] * tint.B / 255);
        }

        return new TextureImage(image.Width, image.Height, data);
    }

    /// <summary>
    /// The tint table for a section: grey leaves use the leaves colour, grey
    /// grass plants the grass colour, grass_block its own colour and water
    /// textures the water colour. A null setting gives the historical baked
    /// colours (<see cref="BlockTints.Default"/>).
    /// </summary>
    public static IReadOnlyDictionary<string, (byte R, byte G, byte B)> TintedTextures(BlockTints? tints = null)
    {
        BlockTints colours = tints ?? BlockTints.Default;
        var tinted = new Dictionary<string, (byte, byte, byte)>(StringComparer.Ordinal);
        foreach (BlockDef definition in BlockCatalog.Catalog.Values)
        {
            if (definition.TintGroup != BlockTintGroup.None)
            {
                tinted[definition.Top] = TintFor(definition.TintGroup, colours);
            }
        }

        foreach (BlockDef definition in BlockCatalog.Catalog.Values)
        {
            // The grass block side is a composite: its base stays unchanged
            // and only GrassSideOverlayTexture is multiplied by the colour.
            if (definition.TintGroup != BlockTintGroup.None
                && definition.Side != GrassSideTexture
                && !tinted.ContainsKey(definition.Side))
            {
                tinted[definition.Side] = TintFor(definition.TintGroup, colours);
            }
        }

        // short grass and both halves of tall grass are grey PNGs: the grass
        // group has its own colour, around the leaves colour by default
        (byte R, byte G, byte B) grassTint = (colours.Grass.R, colours.Grass.G, colours.Grass.B);
        tinted.TryAdd("short_grass", grassTint);
        tinted.TryAdd("tall_grass_top", grassTint);
        tinted.TryAdd("tall_grass_bottom", grassTint);
        // ferns use the same grey PNGs and the same grass group
        tinted.TryAdd("fern", grassTint);
        tinted.TryAdd("large_fern_top", grassTint);
        tinted.TryAdd("large_fern_bottom", grassTint);
        // water uses its own colour; TintImage and ApplyTint multiply only
        // R, G and B, so the alpha of water_still and water_flow is kept
        (byte R, byte G, byte B) waterTint = (colours.Water.R, colours.Water.G, colours.Water.B);
        tinted["water_still"] = waterTint;
        tinted["water_flow"] = waterTint;
        return tinted;
    }

    private static (byte R, byte G, byte B) TintFor(BlockTintGroup group, BlockTints colours) => group switch
    {
        BlockTintGroup.GrassBlock => (colours.GrassBlock.R, colours.GrassBlock.G, colours.GrassBlock.B),
        _ => (colours.Leaves.R, colours.Leaves.G, colours.Leaves.B),
    };

    /// <summary>
    /// 64 tiles of 32x32 for <c>GEO_BACKGROUND_EXT</c>.  A wide panorama keeps
    /// its width in the middle four rows, the rows above and below repeat its
    /// edge pixels so the sky has no seam; any other image is fitted.
    /// </summary>
    public static List<TextureImage> SkyboxTiles(byte[] pngBytes, int tile = 32, int grid = 8)
    {
        int size = tile * grid;
        using SKBitmap? decoded = Bitmap.Decode(pngBytes);
        if (decoded is null || decoded.Width == 0 || decoded.Height == 0)
        {
            return new List<TextureImage>();
        }

        // Lanczos, like Pillow: a cubic resize puts a different gradient at the
        // panorama edges and the sky no longer matches the Python exporter.
        TextureImage source = Bitmap.ToTextureImage(decoded);
        var canvas = new byte[size * size * 4];
        if (source.Width >= source.Height * 2)
        {
            int panoramaHeight = tile * 4;
            TextureImage panorama = Bitmap.ResizeLanczos(source, size, panoramaHeight);
            int top = (size - panoramaHeight) / 2;
            Buffer.BlockCopy(panorama.Rgba, 0, canvas, top * size * 4, panorama.Rgba.Length);
            for (int y = 0; y < top; y++)
            {
                Array.Copy(panorama.Rgba, 0, canvas, y * size * 4, size * 4);
            }

            int bottom = size - top - panoramaHeight;
            int lastRow = (panoramaHeight - 1) * size * 4;
            for (int y = 0; y < bottom; y++)
            {
                Array.Copy(panorama.Rgba, lastRow, canvas, (top + panoramaHeight + y) * size * 4, size * 4);
            }
        }
        else
        {
            // cover the square, centred (ImageOps.fit behaviour)
            double ratio = Math.Max(size / (double)source.Width, size / (double)source.Height);
            int width = Math.Max(1, (int)Math.Round(source.Width * ratio));
            int height = Math.Max(1, (int)Math.Round(source.Height * ratio));
            TextureImage scaled = Bitmap.ResizeLanczos(source, width, height);
            int offsetX = Math.Max(0, (width - size) / 2);
            int offsetY = Math.Max(0, (height - size) / 2);
            for (int y = 0; y < size; y++)
            {
                Array.Copy(scaled.Rgba, (((offsetY + y) * width) + offsetX) * 4,
                    canvas, y * size * 4, size * 4);
            }
        }

        var tiles = new List<TextureImage>(grid * grid);
        for (int row = 0; row < grid; row++)
        {
            for (int col = 0; col < grid; col++)
            {
                var part = new byte[tile * tile * 4];
                for (int y = 0; y < tile; y++)
                {
                    Array.Copy(canvas, (((row * tile) + y) * size * 4) + (col * tile * 4),
                        part, y * tile * 4, tile * 4);
                }

                tiles.Add(new TextureImage(tile, tile, part));
            }
        }

        return tiles;
    }

    public static TextureImage ToTextureImage(SKBitmap image) => Bitmap.ToTextureImage(image);
}
