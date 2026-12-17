using PocaGpu.Core.Blocks;

namespace PocaGpu.Core.Mesh;

/// <summary>
/// Voxel -> polygon mesher with sub-block shapes, a direct port of
/// <c>sm64editor.geometry</c>.
///
/// Coordinates use a half-block lattice (2 units per block) so slabs, stair
/// steps and wedges land on integers.  Polygons are oriented outward by
/// testing them against the centre of *their own* primitive, which removes the
/// classic bug where a slab's top face is wound inward.
///
/// Culling only removes a face when the neighbour is a full cube, so mixed
/// shapes never punch holes in each other.  A dense pre-cull pass computes the
/// six neighbour masks before any polygon is built: on a 276k-cell zone only
/// about 1% of the candidate faces survive, so this is the decisive speed-up
/// of the port.
/// </summary>
public static class Mesher
{
    /// <summary>Lattice units per block.</summary>
    public const int Lattice = 2;

    public const int ShadeTop = 255;
    public const int ShadeBottom = 132;
    public const int ShadeX = 205;
    public const int ShadeZ = 176;

    /// <summary>Quad order of <c>Box</c> and bit order of a cube face mask.</summary>
    public const int CubeFaceBits = 6;

    public const int AllFaces = (1 << CubeFaceBits) - 1;

    /// <summary>Fine units of a dirt_path block height (15/16 block).</summary>
    public const int PathHeightUnits = 15;

    private static readonly IReadOnlySet<string> NoAlpha = new HashSet<string>(StringComparer.Ordinal);

    private static readonly IReadOnlyDictionary<string, (int Fx, int Fz)> FacingDirections =
        new Dictionary<string, (int, int)>(StringComparer.Ordinal)
        {
            ["north"] = (0, -1),
            ["south"] = (0, 1),
            ["east"] = (1, 0),
            ["west"] = (-1, 0),
        };

    /// <summary>
    /// One polygon of a cell. <paramref name="NoCollision"/> marks a visual
    /// face that never enters the collision list (stairslope stairs);
    /// <paramref name="CollisionOnly"/> marks an invisible face that only feeds
    /// the collision list (stairslope wedge).
    /// </summary>
    private readonly record struct Poly(
        Vec3i[] Points, string Kind, bool NoCollision = false, bool CollisionOnly = false);

    private readonly record struct Rect(int Axis, int Sign, int Plane, int U0, int U1, int V0, int V1);

    private sealed record VisibleCell(
        int X,
        int Y,
        int Z,
        Cell Cell,
        List<Poly> Polys,
        bool CheckHidden);

    /// <summary>Voxel map -> face soup (merged where the faces are coplanar).</summary>
    public static List<Face> BuildFaces(
        IReadOnlyDictionary<(int X, int Y, int Z), Cell> cells,
        bool cull = true,
        bool merge = true,
        IReadOnlySet<string>? alphaBlocks = null,
        int mergeSpan = 4096,
        bool splitLayers = false)
    {
        IReadOnlySet<string> alphaSet = alphaBlocks ?? NoAlpha;
        var faces = new List<Face>();
        var buckets = new Dictionary<BucketKey, List<(int U, int V)>>();

        foreach (VisibleCell entry in VisibleCells(cells, cull, alphaSet))
        {
            Cell cell = entry.Cell;
            bool hiddenCell = cell.Block == "none";
            bool crossCell = cell.Shape == "cross";
            string block = BlockCatalog.Catalog.ContainsKey(cell.Block) ? cell.Block : "stone";
            BlockDef definition = BlockCatalog.Catalog[block];
            bool transparentCell = alphaSet.Contains(block);
            bool slabCell = IsSlabShape(cell.Shape);
            // "hidden" faces are not written to the model but still feed the
            // collision list, so an invisible block remains solid.
            // A cross plant is always in the alpha layer, even when the
            // project's alpha option is off: its texture has transparent pixels.
            string surface = cell.Surface;

            foreach (Poly poly in entry.Polys)
            {
                bool collisionOnly = poly.CollisionOnly;
                string layer = hiddenCell || collisionOnly ? "hidden"
                    : (crossCell || transparentCell ? "alpha" : "opaque");
                Vec3i[] pts = poly.Points;
                if (entry.CheckHidden)
                {
                    if (transparentCell)
                    {
                        // A transparent cell can hide its face against any full cube:
                        // the opaque neighbour keeps its own face at the contact.
                        if (IsHidden(pts, cells, NoAlpha))
                        {
                            continue;
                        }
                    }
                    else if (IsHidden(pts, cells, alphaSet))
                    {
                        continue;
                    }
                }

                Rect? rect = AsRect(pts);
                // Two slabs of the same half share their side face (and a top
                // slab over a bottom slab share the horizontal contact). The
                // shared face is internal to the union, so it is dropped; an
                // opaque slab keeps its face where the neighbour is transparent,
                // like a full cube. This turns a slab floor into its outer shell.
                if (entry.CheckHidden && slabCell && rect is Rect slabRect
                    && IsSharedSlabFace(cell.Shape, slabRect, entry.X, entry.Y, entry.Z, cells,
                        transparentCell, alphaSet))
                {
                    continue;
                }

                // a slope shows one texture on all its faces: the slope (top)
                // texture, so grass or logs do not alternate top and side
                string tex = hiddenCell || collisionOnly ? "none"
                    : !string.IsNullOrEmpty(cell.Texture) ? cell.Texture
                    : definition.Tex(cell.Shape == "slope" ? "slope" : poly.Kind);
                if (merge && rect is not null)
                {
                    Rect r = rect.Value;
                    int shade = ShadeFor(r.Axis, r.Sign);
                    // A vertical side quad can span several block rows.  Preview
                    // clipping needs one row per quad, otherwise removing the
                    // bottom still leaves a full-height wall around the hole.
                    int splitY = splitLayers && r.Axis != 1 ? entry.Y : -1;
                    // A slab side shows half a texture height. Keep its vertical
                    // phase and span in the bucket so it never fuses with a full
                    // cube side or with the opposite slab half in the next cell:
                    // that union would stretch the texture and change the UVs.
                    int sidePhase = 0;
                    int sideSpan = 0;
                    if (slabCell && r.Axis != 1)
                    {
                        int vStart = r.Axis == 0 ? r.U0 : r.V0;
                        int vEnd = r.Axis == 0 ? r.U1 : r.V1;
                        sidePhase = ((vStart % Lattice) + Lattice) % Lattice;
                        sideSpan = vEnd - vStart;
                    }

                    var key = new BucketKey(
                        r.Axis, r.Sign, r.Plane, tex, shade, layer, surface, splitY,
                        poly.NoCollision, sidePhase, sideSpan);
                    if (!buckets.TryGetValue(key, out List<(int U, int V)>? squares))
                    {
                        squares = new List<(int, int)>();
                        buckets[key] = squares;
                    }

                    for (int u = r.U0; u < r.U1; u++)
                    {
                        for (int v = r.V0; v < r.V1; v++)
                        {
                            squares.Add((u, v));
                        }
                    }
                }
                else
                {
                    faces.Add(new Face
                    {
                        Points = pts,
                        Tex = tex,
                        Shade = poly.Kind == "cross" ? ShadeTop : ShadeFromNormal(PolyNormal(pts)),
                        Layer = layer,
                        Surface = surface,
                        // a slope block stretches its texture over every
                        // non-merged face (ramp and both side triangles); a
                        // cross quad stretches its upright texture over the quad
                        UvMode = cell.Shape == "slope" ? "slope" : crossCell ? "cross" : "",
                        NoCollision = poly.NoCollision || crossCell,
                    });
                }
            }
        }

        foreach (var bucket in buckets)
        {
            BucketKey key = bucket.Key;
            foreach ((int u0, int v0, int u1, int v1) in MergeRects(bucket.Value, mergeSpan))
            {
                faces.Add(new Face
                {
                    Points = RectPoints(key.Axis, key.Sign, key.Plane, u0, u1, v0, v1),
                    Tex = key.Tex,
                    Shade = key.Shade,
                    Layer = key.Layer,
                    Axis = key.Axis,
                    Sign = key.Sign,
                    Plane = key.Plane,
                    U0 = u0,
                    U1 = u1,
                    V0 = v0,
                    V1 = v1,
                    Surface = key.Surface,
                    NoCollision = key.NoCollision,
                });
            }
        }

        return SortFaces(faces);
    }

    /// <summary>
    /// Dirt path faces at 1/16 block precision: the block is 15/16 high, with
    /// its side faces using the path_side UV that skips the transparent first
    /// row of dirt_path_side.png. Path cells are kept out of <see cref="BuildFaces"/>,
    /// which works in the 2-unit lattice; <paramref name="solidCells"/> still
    /// contains every solid cell for neighbour culling.
    /// Coplanar faces of neighbouring path cells are merged into rectangles,
    /// and the shared side between two path cells is culled so it is not
    /// emitted twice. <paramref name="mergeSpan"/> uses the same lattice-unit
    /// maximum as <see cref="BuildFaces"/>.
    /// </summary>
    public static List<Face> BuildPathFaces(
        IReadOnlyDictionary<(int X, int Y, int Z), Cell> pathCells,
        IReadOnlyDictionary<(int X, int Y, int Z), Cell> solidCells,
        bool cull = true,
        IReadOnlySet<string>? alphaBlocks = null,
        bool merge = true,
        int mergeSpan = 4096)
    {
        IReadOnlySet<string> alphaSet = alphaBlocks ?? NoAlpha;
        var faces = new List<Face>();
        var buckets = new Dictionary<PathBucketKey, List<(int U, int V)>>();
        const int U = Face.FineUnits;
        int maxSpanBlocks = Math.Max(1, mergeSpan / Lattice);
        foreach (var entry in pathCells)
        {
            (int x, int y, int z) = entry.Key;
            Cell cell = entry.Value;
            bool hiddenCell = cell.Block == "none";
            string block = BlockCatalog.Catalog.ContainsKey(cell.Block) ? cell.Block : "stone";
            BlockDef definition = BlockCatalog.Catalog[block];
            bool transparentCell = alphaSet.Contains(block);
            foreach (Poly poly in Box(0, 0, 0, U, PathHeightUnits, U, AllFaces))
            {
                var pts = new Vec3i[poly.Points.Length];
                for (int i = 0; i < pts.Length; i++)
                {
                    Vec3i p = poly.Points[i];
                    pts[i] = new Vec3i(p.X + (x * U), p.Y + (y * U), p.Z + (z * U));
                }

                Rect? maybe = AsRect(pts);
                if (maybe is null)
                {
                    continue;
                }

                Rect r = maybe.Value;
                // The top face sits 1/16 below the block boundary; it stays
                // visible there (like the other partial shapes). Bottom and
                // sides hidden behind a full-cube neighbour, or behind another
                // path cell (the two boxes share that whole side), are culled.
                if (cull && poly.Kind != "top")
                {
                    int nx = x, ny = y, nz = z;
                    if (r.Axis == 0)
                    {
                        nx += r.Sign;
                    }
                    else if (r.Axis == 1)
                    {
                        ny += r.Sign;
                    }
                    else
                    {
                        nz += r.Sign;
                    }

                    if (solidCells.TryGetValue((nx, ny, nz), out Cell? neighbour)
                        && (transparentCell || !alphaSet.Contains(neighbour.Block))
                        && (neighbour.IsFull
                            || (poly.Kind == "side" && neighbour.Shape == "path")))
                    {
                        continue;
                    }
                }

                string tex = hiddenCell ? "none"
                    : !string.IsNullOrEmpty(cell.Texture) ? cell.Texture
                    : definition.Tex(poly.Kind);
                string layer = hiddenCell ? "hidden" : transparentCell ? "alpha" : "opaque";
                int shade = ShadeFor(r.Axis, r.Sign);
                // Only dirt_path_side has the transparent first row to skip;
                // another block forced to the path shape keeps normal UVs.
                string uvMode = poly.Kind == "side" && tex == "dirt_path_side" ? "path_side" : "";
                // Path faces are block-aligned except the 15/16 high sides:
                // the horizontal axes merge in block cells, and the partial
                // vertical interval stays fixed in the bucket key so a 1/16
                // gap between stacked path cells never gets filled.
                bool canMerge = merge
                    && ((r.Axis == 1 && r.U1 - r.U0 == U && r.V1 - r.V0 == U
                         && r.U0 % U == 0 && r.V0 % U == 0)
                        || (r.Axis == 0 && r.U1 - r.U0 == PathHeightUnits && r.V1 - r.V0 == U
                            && r.V0 % U == 0 && r.V1 % U == 0)
                        || (r.Axis == 2 && r.U1 - r.U0 == U && r.V1 - r.V0 == PathHeightUnits
                            && r.U0 % U == 0 && r.U1 % U == 0));
                if (canMerge)
                {
                    int fixed0 = 0, fixed1 = 0;
                    int cellU, cellV;
                    if (r.Axis == 1)
                    {
                        cellU = r.U0 / U;
                        cellV = r.V0 / U;
                    }
                    else if (r.Axis == 0)
                    {
                        fixed0 = r.U0;
                        fixed1 = r.U1;
                        cellU = 0;
                        cellV = r.V0 / U;
                    }
                    else
                    {
                        fixed0 = r.V0;
                        fixed1 = r.V1;
                        cellU = r.U0 / U;
                        cellV = 0;
                    }

                    var key = new PathBucketKey(
                        r.Axis, r.Sign, r.Plane, tex, shade, layer, cell.Surface, uvMode,
                        fixed0, fixed1);
                    if (!buckets.TryGetValue(key, out List<(int U, int V)>? cells))
                    {
                        cells = new List<(int, int)>();
                        buckets[key] = cells;
                    }

                    cells.Add((cellU, cellV));
                }
                else
                {
                    faces.Add(new Face
                    {
                        Points = pts,
                        Tex = tex,
                        Shade = shade,
                        Layer = layer,
                        Axis = r.Axis,
                        Sign = r.Sign,
                        Plane = r.Plane,
                        U0 = r.U0,
                        U1 = r.U1,
                        V0 = r.V0,
                        V1 = r.V1,
                        Surface = cell.Surface,
                        UvMode = uvMode,
                        UnitsPerBlock = U,
                    });
                }
            }
        }

        foreach (var bucket in buckets)
        {
            PathBucketKey key = bucket.Key;
            foreach ((int bu0, int bv0, int bu1, int bv1) in MergeRects(bucket.Value, maxSpanBlocks))
            {
                int u0, u1, v0, v1;
                if (key.Axis == 0)
                {
                    u0 = key.Fixed0;
                    u1 = key.Fixed1;
                    v0 = bv0 * U;
                    v1 = bv1 * U;
                }
                else if (key.Axis == 2)
                {
                    u0 = bu0 * U;
                    u1 = bu1 * U;
                    v0 = key.Fixed0;
                    v1 = key.Fixed1;
                }
                else
                {
                    u0 = bu0 * U;
                    u1 = bu1 * U;
                    v0 = bv0 * U;
                    v1 = bv1 * U;
                }

                faces.Add(new Face
                {
                    Points = RectPoints(key.Axis, key.Sign, key.Plane, u0, u1, v0, v1),
                    Tex = key.Tex,
                    Shade = key.Shade,
                    Layer = key.Layer,
                    Axis = key.Axis,
                    Sign = key.Sign,
                    Plane = key.Plane,
                    U0 = u0,
                    U1 = u1,
                    V0 = v0,
                    V1 = v1,
                    Surface = key.Surface,
                    UvMode = key.UvMode,
                    UnitsPerBlock = U,
                });
            }
        }

        return SortFaces(faces);
    }

    public static MeshStats Stats(IEnumerable<Face> faces)
    {
        var list = faces as IList<Face> ?? faces.ToList();
        int tris = 0;
        int alpha = 0;
        int merged = 0;
        int verts = 0;
        var textures = new HashSet<string>(StringComparer.Ordinal);
        foreach (Face face in list)
        {
            tris += face.Points.Length - 2;
            verts += 4;
            if (face.Layer == "alpha")
            {
                alpha++;
            }

            if (face.Mergeable)
            {
                merged++;
            }

            textures.Add(face.Tex);
        }

        return new MeshStats
        {
            Faces = list.Count,
            Tris = tris,
            Verts = verts,
            Textures = textures.Count,
            AlphaFaces = alpha,
            Merged = merged,
        };
    }

    // -----------------------------------------------------------------------
    // visible cells / pre-cull
    // -----------------------------------------------------------------------

    /// <summary>
    /// With culling on, a cell fully covered by its neighbours is skipped
    /// before any polygon is built, and a cube only builds the faces that
    /// survived the pre-cull.  Sub-block shapes still build every face and go
    /// through <c>IsHidden</c>, which knows their real silhouette.
    /// </summary>
    private static IEnumerable<VisibleCell> VisibleCells(
        IReadOnlyDictionary<(int X, int Y, int Z), Cell> cells,
        bool cull,
        IReadOnlySet<string> alphaSet)
    {
        if (!cull)
        {
            foreach (var entry in cells)
            {
                (int x, int y, int z) = entry.Key;
                yield return new VisibleCell(
                    x, y, z, entry.Value,
                    CellPolygons(entry.Value, x * Lattice, y * Lattice, z * Lattice, AllFaces),
                    false);
            }

            yield break;
        }

        if (cells.Count == 0)
        {
            yield break;
        }

        byte[] codes = DenseCodes(cells, alphaSet, out int minX, out int minY, out int minZ,
            out int sx, out int sy, out int sz);
        int strideZ = sx + 2;
        int strideY = (sx + 2) * (sz + 2);

        // Iteration order y, then z, then x: the same order build_cells inserts
        // the cells in, so the mesh comes out in the Python order.
        for (int iy = 0; iy < sy; iy++)
        {
            for (int iz = 0; iz < sz; iz++)
            {
                for (int ix = 0; ix < sx; ix++)
                {
                    int index = ((iy + 1) * strideY) + ((iz + 1) * strideZ) + (ix + 1);
                    byte centre = codes[index];
                    if (centre == 0)
                    {
                        continue;
                    }

                    int x = ix + minX;
                    int y = iy + minY;
                    int z = iz + minZ;
                    Cell cell = cells[(x, y, z)];

                    if (centre == 3)
                    {
                        // a partial shape always gets its faces built: only
                        // IsHidden can decide its silhouette
                        yield return new VisibleCell(
                            x, y, z, cell,
                            CellPolygons(cell, x * Lattice, y * Lattice, z * Lattice, AllFaces),
                            true);
                        continue;
                    }

                    byte[] neighbours =
                    {
                        codes[index + strideY],       // top    (+y)
                        codes[index - strideY],       // bottom (-y)
                        codes[index - strideZ],       // north  (-z)
                        codes[index + strideZ],       // south  (+z)
                        codes[index - 1],             // west   (-x)
                        codes[index + 1],             // east   (+x)
                    };

                    int maskOpaque = 0;
                    int maskAlpha = 0;
                    for (int bit = 0; bit < CubeFaceBits; bit++)
                    {
                        byte neighbour = neighbours[bit];
                        bool full = neighbour == 1 || neighbour == 2;
                        if (!full)
                        {
                            maskAlpha |= 1 << bit;
                        }

                        if (neighbour != 1)
                        {
                            maskOpaque |= 1 << bit;
                        }
                    }

                    int faceMask = centre == 2 ? maskAlpha : maskOpaque;
                    if (faceMask == 0)
                    {
                        continue;
                    }

                    yield return new VisibleCell(
                        x, y, z, cell,
                        CellPolygons(cell, x * Lattice, y * Lattice, z * Lattice, faceMask),
                        false);
                }
            }
        }
    }

    /// <summary>
    /// Occupancy codes in a dense grid with a one-cell empty border, axes
    /// <c>(y, z, x)</c>.  Codes: 0 = no cell, 1 = full opaque cube,
    /// 2 = full cube of a transparent block, 3 = any other shape.
    /// </summary>
    private static byte[] DenseCodes(
        IReadOnlyDictionary<(int X, int Y, int Z), Cell> cells,
        IReadOnlySet<string> alphaSet,
        out int minX,
        out int minY,
        out int minZ,
        out int sx,
        out int sy,
        out int sz)
    {
        minX = minY = minZ = int.MaxValue;
        int maxX = int.MinValue, maxY = int.MinValue, maxZ = int.MinValue;
        foreach ((int x, int y, int z) in cells.Keys)
        {
            if (x < minX)
            {
                minX = x;
            }

            if (y < minY)
            {
                minY = y;
            }

            if (z < minZ)
            {
                minZ = z;
            }

            if (x > maxX)
            {
                maxX = x;
            }

            if (y > maxY)
            {
                maxY = y;
            }

            if (z > maxZ)
            {
                maxZ = z;
            }
        }

        sx = maxX - minX + 1;
        sy = maxY - minY + 1;
        sz = maxZ - minZ + 1;
        int strideZ = sx + 2;
        int strideY = (sx + 2) * (sz + 2);
        int offset = strideY + strideZ + 1;      // (x=1, y=1, z=1) in the padded grid
        var codes = new byte[(sx + 2) * (sy + 2) * (sz + 2)];
        foreach (var entry in cells)
        {
            (int x, int y, int z) = entry.Key;
            Cell cell = entry.Value;
            byte code = cell.IsFull
                ? (alphaSet.Contains(cell.Block) ? (byte)2 : (byte)1)
                : (byte)3;
            codes[offset + ((y - minY) * strideY) + ((z - minZ) * strideZ) + (x - minX)] = code;
        }

        return codes;
    }

    // -----------------------------------------------------------------------
    // polygons
    // -----------------------------------------------------------------------

    /// <summary>Return the polygon wound so its normal points away from the inside point.</summary>
    private static Vec3i[] Orient(Vec3i[] pts, double insideX, double insideY, double insideZ)
    {
        Vec3i a = pts[0];
        Vec3i b = pts[1];
        Vec3i c = pts[2];
        double ux = b.X - a.X, uy = b.Y - a.Y, uz = b.Z - a.Z;
        double vx = c.X - a.X, vy = c.Y - a.Y, vz = c.Z - a.Z;
        double nx = uy * vz - uz * vy;
        double ny = uz * vx - ux * vz;
        double nz = ux * vy - uy * vx;
        double cx = 0, cy = 0, cz = 0;
        foreach (Vec3i p in pts)
        {
            cx += p.X;
            cy += p.Y;
            cz += p.Z;
        }

        cx = (cx / pts.Length) - insideX;
        cy = (cy / pts.Length) - insideY;
        cz = (cz / pts.Length) - insideZ;
        if ((nx * cx) + (ny * cy) + (nz * cz) < 0)
        {
            var reversed = new Vec3i[pts.Length];
            for (int i = 0; i < pts.Length; i++)
            {
                reversed[i] = pts[pts.Length - 1 - i];
            }

            return reversed;
        }

        return pts;
    }

    /// <summary>
    /// Six quads of a box, oriented against the box centre (never the cell
    /// centre: a slab top has its centroid exactly on the cell centre, which
    /// makes the dot-product test ambiguous).
    /// </summary>
    private static List<Poly> Box(int x0, int y0, int z0, int x1, int y1, int z1, int mask)
    {
        double cx = (x0 + x1) / 2.0;
        double cy = (y0 + y1) / 2.0;
        double cz = (z0 + z1) / 2.0;
        var quads = new (Vec3i[] Pts, string Kind)[]
        {
            (new[] { new Vec3i(x0, y1, z0), new Vec3i(x1, y1, z0), new Vec3i(x1, y1, z1), new Vec3i(x0, y1, z1) }, "top"),
            (new[] { new Vec3i(x0, y0, z0), new Vec3i(x0, y0, z1), new Vec3i(x1, y0, z1), new Vec3i(x1, y0, z0) }, "bottom"),
            (new[] { new Vec3i(x0, y0, z0), new Vec3i(x1, y0, z0), new Vec3i(x1, y1, z0), new Vec3i(x0, y1, z0) }, "side"),
            (new[] { new Vec3i(x0, y0, z1), new Vec3i(x0, y1, z1), new Vec3i(x1, y1, z1), new Vec3i(x1, y0, z1) }, "side"),
            (new[] { new Vec3i(x0, y0, z0), new Vec3i(x0, y1, z0), new Vec3i(x0, y1, z1), new Vec3i(x0, y0, z1) }, "side"),
            (new[] { new Vec3i(x1, y0, z0), new Vec3i(x1, y0, z1), new Vec3i(x1, y1, z1), new Vec3i(x1, y1, z0) }, "side"),
        };

        var result = new List<Poly>(6);
        for (int i = 0; i < quads.Length; i++)
        {
            if ((mask & (1 << i)) != 0)
            {
                result.Add(new Poly(Orient(quads[i].Pts, cx, cy, cz), quads[i].Kind));
            }
        }

        return result;
    }

    /// <summary>
    /// Stable sort by (layer, texture, plane, shade), like Python's sort: the
    /// index tie-break makes an in-place Array.Sort behave like OrderBy.
    /// </summary>
    private static List<Face> SortFaces(List<Face> faces)
    {
        int count = faces.Count;
        var order = new int[count];
        for (int i = 0; i < count; i++)
        {
            order[i] = i;
        }

        Array.Sort(order, (a, b) =>
        {
            int compare = CompareFaces(faces[a], faces[b]);
            return compare != 0 ? compare : a.CompareTo(b);
        });

        var sorted = new List<Face>(count);
        foreach (int index in order)
        {
            sorted.Add(faces[index]);
        }

        return sorted;
    }

    /// <summary>Sort order of <see cref="BuildFaces"/>: opaque first, then texture, plane and shade.</summary>
    private static int CompareFaces(Face a, Face b)
    {
        int layer = (a.Layer != "opaque").CompareTo(b.Layer != "opaque");
        if (layer != 0)
        {
            return layer;
        }

        int tex = string.CompareOrdinal(a.Tex, b.Tex);
        if (tex != 0)
        {
            return tex;
        }

        int plane = a.Plane.CompareTo(b.Plane);
        return plane != 0 ? plane : a.Shade.CompareTo(b.Shade);
    }

    /// <summary>Triangular prism: full height on the facing side, zero opposite.</summary>
    private static List<Poly> Wedge(string facing)
    {
        (int fx, int fz) = FacingDir(facing);
        var bottom = new[]
        {
            new Vec3i(0, 0, 0), new Vec3i(2, 0, 0), new Vec3i(2, 0, 2), new Vec3i(0, 0, 2),
        };
        Vec3i[] back;
        Vec3i[] slope;
        Vec3i[] triA;
        Vec3i[] triB;
        Vec3i[] shell;
        if (fx != 0)
        {
            int hx = fx > 0 ? 2 : 0;
            int lx = 2 - hx;
            back = new[] { new Vec3i(hx, 0, 0), new Vec3i(hx, 0, 2), new Vec3i(hx, 2, 2), new Vec3i(hx, 2, 0) };
            slope = new[] { new Vec3i(lx, 0, 0), new Vec3i(lx, 0, 2), new Vec3i(hx, 2, 2), new Vec3i(hx, 2, 0) };
            triA = new[] { new Vec3i(lx, 0, 0), new Vec3i(hx, 0, 0), new Vec3i(hx, 2, 0) };
            triB = new[] { new Vec3i(lx, 0, 2), new Vec3i(hx, 2, 2), new Vec3i(hx, 0, 2) };
            shell = new[]
            {
                new Vec3i(0, 0, 0), new Vec3i(2, 0, 0), new Vec3i(2, 0, 2), new Vec3i(0, 0, 2),
                new Vec3i(hx, 2, 0), new Vec3i(hx, 2, 2),
            };
        }
        else
        {
            int hz = fz > 0 ? 2 : 0;
            int lz = 2 - hz;
            back = new[] { new Vec3i(0, 0, hz), new Vec3i(2, 0, hz), new Vec3i(2, 2, hz), new Vec3i(0, 2, hz) };
            slope = new[] { new Vec3i(0, 0, lz), new Vec3i(2, 0, lz), new Vec3i(2, 2, hz), new Vec3i(0, 2, hz) };
            triA = new[] { new Vec3i(0, 0, lz), new Vec3i(0, 0, hz), new Vec3i(0, 2, hz) };
            triB = new[] { new Vec3i(2, 0, lz), new Vec3i(2, 2, hz), new Vec3i(2, 0, hz) };
            shell = new[]
            {
                new Vec3i(0, 0, 0), new Vec3i(2, 0, 0), new Vec3i(2, 0, 2), new Vec3i(0, 0, 2),
                new Vec3i(0, 2, hz), new Vec3i(2, 2, hz),
            };
        }

        double cx = shell.Average(p => (double)p.X);
        double cy = shell.Average(p => (double)p.Y);
        double cz = shell.Average(p => (double)p.Z);
        return new List<Poly>
        {
            new(Orient(bottom, cx, cy, cz), "bottom"),
            new(Orient(back, cx, cy, cz), "side"),
            new(Orient(slope, cx, cy, cz), "slope"),
            new(Orient(triA, cx, cy, cz), "side"),
            new(Orient(triB, cx, cy, cz), "side"),
        };
    }

    /// <summary>
    /// Silhouette of one cell in local lattice coordinates.  <paramref name="mask"/>
    /// selects the cube faces to build; only the cube shape uses it.
    /// </summary>
    private static List<Poly> CellPolygons(Cell cell, int ox, int oy, int oz, int mask)
    {
        List<Poly> polys;
        switch (cell.Shape)
        {
            case "cube":
                polys = Box(0, 0, 0, 2, 2, 2, mask);
                break;
            case "slab_bottom":
                polys = Box(0, 0, 0, 2, 1, 2, AllFaces);
                break;
            case "slab_top":
                polys = Box(0, 1, 0, 2, 2, 2, AllFaces);
                break;
            case "stairs":
                polys = StairPolys(cell.Facing);
                break;
            case "stairslope":
                // stair model and textures; the slope wedge is collision only
                polys = StairPolys(cell.Facing)
                    .Select(poly => poly with { NoCollision = true })
                    .ToList();
                foreach (Poly collision in Wedge(cell.Facing))
                {
                    polys.Add(collision with { CollisionOnly = true });
                }

                break;
            case "slope":
                polys = Wedge(cell.Facing);
                break;
            case "cross":
                polys = CrossQuads();
                break;
            case "torch":
            case "wall_torch":
                polys = TorchPost(cell.Shape == "wall_torch", cell.Facing);
                break;
            default:
                polys = Box(0, 0, 0, 2, 2, 2, AllFaces);
                break;
        }

        if (cell.Inverted && cell.Shape is "stairs" or "slope" or "stairslope")
        {
            // a mirror flips the winding, so reversing restores outward normals
            var mirrored = new List<Poly>(polys.Count);
            foreach (Poly poly in polys)
            {
                var points = new Vec3i[poly.Points.Length];
                for (int i = 0; i < points.Length; i++)
                {
                    Vec3i p = poly.Points[poly.Points.Length - 1 - i];
                    points[i] = new Vec3i(p.X, 2 - p.Y, p.Z);
                }

                mirrored.Add(new Poly(points, poly.Kind, poly.NoCollision, poly.CollisionOnly));
            }

            polys = mirrored;
        }

        if (ox != 0 || oy != 0 || oz != 0)
        {
            var moved = new List<Poly>(polys.Count);
            foreach (Poly poly in polys)
            {
                var points = new Vec3i[poly.Points.Length];
                for (int i = 0; i < points.Length; i++)
                {
                    points[i] = poly.Points[i] + new Vec3i(ox, oy, oz);
                }

                moved.Add(new Poly(points, poly.Kind, poly.NoCollision, poly.CollisionOnly));
            }

            polys = moved;
        }

        return polys;
    }

    /// <summary>
    /// Cross plant: two upright quads on the block's diagonals. Seen from
    /// above they make an X. The quads carry no collision and always draw in
    /// the alpha layer (the cutout material clears back-face culling, so each
    /// quad shows from both sides).
    /// </summary>
    private static List<Poly> CrossQuads() => new()
    {
        new(new[] { new Vec3i(0, 0, 0), new Vec3i(2, 0, 2), new Vec3i(2, 2, 2), new Vec3i(0, 2, 0) }, "cross"),
        new(new[] { new Vec3i(2, 0, 0), new Vec3i(0, 0, 2), new Vec3i(0, 2, 2), new Vec3i(2, 2, 0) }, "cross"),
    };

    /// <summary>
    /// Thin torch post.  The Python mesher uses quarter-block coordinates
    /// (0.75, 1.25); <c>Face.Points</c> is integer lattice, so the bounds are
    /// rounded to whole lattice units and expanded to at least one unit.  The
    /// flame added by the exporter hides the small difference.
    /// </summary>
    private static List<Poly> TorchPost(bool wall, string facing)
    {
        double x0, x1, z0, z1, y0, y1;
        if (wall)
        {
            (int fx, int fz) = FacingDir(facing);
            x0 = fx > 0 ? 1.25 : (fx < 0 ? 0.0 : 0.75);
            x1 = fx > 0 ? 2.0 : (fx < 0 ? 0.75 : 1.25);
            z0 = fz > 0 ? 1.25 : (fz < 0 ? 0.0 : 0.75);
            z1 = fz > 0 ? 2.0 : (fz < 0 ? 0.75 : 1.25);
            y0 = 1.0;
            y1 = 1.75;
        }
        else
        {
            x0 = 0.75;
            x1 = 1.25;
            z0 = 0.75;
            z1 = 1.25;
            y0 = 0.0;
            y1 = 1.5;
        }

        int ix0 = RoundLattice(x0);
        int ix1 = RoundLattice(x1);
        int iz0 = RoundLattice(z0);
        int iz1 = RoundLattice(z1);
        int iy0 = RoundLattice(y0);
        int iy1 = RoundLattice(y1);
        if (ix1 <= ix0)
        {
            ix1 = ix0 + 1;
        }

        if (iz1 <= iz0)
        {
            iz1 = iz0 + 1;
        }

        if (iy1 <= iy0)
        {
            iy1 = iy0 + 1;
        }

        return Box(ix0, iy0, iz0, ix1, iy1, iz1, AllFaces);
    }

    private static int RoundLattice(double value) =>
        (int)Math.Round(value, MidpointRounding.AwayFromZero);

    private static (int Fx, int Fz) FacingDir(string facing) =>
        FacingDirections.TryGetValue(facing ?? "", out (int Fx, int Fz) direction)
            ? direction
            : (0, 1);

    /// <summary>Stair model: full lower slab plus the upper step on the facing side.</summary>
    private static List<Poly> StairPolys(string facing)
    {
        List<Poly> polys = Box(0, 0, 0, 2, 1, 2, AllFaces);
        (int x0, int z0, int x1, int z1) = StairStepBounds(facing);
        polys.AddRange(Box(x0, 1, z0, x1, 2, z1, AllFaces));
        return polys;
    }

    /// <summary>Upper step footprint of a normal stair in local lattice coords (0..2).</summary>
    public static (int X0, int Z0, int X1, int Z1) StairStepBounds(string facing)
    {
        (int fx, int fz) = FacingDir(facing);
        if (fx != 0)
        {
            return fx > 0 ? (1, 0, 2, 2) : (0, 0, 1, 2);
        }

        return fz > 0 ? (0, 1, 2, 2) : (0, 0, 2, 1);
    }

    /// <summary>Open half of a normal stair's top, opposite its upper step.</summary>
    public static (int X0, int Z0, int X1, int Z1) StairOpenTopBounds(string facing)
    {
        (int x0, int z0, int x1, int z1) = StairStepBounds(facing);
        if (x1 - x0 == 1)
        {
            return x0 == 0 ? (1, 0, 2, 2) : (0, 0, 1, 2);
        }

        return z0 == 0 ? (0, 1, 2, 2) : (0, 0, 2, 1);
    }

    // -----------------------------------------------------------------------
    // rectangles
    // -----------------------------------------------------------------------

    /// <summary>
    /// Axis, sign, plane and bounds of an axis-aligned quad, else null. Written
    /// as plain loops: this runs for every polygon of the mesh (and again from
    /// <c>IsHidden</c>), so the LINQ version dominated the profile.
    /// </summary>
    private static Rect? AsRect(Vec3i[] pts)
    {
        if (pts.Length != 4)
        {
            return null;
        }

        for (int axis = 0; axis < 3; axis++)
        {
            int plane = Component(pts[0], axis);
            bool constant = true;
            for (int i = 1; i < 4; i++)
            {
                if (Component(pts[i], axis) != plane)
                {
                    constant = false;
                    break;
                }
            }

            if (!constant)
            {
                continue;
            }

            // the two other axes, in ascending order (axis 0 -> y,z ...)
            int uAxis = axis == 0 ? 1 : 0;
            int vAxis = axis == 2 ? 1 : 2;
            int u0 = int.MaxValue, u1 = int.MinValue, v0 = int.MaxValue, v1 = int.MinValue;
            foreach (Vec3i p in pts)
            {
                int u = Component(p, uAxis);
                int v = Component(p, vAxis);
                if (u < u0) u0 = u;
                if (u > u1) u1 = u;
                if (v < v0) v0 = v;
                if (v > v1) v1 = v;
            }

            if (u0 == u1 || v0 == v1)
            {
                return null;
            }

            // the four corners must appear exactly once (a rotated or a
            // degenerate quad is not a rectangle)
            bool corner00 = false, corner10 = false, corner01 = false, corner11 = false;
            foreach (Vec3i p in pts)
            {
                int u = Component(p, uAxis);
                int v = Component(p, vAxis);
                if (u == u0 && v == v0) corner00 = true;
                else if (u == u1 && v == v0) corner10 = true;
                else if (u == u0 && v == v1) corner01 = true;
                else if (u == u1 && v == v1) corner11 = true;
                else return null;
            }

            if (!(corner00 && corner10 && corner01 && corner11))
            {
                return null;
            }

            Vec3i a = pts[0];
            Vec3i b = pts[1];
            Vec3i c = pts[2];
            double ux = b.X - a.X, uy = b.Y - a.Y, uz = b.Z - a.Z;
            double vx = c.X - a.X, vy = c.Y - a.Y, vz = c.Z - a.Z;
            double nx = uy * vz - uz * vy;
            double ny = uz * vx - ux * vz;
            double nz = ux * vy - uy * vx;
            double n = axis == 0 ? nx : axis == 1 ? ny : nz;
            if (n == 0)
            {
                return null;
            }

            return new Rect(axis, n > 0 ? 1 : -1, plane, u0, u1, v0, v1);
        }

        return null;
    }

    private static Vec3i[] RectPoints(int axis, int sign, int plane, int u0, int u1, int v0, int v1)
    {
        int[] others = Enumerable.Range(0, 3).Where(i => i != axis).ToArray();
        int uAxis = others[0];
        int vAxis = others[1];
        var corners = new (int U, int V)[] { (u0, v0), (u1, v0), (u1, v1), (u0, v1) };
        var pts = new Vec3i[4];
        for (int i = 0; i < 4; i++)
        {
            var p = new int[3];
            p[axis] = plane;
            p[uAxis] = corners[i].U;
            p[vAxis] = corners[i].V;
            pts[i] = new Vec3i(p[0], p[1], p[2]);
        }

        Vec3i a = pts[0];
        Vec3i b = pts[1];
        Vec3i c = pts[2];
        double ux = b.X - a.X, uy = b.Y - a.Y, uz = b.Z - a.Z;
        double vx = c.X - a.X, vy = c.Y - a.Y, vz = c.Z - a.Z;
        double nx = uy * vz - uz * vy;
        double ny = uz * vx - ux * vz;
        double nz = ux * vy - uy * vx;
        double n = axis == 0 ? nx : axis == 1 ? ny : nz;
        if (n * sign < 0)
        {
            Array.Reverse(pts);
        }

        return pts;
    }

    /// <summary>Greedy merge of unit squares into (u0, v0, u1, v1) rectangles.</summary>
    private static List<(int U0, int V0, int U1, int V1)> MergeRects(
        List<(int U, int V)> squares,
        int maxSpan)
    {
        var unique = new HashSet<(int U, int V)>(squares);
        var ordered = new List<(int U, int V)>(unique);
        ordered.Sort(static (a, b) => a.U != b.U ? a.U.CompareTo(b.U) : a.V.CompareTo(b.V));
        var remaining = new HashSet<(int U, int V)>(unique);
        var output = new List<(int, int, int, int)>();
        foreach ((int u, int v) in ordered)
        {
            if (!remaining.Contains((u, v)))
            {
                continue;
            }

            int v1 = v;
            while (remaining.Contains((u, v1 + 1)) && v1 + 1 - v < maxSpan)
            {
                v1++;
            }

            int u1 = u;
            while (u1 + 1 - u < maxSpan)
            {
                bool rowFull = true;
                for (int vv = v; vv <= v1; vv++)
                {
                    if (!remaining.Contains((u1 + 1, vv)))
                    {
                        rowFull = false;
                        break;
                    }
                }

                if (!rowFull)
                {
                    break;
                }

                u1++;
            }

            for (int uu = u; uu <= u1; uu++)
            {
                for (int vv = v; vv <= v1; vv++)
                {
                    remaining.Remove((uu, vv));
                }
            }

            output.Add((u, v, u1 + 1, v1 + 1));
        }

        return output;
    }

    private static bool IsSlabShape(string shape) => shape is "slab_bottom" or "slab_top";

    /// <summary>
    /// True when a slab face is shared with the same slab half next to it (side)
    /// or with the complementary half across a block boundary (a top slab's top
    /// face against a bottom slab above, or a bottom slab's bottom face against
    /// a top slab below). The same transparency rule as a full cube applies: a
    /// transparent slab drops its face, an opaque slab keeps it against a
    /// transparent neighbour.
    /// </summary>
    private static bool IsSharedSlabFace(
        string shape,
        Rect rect,
        int x,
        int y,
        int z,
        IReadOnlyDictionary<(int X, int Y, int Z), Cell> cells,
        bool transparentCell,
        IReadOnlySet<string> alphaSet)
    {
        int nx = x, ny = y, nz = z;
        if (rect.Axis == 0)
        {
            nx += rect.Sign;
        }
        else if (rect.Axis == 2)
        {
            nz += rect.Sign;
        }
        else if (shape == "slab_top" && rect.Sign > 0)
        {
            // top slab top face touches the bottom slab of the cell above
            ny += 1;
        }
        else if (shape == "slab_bottom" && rect.Sign < 0)
        {
            // bottom slab bottom face touches the top slab of the cell below
            ny -= 1;
        }
        else
        {
            return false;
        }

        if (!cells.TryGetValue((nx, ny, nz), out Cell? neighbour))
        {
            return false;
        }

        bool sameFace = rect.Axis == 1
            ? (shape == "slab_top" && neighbour.Shape == "slab_bottom")
                || (shape == "slab_bottom" && neighbour.Shape == "slab_top")
            : neighbour.Shape == shape;
        return sameFace && (transparentCell || !alphaSet.Contains(neighbour.Block));
    }

    private static int Component(Vec3i p, int axis) => axis == 0 ? p.X : axis == 1 ? p.Y : p.Z;

    // -----------------------------------------------------------------------
    // visibility / shading
    // -----------------------------------------------------------------------

    /// <summary>
    /// True when the face is fully covered by full-cube neighbours.
    /// <paramref name="transparent"/> marks blocks whose faces must stay
    /// visible (glass, leaves, ...): a face against one of them is never
    /// hidden, otherwise both sides of a glass/solid contact disappear.
    /// </summary>
    private static bool IsHidden(
        Vec3i[] pts,
        IReadOnlyDictionary<(int X, int Y, int Z), Cell> cells,
        IReadOnlySet<string> transparent)
    {
        Rect? maybe = AsRect(pts);
        if (maybe is null)
        {
            return false;
        }

        Rect rect = maybe.Value;
        if (rect.Plane % Lattice != 0)
        {
            return false;
        }

        int cellIndex = rect.Plane / Lattice;
        int neighbourAxis = rect.Sign > 0 ? cellIndex : cellIndex - 1;
        int[] others = Enumerable.Range(0, 3).Where(i => i != rect.Axis).ToArray();
        foreach (int u in new[] { rect.U0, rect.U1 - 1 })
        {
            foreach (int v in new[] { rect.V0, rect.V1 - 1 })
            {
                var key = new int[3];
                key[rect.Axis] = neighbourAxis;
                key[others[0]] = u / Lattice;
                key[others[1]] = v / Lattice;
                if (!cells.TryGetValue((key[0], key[1], key[2]), out Cell? neighbour)
                    || !neighbour.IsFull)
                {
                    return false;
                }

                if (transparent.Contains(neighbour.Block))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static int ShadeFor(int axis, int sign)
    {
        if (axis == 1)
        {
            return sign > 0 ? ShadeTop : ShadeBottom;
        }

        return axis == 2 ? ShadeZ : ShadeX;
    }

    private static int ShadeFromNormal(Vec3d normal)
    {
        double ax = Math.Abs(normal.X), ay = Math.Abs(normal.Y), az = Math.Abs(normal.Z);
        if (ay >= ax && ay >= az)
        {
            return normal.Y > 0 ? ShadeTop : ShadeBottom;
        }

        return ax >= az ? ShadeX : ShadeZ;
    }

    private static Vec3d PolyNormal(Vec3i[] pts)
    {
        Vec3i a = pts[0];
        Vec3i b = pts[1];
        Vec3i c = pts[2];
        double ux = b.X - a.X, uy = b.Y - a.Y, uz = b.Z - a.Z;
        double vx = c.X - a.X, vy = c.Y - a.Y, vz = c.Z - a.Z;
        return new Vec3d(uy * vz - uz * vy, uz * vx - ux * vz, ux * vy - uy * vx);
    }

    private readonly record struct BucketKey(
        int Axis,
        int Sign,
        int Plane,
        string Tex,
        int Shade,
        string Layer,
        string Surface,
        int SplitY,
        bool NoCollision,
        int SidePhase,
        int SideSpan);

    private readonly record struct PathBucketKey(
        int Axis,
        int Sign,
        int Plane,
        string Tex,
        int Shade,
        string Layer,
        string Surface,
        string UvMode,
        int Fixed0,
        int Fixed1);
}
