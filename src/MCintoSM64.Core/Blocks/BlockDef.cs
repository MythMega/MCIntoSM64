namespace MCintoSM64.Core.Blocks;

/// <summary>Which per-zone colour multiplies a block's grey textures.</summary>
public enum BlockTintGroup
{
    None,
    Leaves,
    GrassBlock,
}

/// <summary>One supported block: textures per face + geometry hints.</summary>
public sealed record BlockDef(
    string Top,
    string Side,
    string Bottom,
    BlockTintGroup TintGroup = BlockTintGroup.None,
    string DefaultShape = "cube",
    string LabelEn = "",
    string LabelFr = "")
{
    /// <summary>
    /// Texture name of one face kind. A wedge's inclined surface uses the top
    /// face (grass and logs must show their top texture on a ramp).
    /// </summary>
    public string Tex(string kind) => kind switch
    {
        "top" => Top,
        "bottom" => Bottom,
        "slope" => Top,
        _ => Side,
    };
}

/// <summary>Loaded textures for one export or preview, keyed by texture name.</summary>
public sealed class TextureSet
{
    public Dictionary<string, Render.TextureImage> Images { get; } = new(StringComparer.Ordinal);

    public Dictionary<string, (byte R, byte G, byte B)> Averages { get; } = new(StringComparer.Ordinal);

    public List<string> Missing { get; } = new();

    public Render.TextureImage? Get(string name) => Images.GetValueOrDefault(name);
}
