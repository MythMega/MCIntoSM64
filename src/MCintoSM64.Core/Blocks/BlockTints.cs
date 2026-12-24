using System.Globalization;

namespace MCintoSM64.Core.Blocks;

/// <summary>One RGB colour multiplied into grey block textures.</summary>
public readonly record struct BlockTint(byte R, byte G, byte B)
{
    public static BlockTint From((byte R, byte G, byte B) colour) => new(colour.R, colour.G, colour.B);

    /// <summary>Hex text <c>#RRGGBB</c>, for cache keys and project files.</summary>
    public string Hex => $"#{R:X2}{G:X2}{B:X2}";

    public static bool TryParseHex(string? text, out BlockTint tint)
    {
        tint = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        string value = text.Trim();
        if (value.StartsWith('#'))
        {
            value = value[1..];
        }

        if (value.Length != 6
            || !byte.TryParse(value.AsSpan(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte r)
            || !byte.TryParse(value.AsSpan(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte g)
            || !byte.TryParse(value.AsSpan(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte b))
        {
            return false;
        }

        tint = new BlockTint(r, g, b);
        return true;
    }

    public override string ToString() => Hex;
}

/// <summary>
/// The four multiplicand colours of a section: grey leaves, grey grass plants
/// (<c>short_grass</c>, <c>tall_grass</c>), <c>grass_block</c> and water
/// (<c>water_still</c>, <c>water_flow</c>). The defaults are the historical
/// baked tints, so a project without settings keeps its exact colours. Water
/// keeps its alpha: only R, G and B are multiplied.
/// </summary>
public sealed record BlockTints(BlockTint Leaves, BlockTint Grass, BlockTint GrassBlock, BlockTint Water)
{
    private static readonly BlockTint DefaultWater = BlockTint.From(BlockCatalog.WaterTint);

    public BlockTints(BlockTint leaves, BlockTint grass, BlockTint grassBlock)
        : this(leaves, grass, grassBlock, DefaultWater)
    {
    }

    public static BlockTints Default { get; } = new(
        BlockTint.From(BlockCatalog.LeavesTint),
        BlockTint.From(BlockCatalog.LeavesTint),
        BlockTint.From(BlockCatalog.GrassTint),
        DefaultWater);

    /// <summary>Stable text key for tinted texture caches.</summary>
    public string Key => $"{Leaves.Hex}|{Grass.Hex}|{GrassBlock.Hex}|{Water.Hex}";

    /// <summary>Build a setting from optional hex strings; missing or bad values keep the default.</summary>
    public static BlockTints Parse(string? leaves, string? grass, string? grassBlock, string? water = null)
    {
        BlockTints defaults = Default;
        return new BlockTints(
            BlockTint.TryParseHex(leaves, out BlockTint l) ? l : defaults.Leaves,
            BlockTint.TryParseHex(grass, out BlockTint g) ? g : defaults.Grass,
            BlockTint.TryParseHex(grassBlock, out BlockTint b) ? b : defaults.GrassBlock,
            BlockTint.TryParseHex(water, out BlockTint w) ? w : defaults.Water);
    }
}
