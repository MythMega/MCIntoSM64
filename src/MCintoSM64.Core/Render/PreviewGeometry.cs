using MCintoSM64.Core.Mesh;

namespace MCintoSM64.Core.Render;

/// <summary>
/// One polygon of the preview, already rotated and projected to screen pixels
/// (origin top left, y down). <see cref="Tile"/> 0 is the grid tile, 1..n are
/// <see cref="PreviewGeometry.TileNames"/> in first-appearance order.
/// </summary>
public readonly record struct PreviewFace(
    int Tile,
    float Shade,
    double AverageDepth,
    double[] X,
    double[] Y,
    double[] Depth,
    double[] U,
    double[] V)
{
    public int TriangleCount => X.Length < 3 ? 0 : X.Length - 2;
}

/// <summary>
/// Geometry of one preview frame, shared by the OpenGL and the Vulkan path so
/// both draw the same picture. The camera stays on the CPU
/// (<see cref="PreviewProjection"/>), the software renderer uses the same
/// <see cref="FaceUv"/>, so all three renderers agree.
///
/// The vertex layout is ndc(2) depth(1) uv(2) tileOrigin(2) tileSpan(1)
/// shade(1); only the depth range and the y direction differ between the two
/// GPU APIs, and <see cref="BuildVertices"/> handles that with two flags.
/// </summary>
public sealed class PreviewGeometry
{
    /// <summary>Side of one atlas tile in pixels.</summary>
    public const int TileSize = 16;

    /// <summary>Floats per vertex of the GPU layout.</summary>
    public const int FloatsPerVertex = 9;

    private static readonly (byte R, byte G, byte B) GridColour = (70, 78, 92);

    private PreviewGeometry(
        List<PreviewFace> opaque,
        List<PreviewFace> alpha,
        List<string> tileNames,
        int atlasColumns,
        double depthLo,
        double depthHi,
        float alphaFactor)
    {
        Opaque = opaque;
        Alpha = alpha;
        TileNames = tileNames;
        AtlasColumns = atlasColumns;
        DepthLo = depthLo;
        DepthHi = depthHi;
        AlphaFactor = alphaFactor;
    }

    public List<PreviewFace> Opaque { get; }

    public List<PreviewFace> Alpha { get; }

    /// <summary>Texture of atlas tile <c>i + 1</c>.</summary>
    public List<string> TileNames { get; }

    public int AtlasColumns { get; }

    public double DepthLo { get; }

    public double DepthHi { get; }

    public float AlphaFactor { get; }

    public int AtlasSize => Math.Max(1, AtlasColumns) * TileSize;

    public int Triangles
    {
        get
        {
            int count = 0;
            foreach (PreviewFace face in Opaque)
            {
                count += face.TriangleCount;
            }

            foreach (PreviewFace face in Alpha)
            {
                count += face.TriangleCount;
            }

            return count;
        }
    }

    /// <summary>
    /// Build the frame: back-face cull, project, triangulate and lay out the
    /// texture atlas. Also used by the software path through <see cref="FaceUv"/>.
    /// </summary>
    public static PreviewGeometry Build(PreviewScene scene, PreviewProjection projection)
    {
        var tileIndex = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            [""] = 0,   // tile 0 = grid colour
        };
        var tileNames = new List<string>();

        int TileOf(string name)
        {
            if (tileIndex.TryGetValue(name, out int known))
            {
                return known;
            }

            int index = tileNames.Count + 1;
            tileNames.Add(name);
            tileIndex[name] = index;
            return index;
        }

        var opaque = new List<PreviewFace>(projection.Visible.Count);
        var alpha = new List<PreviewFace>();
        double depthLo = double.MaxValue, depthHi = double.MinValue;

        foreach (Face face in projection.Visible)
        {
            Vec3d normal = face.Normal();
            var rotatedNormal = PreviewProjection.Rotate(normal.X, normal.Y, normal.Z, scene.Yaw, scene.Pitch);
            // a cross quad is drawn from both sides, like the cutout material
            if (rotatedNormal.Z >= -1e-6 && face.UvMode != "cross")
            {
                continue;   // back face: the depth buffer cannot help here
            }

            int count = face.Points.Length;
            if (count < 3)
            {
                continue;
            }

            var xs = new double[count];
            var ys = new double[count];
            var depth = new double[count];
            var us = new double[count];
            var vs = new double[count];
            double sum = 0;
            double units = face.UnitsPerBlock;
            for (int i = 0; i < count; i++)
            {
                Vec3i point = face.Points[i];
                var rotated = PreviewProjection.Rotate(
                    (point.X / units) - projection.CentreX,
                    (point.Y / units) - projection.CentreY,
                    (point.Z / units) - projection.CentreZ,
                    scene.Yaw,
                    scene.Pitch);
                xs[i] = projection.Ox + (rotated.X * projection.Scale);
                ys[i] = projection.Oy - (rotated.Y * projection.Scale);
                depth[i] = rotated.Z;
                sum += rotated.Z;
                depthLo = Math.Min(depthLo, rotated.Z);
                depthHi = Math.Max(depthHi, rotated.Z);
                (double u, double v) = FaceUv(face, point.X, point.Y, point.Z);
                us[i] = u;
                vs[i] = v;
            }

            var item = new PreviewFace(TileOf(face.Tex), face.Shade / 255f, sum / count, xs, ys, depth, us, vs);
            if (face.Layer == "alpha")
            {
                alpha.Add(item);
            }
            else
            {
                opaque.Add(item);
            }
        }

        var grid = new List<PreviewFace>(8);
        if (scene.ShowGrid)
        {
            var outline = projection.GridOutline(scene);
            if (outline.Count == 4)
            {
                var bottom = PreviewProjection.Rotate(
                    0, projection.BottomY - projection.CentreY, 0, scene.Yaw, scene.Pitch);
                depthLo = Math.Min(depthLo, bottom.Z);
                depthHi = Math.Max(depthHi, bottom.Z);
                for (int i = 0; i < 4; i++)
                {
                    AddGridQuad(grid, outline[i], outline[(i + 1) % 4], bottom.Z);
                }
            }
        }

        if (grid.Count > 0)
        {
            grid.AddRange(opaque);
            opaque = grid;
        }

        // Blended faces go back to front, so the blend order matches the
        // painter order of the software renderer.
        alpha.Sort(static (a, b) => b.AverageDepth.CompareTo(a.AverageDepth));

        if (opaque.Count == 0 && alpha.Count == 0)
        {
            depthLo = 0;
            depthHi = 1;
        }

        int columns = Math.Max(2, (int)Math.Ceiling(Math.Sqrt(tileNames.Count + 1)));
        return new PreviewGeometry(opaque, alpha, tileNames, columns, depthLo, depthHi,
            (float)scene.AlphaFactor);
    }

    private static void AddGridQuad(List<PreviewFace> target, (double X, double Y) a, (double X, double Y) b, double depth)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y;
        double length = Math.Sqrt((dx * dx) + (dy * dy));
        if (length < 1e-6)
        {
            return;
        }

        double nx = -dy / length * 0.75, ny = dx / length * 0.75;
        (double X, double Y)[] points =
        {
            (a.X + nx, a.Y + ny), (a.X - nx, a.Y - ny),
            (b.X - nx, b.Y - ny), (b.X + nx, b.Y + ny),
        };
        foreach (int[] triangle in new[] { new[] { 0, 1, 2 }, new[] { 0, 2, 3 } })
        {
            var xs = new double[3];
            var ys = new double[3];
            var depths = new double[3];
            for (int i = 0; i < 3; i++)
            {
                xs[i] = points[triangle[i]].X;
                ys[i] = points[triangle[i]].Y;
                depths[i] = depth;
            }

            // tile 0, uv 0: the shader samples texel (0,0), the grid grey
            target.Add(new PreviewFace(0, 1f, depth, xs, ys, depths, new double[3], new double[3]));
        }
    }

    /// <summary>
    /// Vertex buffer of the GPU layout. <paramref name="flipY"/> is true for
    /// OpenGL (ndc y points up), <paramref name="zeroToOne"/> is true for
    /// Vulkan (clip depth 0 = near, 1 = far; OpenGL uses -1..1).
    /// </summary>
    public float[] BuildVertices(
        IReadOnlyList<PreviewFace> faces, int width, int height, bool flipY, bool zeroToOne)
    {
        int vertices = 0;
        foreach (PreviewFace face in faces)
        {
            vertices += face.TriangleCount * 3;
        }

        var data = new float[vertices * FloatsPerVertex];
        if (vertices == 0)
        {
            return data;
        }

        double span = Math.Max(1e-6, DepthHi - DepthLo);
        double scaleX = 2.0 / Math.Max(1, width);
        double scaleY = 2.0 / Math.Max(1, height);
        int columns = Math.Max(1, AtlasColumns);
        float tileSpan = 1f / columns;
        int at = 0;

        void Append(PreviewFace face, int index, float originX, float originY)
        {
            double y = (face.Y[index] * scaleY) - 1.0;
            double depth = (face.Depth[index] - DepthLo) / span;
            data[at++] = (float)((face.X[index] * scaleX) - 1.0);
            data[at++] = (float)(flipY ? -y : y);
            data[at++] = (float)(zeroToOne ? depth : (depth * 2.0) - 1.0);
            data[at++] = (float)face.U[index];
            data[at++] = (float)face.V[index];
            data[at++] = originX;
            data[at++] = originY;
            data[at++] = tileSpan;
            data[at++] = face.Shade;
        }

        foreach (PreviewFace face in faces)
        {
            float originX = (face.Tile % columns) * tileSpan;
            float originY = (face.Tile / columns) * tileSpan;
            for (int i = 1; i < face.X.Length - 1; i++)
            {
                Append(face, 0, originX, originY);
                Append(face, i, originX, originY);
                Append(face, i + 1, originX, originY);
            }
        }

        return data;
    }

    /// <summary>RGBA8 atlas pixels (top row first) for the two GPU paths.</summary>
    public byte[] BuildAtlas(PreviewScene scene)
    {
        int columns = Math.Max(1, AtlasColumns);
        int size = AtlasSize;
        var atlas = new byte[size * size * 4];
        FillTile(atlas, columns, 0, GridColour);

        bool textured = scene.TexturesEnabled && scene.Textures.Count > 0;
        for (int i = 0; i < TileNames.Count; i++)
        {
            string name = TileNames[i];
            if (textured && scene.Textures.TryGetValue(name, out TextureImage? image))
            {
                BlitTile(atlas, columns, i + 1, image);
                continue;
            }

            (byte R, byte G, byte B) colour = scene.Averages.TryGetValue(name, out var average)
                ? average
                : ((byte)170, (byte)170, (byte)170);
            FillTile(atlas, columns, i + 1, colour);
        }

        return atlas;
    }

    private static void FillTile(byte[] atlas, int columns, int index, (byte R, byte G, byte B) colour)
    {
        int col = index % columns;
        int row = index / columns;
        for (int y = 0; y < TileSize; y++)
        {
            for (int x = 0; x < TileSize; x++)
            {
                int offset = ((((row * TileSize) + y) * columns * TileSize) + (col * TileSize) + x) * 4;
                atlas[offset] = colour.R;
                atlas[offset + 1] = colour.G;
                atlas[offset + 2] = colour.B;
                atlas[offset + 3] = 255;
            }
        }
    }

    private static void BlitTile(byte[] atlas, int columns, int index, TextureImage texture)
    {
        int col = index % columns;
        int row = index / columns;
        for (int y = 0; y < TileSize; y++)
        {
            int sy = texture.Height == TileSize ? y : (y * texture.Height) / TileSize;
            for (int x = 0; x < TileSize; x++)
            {
                int sx = texture.Width == TileSize ? x : (x * texture.Width) / TileSize;
                int source = ((sy * texture.Width) + sx) * 4;
                int destination = ((((row * TileSize) + y) * columns * TileSize) + (col * TileSize) + x) * 4;
                atlas[destination] = texture.Rgba[source];
                atlas[destination + 1] = texture.Rgba[source + 1];
                atlas[destination + 2] = texture.Rgba[source + 2];
                atlas[destination + 3] = texture.Rgba[source + 3];
            }
        }
    }

    /// <summary>Texture coordinates of a point, as <c>preview.face_uv</c> does.</summary>
    public static (double U, double V) FaceUv(Face face, double x, double y, double z)
    {
        if (face.UvMode == "cross")
        {
            // the upright texture covers the whole quad: U along its width,
            // V from the top of the image (high y) to the bottom
            double z0 = double.MaxValue, z1 = double.MinValue;
            double y0 = double.MaxValue, y1 = double.MinValue;
            foreach (Vec3i p in face.Points)
            {
                z0 = Math.Min(z0, p.Z);
                z1 = Math.Max(z1, p.Z);
                y0 = Math.Min(y0, p.Y);
                y1 = Math.Max(y1, p.Y);
            }

            double dz = Math.Max(1e-9, z1 - z0), dy = Math.Max(1e-9, y1 - y0);
            return ((z - z0) / dz * TileSize, (y1 - y) / dy * TileSize);
        }

        if (face.UvMode == "slope")
        {
            // one texture stretched over the whole face, like the exporter
            Vec3d n = face.Normal();
            bool horizontal = face.Points.All(p => p.Y == face.Points[0].Y);
            bool alongZ = Math.Abs(n.X) >= Math.Abs(n.Z);
            double u0 = double.MaxValue, u1 = double.MinValue;
            double v0 = double.MaxValue, v1 = double.MinValue;
            foreach (Vec3i p in face.Points)
            {
                double pu = horizontal ? p.X : (alongZ ? p.Z : p.X);
                double pv = horizontal ? p.Z : -p.Y;
                u0 = Math.Min(u0, pu);
                u1 = Math.Max(u1, pu);
                v0 = Math.Min(v0, pv);
                v1 = Math.Max(v1, pv);
            }

            double du = Math.Max(1e-9, u1 - u0), dv = Math.Max(1e-9, v1 - v0);
            double u = horizontal ? x : (alongZ ? z : x);
            double v = horizontal ? z : -y;
            return ((u - u0) / du * TileSize, (v - v0) / dv * TileSize);
        }

        if (face.UvMode == "path_side")
        {
            // Dirt path side: same planar projection as a normal side, but the
            // top row of dirt_path_side.png is transparent, so the 15/16-block
            // height maps to rows 1..16 instead of 0..15.
            Vec3d n = face.Normal();
            bool alongZ = Math.Abs(n.X) >= Math.Abs(n.Z);
            double u0 = double.MaxValue, u1 = double.MinValue;
            double y0 = double.MaxValue, y1 = double.MinValue;
            foreach (Vec3i p in face.Points)
            {
                double pu = alongZ ? p.Z : p.X;
                u0 = Math.Min(u0, pu);
                u1 = Math.Max(u1, pu);
                y0 = Math.Min(y0, p.Y);
                y1 = Math.Max(y1, p.Y);
            }

            double dy = Math.Max(1e-9, y1 - y0);
            double sidePerUnit = TileSize / (double)face.UnitsPerBlock;
            double u = alongZ ? z : x;
            // U repeats once per block across a merged side; V still maps the
            // 15/16-block height to rows 1..16.
            return ((u - u0) * sidePerUnit,
                    1.0 + (((y1 - y) / dy) * (TileSize - 1)));
        }

        double perUnit = TileSize / (double)face.UnitsPerBlock;
        if (face.Axis == 1)
        {
            return (x * perUnit, z * perUnit);
        }

        if (face.Axis == 0)
        {
            return (z * perUnit, -y * perUnit);
        }

        return (x * perUnit, -y * perUnit);
    }
}
