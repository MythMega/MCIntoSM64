namespace MCintoSM64.Core.Models;

public sealed class StructureException : Exception
{
    public StructureException(string message) : base(message)
    {
    }
}

/// <summary>
/// One sm64 object of a schematic: a <c>minecraft:marker</c> whose tags carry
/// an object kind (the <c>sm64</c> tag is optional). Coordinates are the
/// schematic's own block coordinates (the marker's <c>Pos</c>).
/// </summary>
public sealed record StructureMarker(string Kind, double X, double Y, double Z);

/// <summary>
/// A normalised Minecraft structure: a flat voxel grid of palette indices
/// (-1 = air), the palette, the size in blocks and the source origin.
/// Same contract as <c>sm64editor.structures.Structure</c>.
/// </summary>
public sealed class Structure
{
    private IReadOnlyDictionary<string, int>? _counts;

    public Structure(
        (int X, int Y, int Z) size,
        IReadOnlyList<BlockState> palette,
        int[] grid,
        (int X, int Y, int Z) origin = default,
        string sourceFormat = "",
        string path = "",
        IReadOnlyList<StructureMarker>? markers = null)
    {
        Size = size;
        Palette = palette;
        Grid = grid;
        Origin = origin;
        SourceFormat = sourceFormat;
        Path = path;
        Markers = markers ?? Array.Empty<StructureMarker>();
    }

    /// <summary>Size in blocks, X/Y/Z.</summary>
    public (int X, int Y, int Z) Size { get; }

    public IReadOnlyList<BlockState> Palette { get; }

    /// <summary>Flat grid, index = (y * sz + z) * sx + x, -1 = air.</summary>
    public int[] Grid { get; }

    public (int X, int Y, int Z) Origin { get; }

    public string SourceFormat { get; }

    public string Path { get; }

    /// <summary>SM64 objects placed by schematic entities, in file order.</summary>
    public IReadOnlyList<StructureMarker> Markers { get; }

    public int Index(int x, int y, int z) => (y * Size.Z + z) * Size.X + x;

    public BlockState? At(int x, int y, int z)
    {
        if (x < 0 || y < 0 || z < 0 || x >= Size.X || y >= Size.Y || z >= Size.Z)
        {
            return null;
        }

        int index = Grid[Index(x, y, z)];
        return index < 0 ? null : Palette[index];
    }

    public bool IsSolid(int x, int y, int z)
    {
        BlockState? state = At(x, y, z);
        return state is not null && !state.IsAir;
    }

    public int CellCount
    {
        get
        {
            int count = 0;
            foreach (int value in Grid)
            {
                if (value >= 0)
                {
                    count++;
                }
            }

            return count;
        }
    }

    /// <summary>Placed blocks per state name, biggest first.</summary>
    public IReadOnlyDictionary<string, int> Counts()
    {
        if (_counts is not null)
        {
            return _counts;
        }

        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (int value in Grid)
        {
            if (value < 0)
            {
                continue;
            }

            string name = Palette[value].Name;
            counts[name] = counts.TryGetValue(name, out int current) ? current + 1 : 1;
        }

        _counts = counts.OrderByDescending(kv => kv.Value).ToDictionary(kv => kv.Key, kv => kv.Value);
        return _counts;
    }
}
