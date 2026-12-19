using MCintoSM64.Core.Blocks;
using MCintoSM64.Core.Models;
using MCintoSM64.Core.Render;

namespace MCintoSM64.Core.Icons;

public enum IconFamily
{
    Object,
    Block,
}

/// <summary>
/// One placeable item: its 8x8 icon (two close colours) and a short letter the
/// palette keeps for the search box.
/// </summary>
public sealed record IconItem(
    string Id,
    IconFamily Family,
    string Label,
    string Letter,
    (byte R, byte G, byte B) Colour,
    int Glyph,
    (byte R, byte G, byte B) Shade)
{
    public string Hex => $"#{Colour.R:x2}{Colour.G:x2}{Colour.B:x2}";

    public string ShadeHex => $"#{Shade.R:x2}{Shade.G:x2}{Shade.B:x2}";

    public string FamilyName => Family == IconFamily.Object ? "object" : "block";
}

/// <summary>
/// Icons for every placeable item. Each icon is an 8x8 glyph drawn with two
/// close colours (the base colour and a darker shade of it), so items are told
/// apart by shape first and by hue second. A block colour and glyph come from
/// its own id (FNV-1a), never from its place in the catalogue: a block added to
/// the texture pack keeps every other icon as it was. The hash is written here,
/// not <c>string.GetHashCode</c>, so the result is stable across runs and
/// platforms.
/// </summary>
public static class ItemIcons
{
    public const int Size = 8;

    /// <summary>Stone-like shapes used by the block icons, picked by the id hash.</summary>
    private static readonly int[] BlockGlyphs = { 0, 1, 2, 3, 14, 15, 20, 21, 22, 16, 7, 10 };

    /// <summary>8x8 masks: '#' base colour, '+' shade, '.' transparent.</summary>
    private static readonly string[] Glyphs =
    {
        // 0 cube with a lifted corner
        "########" + "#++++++#" + "#+####+#" + "#+#++#+#" +
        "#+#++#+#" + "#+####+#" + "#++++++#" + "########",
        // 1 brick courses
        "++++++++" + "+##+##+#" + "++++++++" + "##+#+###" +
        "++++++++" + "+###+##+" + "++++++++" + "##+###+#",
        // 2 slab on the floor
        "++++++++" + "++++++++" + "++++++++" + "++++++++" +
        "########" + "#++++++#" + "########" + "########",
        // 3 stairs
        "++++####" + "++++####" + "++++####" + "++++++++" +
        "####++++" + "####++++" + "########" + "########",
        // 4 coin
        ".######." + "########" + "##++++##" + "#+#++#+#" +
        "#+#++#+#" + "##++++##" + "########" + ".######.",
        // 5 star
        "...##..." + "..####.." + "########" + ".######." +
        "..++++.." + ".##++##." + ".#....#." + "........",
        // 6 mob face
        "########" + "########" + "#++##++#" + "#++##++#" +
        "########" + "##++++##" + "########" + "########",
        // 7 box
        "########" + "##....##" + "#.#..#.#" + "#..#.#.#" +
        "#..#.#.#" + "#.#..#.#" + "##....##" + "########",
        // 8 flame
        "...++..." + "..++++.." + "..++++.." + ".++++++." +
        ".++##++." + ".+####+." + "..####.." + "...++...",
        // 9 heart
        ".##..##." + "########" + "########" + "########" +
        ".######." + "..####.." + "...##..." + "........",
        // 10 shell
        "..####.." + ".######." + "##++++##" + "##++++##" +
        ".######." + "..####.." + ".######." + "##....##",
        // 11 sign
        "########" + "#+#+#+#+" + "########" + "#+#+#+#+" +
        "########" + "...##..." + "...##..." + "..####..",
        // 12 portal
        "..####.." + ".#....#." + "#..##..#" + "#.#..#.#" +
        "#.#..#.#" + "#..##..#" + ".#....#." + "..####..",
        // 13 switch
        "........" + ".######." + ".#....#." + ".#.##.#." +
        ".#.##.#." + ".#....#." + ".######." + "........",
        // 14 checker
        "##++##++" + "##++##++" + "++##++##" + "++##++##" +
        "##++##++" + "##++##++" + "++##++##" + "++##++##",
        // 15 stripes
        "########" + "++++++++" + "########" + "++++++++" +
        "########" + "++++++++" + "########" + "++++++++",
        // 16 diamond
        "...##..." + "..####.." + ".######." + "########" +
        "########" + ".######." + "..####.." + "...##...",
        // 17 eye
        "........" + ".######." + "##++++##" + "##+##+##" +
        "##+##+##" + "##++++##" + ".######." + "........",
        // 18 plus
        "..####.." + "..####.." + "########" + "########" +
        "########" + "########" + "..####.." + "..####..",
        // 19 arrow up
        "...##..." + "..####.." + ".######." + "########" +
        "..####.." + "..####.." + "..####.." + "..####..",
        // 20 ring
        "########" + "#......#" + "#.####.#" + "#.#..#.#" +
        "#.#..#.#" + "#.####.#" + "#......#" + "########",
        // 21 bars
        "########" + "#......#" + "#......#" + "########" +
        "#......#" + "#......#" + "########" + "........",
        // 22 dots grid
        "##..##.." + "##..##.." + "........" + "..##..##" +
        "..##..##" + "........" + "##..##.." + "##..##..",
        // 23 dotted column
        "..####.." + "..####.." + "........" + "..####.." +
        "..####.." + "........" + "..####.." + "..####..",
    };

    /// <summary>Glyph of every object family; mobs share the face.</summary>
    private static readonly Dictionary<string, int> ObjectGlyphs = new(StringComparer.Ordinal)
    {
        ["spawn"] = 19,
        ["coin"] = 4,
        ["coincircle"] = 22,
        ["coinline"] = 23,
        ["redcoin"] = 4,
        ["bluecoin"] = 4,
        [ProjectNames.BlueCoinTrueKind] = 16,   // diamond: the 5-coin is not the switch coin
        ["star"] = 5,
        ["oneup"] = 18,
        ["heart"] = 9,
        ["starbox"] = 7,
        ["coinbox"] = 7,
        ["shellbox"] = 7,
        ["lifebox"] = 7,
        ["redstar"] = 5,
        [ProjectNames.RedstarSpotKind] = 16,
        [ProjectNames.SecretKind] = 20,
        [ProjectNames.SecretSpotKind] = 21,
        ["shell"] = 10,
        ["blueswitch"] = 13,
        [ProjectNames.SignKind] = 11,
        ["teleporter"] = 12,
        ["flame"] = 8,
        ["blueflame"] = 8,
        ["whomp"] = 16,
        ["giantgoomba"] = 6,
        ["snowman"] = 22,
        ["mri"] = 17,
        ["swoop"] = 19,
        ["bully"] = 10,
        ["pokey"] = 21,
        ["moneybag"] = 4,
        ["skeeter"] = 23,
        ["bigbobomb"] = 6,
        ["whompking"] = 16,
        ["bigboo"] = 6,
        ["bigmri"] = 17,
        ["bigbully"] = 10,
        ["eyerok"] = 17,
        ["bigchillbully"] = 10,
        ["blizzard"] = 6,
        ["chillbully"] = 10,
        ["fireball"] = 8,
        ["crate"] = 7,
        ["stake"] = 21,
        ["tree"] = 18,
        ["redblock"] = 7,
        ["greenblock"] = 7,
        ["blueblock"] = 7,
        [ProjectNames.WarpPipeKind] = 12,
        [ProjectNames.SecretTpKind] = 12,
    };

    private static readonly object Gate = new();
    private static List<IconItem>? _all;
    private static Dictionary<string, IconItem>? _index;
    private static int _catalogSize = -1;

    /// <summary>
    /// Every placeable item: object kinds first, then block targets. An id that
    /// exists in both families appears once, as the object.
    /// </summary>
    public static IReadOnlyList<IconItem> All()
    {
        lock (Gate)
        {
            EnsureBuilt();
            return _all!;
        }
    }

    /// <summary>The item of that id, or null when it is not a placeable item.</summary>
    public static IconItem? For(string id)
    {
        if (string.IsNullOrEmpty(id))
        {
            return null;
        }

        lock (Gate)
        {
            EnsureBuilt();
            return _index!.GetValueOrDefault(id);
        }
    }

    /// <summary>8x8 icon of that item, alpha 255 where the glyph is drawn.</summary>
    public static TextureImage Png(string id, int size = Size)
    {
        IconItem? item = For(id);
        return item is null
            ? Raster((200, 200, 200), size)
            : Draw(item.Glyph, item.Colour, item.Shade, size);
    }

    /// <summary>Flat colour square, used when an item has no icon.</summary>
    private static TextureImage Raster((byte R, byte G, byte B) colour, int size = Size)
    {
        int side = Math.Max(1, size);
        var data = new byte[side * side * 4];
        for (int i = 0; i < data.Length; i += 4)
        {
            data[i] = colour.R;
            data[i + 1] = colour.G;
            data[i + 2] = colour.B;
            data[i + 3] = 255;
        }

        return new TextureImage(side, side, data);
    }

    /// <summary>8x8 mask scaled with nearest neighbour to <paramref name="size"/>.</summary>
    private static TextureImage Draw(
        int glyph, (byte R, byte G, byte B) colour, (byte R, byte G, byte B) shade, int size = Size)
    {
        int side = Math.Max(1, size);
        string mask = Glyphs[Math.Abs(glyph) % Glyphs.Length];
        var data = new byte[side * side * 4];
        for (int y = 0; y < side; y++)
        {
            int row = (y * Size / side) * Size;
            for (int x = 0; x < side; x++)
            {
                char pixel = mask[row + (x * Size / side)];
                int i = ((y * side) + x) * 4;
                if (pixel == '.')
                {
                    continue;                                // transparent
                }

                (byte R, byte G, byte B) value = pixel == '+' ? shade : colour;
                data[i] = value.R;
                data[i + 1] = value.G;
                data[i + 2] = value.B;
                data[i + 3] = 255;
            }
        }

        return new TextureImage(side, side, data);
    }

    private static void EnsureBuilt()
    {
        int catalogSize = BlockCatalog.Catalog.Count;
        if (_all is not null && catalogSize == _catalogSize)
        {
            return;
        }

        _all = Build();
        _index = new Dictionary<string, IconItem>(StringComparer.Ordinal);
        foreach (IconItem item in _all)
        {
            _index[item.Id] = item;
        }

        _catalogSize = catalogSize;
    }

    private static List<IconItem> Build()
    {
        // every placeable kind, not only those the marker legend knows, so no
        // item is left without an icon
        var objects = new List<string>(ProjectNames.ObjectKinds);
        objects.Sort(StringComparer.Ordinal);
        var blocks = new List<string>(BlockCatalog.Catalog.Keys);
        blocks.Sort(StringComparer.Ordinal);

        var items = new List<IconItem>(objects.Count + blocks.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < objects.Count; i++)
        {
            string kind = objects[i];
            ObjectStyle.Style style = ObjectStyle.For(kind);
            // the colour the editor already knows for the item, so a red coin is
            // red and a goomba is brown; two items of one family still differ by
            // their glyph
            (byte R, byte G, byte B) colour = style.Colour;
            int glyph = ObjectGlyphs.TryGetValue(kind, out int fixedGlyph) ? fixedGlyph : 6;
            seen.Add(kind);
            items.Add(new IconItem(kind, IconFamily.Object, style.Label, style.Label, colour,
                glyph, Shade(colour)));
        }

        foreach (string id in blocks)
        {
            if (!seen.Add(id))
            {
                continue;                    // the object icon wins
            }

            string label = BlockCatalog.CatalogLabel(id, "fr");
            // the id alone sets the look: the catalogue order can change freely.
            // Hue, saturation and value each take their own bits, so two blocks
            // seldom land on the same colour.
            uint hash = StableHash(id);
            double hue = (hash & 0x1FFFF) / 131072.0;
            double saturation = ((hash >> 17) & 1) == 0 ? 0.42 : 0.50;
            double value = ((hash >> 18) & 0x3) switch
            {
                0 => 0.68,
                1 => 0.76,
                2 => 0.84,
                _ => 0.92,
            };
            (byte R, byte G, byte B) colour = FromHsv(hue, saturation, value);
            int glyph = BlockGlyphs[(int)((hash >> 20) & 0xFFF) % BlockGlyphs.Length];
            items.Add(new IconItem(id, IconFamily.Block, label, Letter(label), colour,
                glyph, Shade(colour)));
        }

        return items;
    }

    /// <summary>FNV-1a over the characters of the id: the same value everywhere.</summary>
    private static uint StableHash(string id)
    {
        uint hash = 2166136261u;
        foreach (char c in id)
        {
            hash ^= c;
            hash *= 16777619u;
        }

        return hash;
    }

    /// <summary>A darker copy of the colour: close enough to read as one tone.</summary>
    private static (byte R, byte G, byte B) Shade((byte R, byte G, byte B) colour) =>
        ((byte)(colour.R * 0.62), (byte)(colour.G * 0.62), (byte)(colour.B * 0.62));

    private static double Wrap(double value)
    {
        double wrapped = value % 1.0;
        return wrapped < 0 ? wrapped + 1.0 : wrapped;
    }

    private static string Letter(string label)
    {
        foreach (char c in label ?? string.Empty)
        {
            if (char.IsLetterOrDigit(c))
            {
                return char.ToUpperInvariant(c).ToString();
            }
        }

        return "?";
    }

    /// <summary>HSV (0..1) to RGB bytes, integer maths only.</summary>
    private static (byte R, byte G, byte B) FromHsv(double hue, double saturation, double value)
    {
        double h = Wrap(hue) * 6.0;
        int sector = (int)Math.Floor(h) % 6;
        double f = h - Math.Floor(h);
        double p = value * (1.0 - saturation);
        double q = value * (1.0 - (saturation * f));
        double t = value * (1.0 - (saturation * (1.0 - f)));
        (double r, double g, double b) = sector switch
        {
            0 => (value, t, p),
            1 => (q, value, p),
            2 => (p, value, t),
            3 => (p, q, value),
            4 => (t, p, value),
            _ => (value, p, q),
        };

        return (ToByte(r), ToByte(g), ToByte(b));
    }

    private static byte ToByte(double value) =>
        (byte)Math.Clamp((int)Math.Round(value * 255.0, MidpointRounding.AwayFromZero), 0, 255);
}
