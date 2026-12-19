namespace MCintoSM64.Core.Mesh;

public readonly record struct Vec3i(int X, int Y, int Z)
{
    public static Vec3i operator +(Vec3i a, Vec3i b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);

    public static Vec3i operator -(Vec3i a, Vec3i b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);

    public Vec3i WithY(int y) => new(X, y, Z);
}

public readonly record struct Vec3d(double X, double Y, double Z);

/// <summary>One voxel with the shape the exporter must build.</summary>
public sealed record Cell(
    string Block,
    string Shape = "cube",
    string Facing = "north",
    bool Inverted = false,
    string Surface = "",
    string Texture = "",
    bool Waterlogged = false)
{
    public bool IsFull => Shape == "cube";
}

/// <summary>
/// One polygon of the mesh. Coordinates are lattice units (2 per block) by
/// default; dirt_path and water faces use 16 units per block (1/16 block
/// precision) and say so with <see cref="UnitsPerBlock"/>.
/// Mirrors <c>sm64editor.geometry.Face</c>.
/// </summary>
public sealed class Face
{
    /// <summary>Fine units per block for dirt_path and water faces (1/16 block).</summary>
    public const int FineUnits = 16;

    public required Vec3i[] Points { get; init; }

    /// <summary>Coordinate units of <see cref="Points"/> per block (2 by default).</summary>
    public int UnitsPerBlock { get; init; } = 2;

    public string Tex { get; init; } = "none";

    public int Shade { get; init; }

    public string Layer { get; init; } = "opaque";

    public int Axis { get; init; } = -1;

    public int Sign { get; init; }

    public int Plane { get; init; }

    public int U0 { get; init; }

    public int U1 { get; init; }

    public int V0 { get; init; }

    public int V1 { get; init; }

    public string Surface { get; init; } = "";

    /// <summary>Empty for a normal face, <c>slope</c> for a wedge incline, <c>sky</c> for a sky tile.</summary>
    public string UvMode { get; init; } = "";

    public int TexSize { get; init; }

    public bool NoCollision { get; init; }

    /// <summary>Points are already engine units relative to the level centre, not lattice.</summary>
    public bool Units { get; init; }

    public bool Mergeable => Axis >= 0;

    public Vec3d Normal()
    {
        Vec3i a = Points[0];
        Vec3i b = Points[1];
        Vec3i c = Points[2];
        double ux = b.X - a.X, uy = b.Y - a.Y, uz = b.Z - a.Z;
        double vx = c.X - a.X, vy = c.Y - a.Y, vz = c.Z - a.Z;
        return new Vec3d(uy * vz - uz * vy, uz * vx - ux * vz, ux * vy - uy * vx);
    }

    public IEnumerable<(int A, int B, int C)> TriangulateIndices()
    {
        for (int i = 1; i < Points.Length - 1; i++)
        {
            yield return (0, i, i + 1);
        }
    }
}

public sealed class Chunk
{
    public Chunk(string name, Vec3d anchor, List<Face> faces, int cells = 0)
    {
        Name = name;
        Anchor = anchor;
        Faces = faces;
        Cells = cells;
    }

    public string Name { get; }

    public Vec3d Anchor { get; }

    public List<Face> Faces { get; }

    public int Cells { get; }
}

public sealed class MeshStats
{
    public int Faces { get; init; }

    public int Tris { get; init; }

    public int Verts { get; init; }

    public int Textures { get; init; }

    public int AlphaFaces { get; init; }

    public int Merged { get; init; }

    public int Cells { get; set; }

    public long BytesEstimate => (long)Verts * 16 + (long)Tris * 8;
}
