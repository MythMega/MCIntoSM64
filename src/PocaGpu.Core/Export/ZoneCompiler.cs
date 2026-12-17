using PocaGpu.Core.Blocks;
using PocaGpu.Core.Mesh;
using PocaGpu.Core.Models;

namespace PocaGpu.Core.Export;

/// <summary>
/// Structure -> cells -> mesh -> chunks, the exporter side of the pipeline.
/// Port of <c>exporter.build_cells</c>, <c>split_water</c>, <c>water_geometry</c>,
/// <c>zone_faces</c>, <c>zone_chunks</c> and <c>level_chunks</c>.
/// </summary>
public static class ZoneCompiler
{
    /// <summary>Lattice units per block.</summary>
    public const int Lattice = 2;

    /// <summary>Fine units per block for dirt_path and water faces (1/16 block).</summary>
    public const int FineUnits = Face.FineUnits;

    /// <summary>The visual and engine water surface sits 1/16 block below the cell top.</summary>
    public const double WaterSurfaceDrop = 1.0 / Face.FineUnits;

    /// <summary>Raw water level in blocks -> water surface level in blocks.</summary>
    public static double LoweredWaterLevel(double level) => level - WaterSurfaceDrop;

    /// <summary>One level display-list chunk, in blocks.</summary>
    public const int ChunkBlocks = 32;

    /// <summary>Level positions and vertices are s16; keep a margin.</summary>
    public const double S16Limit = 30000.0;

    private const int ShadeTop = 255;

    /// <summary>Only air ids have no meaningful cell at all.</summary>
    public static readonly IReadOnlySet<string> SkipBlocks = new HashSet<string>(StringComparer.Ordinal)
    {
        "air", "cave_air", "void_air",
    };

    /// <summary>Shapes the editor can select for a block mapping (the UI adds "auto").</summary>
    public static readonly string[] Shapes =
    {
        "cube", "path", "slab_bottom", "slab_top", "stairs", "stairslope", "slope", "cross", "torch", "wall_torch",
    };

    private static readonly HashSet<string> ValidShapes = new(Shapes, StringComparer.Ordinal);

    /// <summary>Voxels with their per-block collision surface.</summary>
    public static Dictionary<(int X, int Y, int Z), Cell> BuildCells(
        Zone zone, string surface = "SURFACE_DEFAULT")
    {
        Structure? structure = zone.Structure;
        if (structure is null)
        {
            throw new InvalidOperationException("no structure loaded");
        }

        var cells = new Dictionary<(int X, int Y, int Z), Cell>();
        int sx = structure.Size.X, sy = structure.Size.Y, sz = structure.Size.Z;
        IReadOnlyList<BlockState> palette = structure.Palette;
        int[] grid = structure.Grid;
        for (int y = 0; y < sy; y++)
        {
            for (int z = 0; z < sz; z++)
            {
                int baseIndex = (y * sz + z) * sx;
                bool any = false;
                for (int i = 0; i < sx; i++)
                {
                    if (grid[baseIndex + i] >= 0)
                    {
                        any = true;
                        break;
                    }
                }

                if (!any)
                {
                    continue;
                }

                for (int x = 0; x < sx; x++)
                {
                    int index = grid[baseIndex + x];
                    if (index < 0)
                    {
                        continue;
                    }

                    BlockState state = palette[index];
                    string shortName = state.Short;
                    if (SkipBlocks.Contains(shortName))
                    {
                        continue;
                    }

                    if (!zone.Mapping.TryGetValue(shortName, out Mapping? mapping))
                    {
                        mapping = new Mapping { Target = BlockCatalog.GuessTarget(state.Name) };
                    }

                    // "ignore" removes the cell completely (no render, no hitbox);
                    // "none" is different: it keeps collision and hides the render.
                    if (mapping.Target == BlockCatalog.IgnoreTarget)
                    {
                        continue;
                    }

                    string targetBlock = BlockCatalog.Targets.Contains(mapping.Target)
                        ? mapping.Target
                        : "stone";
                    (string shape, string facing, bool inverted) =
                        ResolveShape(shortName, state, mapping, targetBlock);
                    // a cross block keeps its own state texture (tall top/bottom, crop stage)
                    string texture = shape == "cross" && targetBlock == shortName
                        ? BlockCatalog.CrossTexture(state)
                        : "";
                    if (texture.Length == 0)
                    {
                        // copper bulbs show their powered/lit texture per state
                        texture = BlockCatalog.CopperBulbTexture(shortName, targetBlock, state);
                    }

                    string cellSurface = BlockCatalog.Surfaces.Contains(mapping.Surface)
                        ? mapping.Surface
                        : "";
                    if (string.IsNullOrEmpty(cellSurface))
                    {
                        cellSurface = BlockCatalog.DefaultSurface(state.Name);
                    }

                    // a block mapped to a special target (e.g. an arbitrary
                    // block mapped to soul_sand) keeps the target default
                    if (string.IsNullOrEmpty(cellSurface))
                    {
                        cellSurface = BlockCatalog.DefaultSurface(targetBlock);
                    }

                    if (!BlockCatalog.Surfaces.Contains(cellSurface))
                    {
                        cellSurface = surface;
                    }

                    // a waterlogged slab, stair, ... keeps its solid shape and
                    // also holds water up to the top of its cell
                    bool waterlogged = shape != "cube"
                        && string.Equals(state.Prop("waterlogged"), "true", StringComparison.OrdinalIgnoreCase);
                    cells[(x, y, z)] = new Cell(targetBlock, shape, facing, inverted, cellSurface, texture, waterlogged);
                }
            }
        }

        if (cells.Count == 0)
        {
            throw new InvalidOperationException(
                "no placeable blocks: everything was skipped or mapped to air");
        }

        return cells;
    }

    /// <summary>(shape, facing, inverted) for one imported block state.</summary>
    public static (string Shape, string Facing, bool Inverted) ResolveShape(
        string shortName, BlockState state, Mapping mapping, string target)
    {
        string facing = state.Prop("facing", "north");
        if (facing is not ("north" or "east" or "south" or "west"))
        {
            facing = "north";
        }

        // a plant or flower source is always a cross: no collision, alpha layer
        if (BlockCatalog.CrossBlocks.Contains(shortName))
        {
            return ("cross", facing, false);
        }

        bool inverted = state.Prop("half") == "top";
        string shape = mapping.Shape;
        // a slab state carries its half in type=bottom/top/double, even when
        // the mapping took the catalogue block default (slab_bottom) instead
        // of auto
        if (shortName.EndsWith("_slab", StringComparison.Ordinal)
            && shape is "auto" or "slab_bottom" or "slab_top")
        {
            string kind = state.Prop("type", "bottom");
            shape = kind switch
            {
                "double" => "cube",
                "top" => "slab_top",
                _ => "slab_bottom",
            };
        }
        else if (shape == "auto")
        {
            shape = shortName.EndsWith("_stairs", StringComparison.Ordinal)
                ? "stairs"
                : BlockCatalog.DefaultShape(target);
        }

        if (!ValidShapes.Contains(shape))
        {
            shape = "cube";
        }

        return (shape, facing, inverted);
    }

    /// <summary>Blocks whose textures carry transparency and need the alpha layer.</summary>
    public static HashSet<string> AlphaBlocks(Project project)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        if (!project.Alpha)
        {
            return names;
        }

        foreach (string name in BlockCatalog.Catalog.Keys)
        {
            if (BlockCatalog.IsAlphaBlock(name))
            {
                names.Add(name);
            }
        }

        return names;
    }

    /// <summary>
    /// (solid cells, water cells): water is a volume, not world geometry.
    /// Underwater plants (seagrass, kelp) stay in the solid cells so their
    /// crossed quads are drawn, but <see cref="IsWater"/> counts them as water
    /// for the volume, the level and the visible water surface.
    /// </summary>
    public static (Dictionary<(int X, int Y, int Z), Cell> Solid,
        Dictionary<(int X, int Y, int Z), Cell> Water) SplitWater(
        IReadOnlyDictionary<(int X, int Y, int Z), Cell> cells)
    {
        var solid = new Dictionary<(int X, int Y, int Z), Cell>();
        var water = new Dictionary<(int X, int Y, int Z), Cell>();
        foreach (var (key, cell) in cells)
        {
            if (BlockCatalog.WaterBlocks.Contains(cell.Block))
            {
                water[key] = cell;
            }
            else
            {
                solid[key] = cell;
            }
        }

        return (solid, water);
    }

    /// <summary>
    /// True for a water cell, an underwater plant and a waterlogged block
    /// whose water reaches its top.
    /// </summary>
    public static bool IsWater(Cell cell) =>
        BlockCatalog.WaterBlocks.Contains(cell.Block)
        || BlockCatalog.WaterPlantBlocks.Contains(cell.Block)
        || (cell.Waterlogged && !ClosesTop(cell));

    /// <summary>
    /// A waterlogged top slab or upside down stair (stairslope included) covers
    /// its whole top: its water is in the bottom half of the cell, below the
    /// solid top, so it neither shows a water surface nor raises the water level.
    /// </summary>
    private static bool ClosesTop(Cell cell) =>
        cell.Shape == "slab_top" || ((cell.Shape is "stairs" or "stairslope") && cell.Inverted);

    /// <summary>
    /// Visible water planes (face points in 1/16-block fine units, 1/16 lower
    /// than the cell top) plus engine water boxes (integer blocks).
    /// A face is drawn when the block above a water cell is air or a non-full
    /// block (slab, stairs...); water under another water cell or a full cube
    /// is hidden. A waterlogged block (slab, stair...) has its own water up to
    /// the top of its cell: it joins the water volume, and draws its water
    /// surface over the open part of its top face (a top slab or an upside
    /// down stair stays closed on top, so it gets no water plane). Volumes
    /// follow each connected body of water: one level
    /// covers a whole basin including covered columns and blocks sticking out
    /// of the water. The engine box is 2D (find_water_level() reads x and z
    /// only), so columns above a dry room or a lower pool stay in the box but
    /// are listed by <see cref="WaterOverrides"/>: the generated Lua gives
    /// those columns the level that matches the player's height.
    /// </summary>
    public static (List<Face> Faces, List<WaterBox> Boxes) WaterGeometry(
        IReadOnlyDictionary<(int X, int Y, int Z), Cell> cells)
    {
        var faces = new List<Face>();
        var water = new List<(int X, int Y, int Z)>();
        var waterSet = new HashSet<(int X, int Y, int Z)>();
        var faceLayers = new SortedDictionary<int, HashSet<(int X, int Z)>>();
        var extraFaces = new List<Face>();
        foreach (var (key, cell) in cells)
        {
            if (!IsWater(cell))
            {
                continue;
            }

            water.Add(key);
            waterSet.Add(key);

            if (cells.TryGetValue((key.X, key.Y + 1, key.Z), out Cell? above)
                && (IsWater(above) || above.IsFull))
            {
                continue;
            }

            if (cell.Waterlogged && (cell.Shape is "stairs" or "stairslope"))
            {
                extraFaces.Add(StairWaterTop(cell, key.X, key.Y, key.Z));
                continue;
            }

            int top = key.Y + 1;
            if (!faceLayers.TryGetValue(top, out HashSet<(int X, int Z)>? faceLayer))
            {
                faceLayer = new HashSet<(int X, int Z)>();
                faceLayers[top] = faceLayer;
            }

            faceLayer.Add((key.X, key.Z));
        }

        foreach (var (top, squares) in faceLayers)
        {
            int y = top * Lattice;
            foreach (var (x0, z0, x1, z1) in MergeRects(squares))
            {
                faces.Add(WaterFace(x0 * Lattice, z0 * Lattice, x1 * Lattice, z1 * Lattice, y));
            }
        }

        faces.AddRange(extraFaces);

        // first missing cell from y = 0: a column is full below a level when
        // this height is at least the level (no air gap under the surface)
        var firstMissing = new Dictionary<(int X, int Z), int>();
        int FirstMissing(int x, int z)
        {
            var column = (x, z);
            if (!firstMissing.TryGetValue(column, out int missing))
            {
                int yy = 0;
                while (cells.ContainsKey((x, yy, z)))
                {
                    yy++;
                }

                missing = yy;
                firstMissing[column] = missing;
            }

            return missing;
        }

        // water cell -> connected body id (6-neighbour)
        var waterOwner = new Dictionary<(int X, int Y, int Z), int>();
        var boxes = new List<WaterBox>();
        int component = 0;
        var bodies = new List<(int Owner, Dictionary<(int X, int Z), int> ColumnTops)>();
        foreach (var start in water)
        {
            if (waterOwner.ContainsKey(start))
            {
                continue;
            }

            // one connected body of water: its columns and their top water level
            int owner = component++;
            var columnTops = new Dictionary<(int X, int Z), int>();
            var queue = new Queue<(int X, int Y, int Z)>();
            waterOwner[start] = owner;
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                var (x, y, z) = queue.Dequeue();
                var column = (x, z);
                int top = y + 1;
                if (!columnTops.TryGetValue(column, out int oldTop) || top > oldTop)
                {
                    columnTops[column] = top;
                }

                for (int dx = -1; dx <= 1; dx++)
                {
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        for (int dz = -1; dz <= 1; dz++)
                        {
                            if (Math.Abs(dx) + Math.Abs(dy) + Math.Abs(dz) != 1)
                            {
                                continue;
                            }

                            var next = (x + dx, y + dy, z + dz);
                            if (waterSet.Contains(next) && !waterOwner.ContainsKey(next))
                            {
                                waterOwner[next] = owner;
                                queue.Enqueue(next);
                            }
                        }
                    }
                }
            }

            bodies.Add((owner, columnTops));
        }

        foreach (var (_, columnTops) in bodies)
        {
            var remaining = new HashSet<(int X, int Z)>(columnTops.Keys);
            while (remaining.Count > 0)
            {
                int level = 0;
                foreach (var column in remaining)
                {
                    level = Math.Max(level, columnTops[column]);
                }

                // water columns at this level, plus lower columns of the body
                // whose space below the level is full (covered basin, blocks
                // inside the water, ground): they join the same box
                var seed = new HashSet<(int X, int Z)>();
                foreach (var column in remaining)
                {
                    if (columnTops[column] == level || FirstMissing(column.X, column.Z) >= level)
                    {
                        seed.Add(column);
                    }
                }

                int minX = int.MaxValue, maxX = int.MinValue;
                int minZ = int.MaxValue, maxZ = int.MinValue;
                foreach (var (x, z) in seed)
                {
                    minX = Math.Min(minX, x);
                    maxX = Math.Max(maxX, x);
                    minZ = Math.Min(minZ, z);
                    maxZ = Math.Max(maxZ, z);
                }

                var allowed = new HashSet<(int X, int Z)>(seed);
                for (int x = minX; x <= maxX; x++)
                {
                    for (int z = minZ; z <= maxZ; z++)
                    {
                        if (!allowed.Contains((x, z)) && FirstMissing(x, z) >= level)
                        {
                            allowed.Add((x, z));
                        }
                    }
                }

                foreach (var (x0, z0, x1, z1) in MergeRects(allowed))
                {
                    bool hasWater = false;
                    for (int x = x0; x < x1 && !hasWater; x++)
                    {
                        for (int z = z0; z < z1; z++)
                        {
                            if (seed.Contains((x, z)))
                            {
                                hasWater = true;
                                break;
                            }
                        }
                    }

                    if (hasWater)
                    {
                        boxes.Add(new WaterBox(x0, z0, x1, z1, level));
                    }
                }

                remaining.ExceptWith(seed);
            }
        }

        // find_water_level() returns the first box that contains (x, z): emit
        // the highest level first when two boxes overlap on a column
        boxes.Sort((a, b) =>
        {
            int cmp = b.Y.CompareTo(a.Y);
            if (cmp != 0)
            {
                return cmp;
            }

            cmp = a.X1.CompareTo(b.X1);
            if (cmp != 0)
            {
                return cmp;
            }

            cmp = a.Z1.CompareTo(b.Z1);
            if (cmp != 0)
            {
                return cmp;
            }

            return a.X2 != b.X2 ? a.X2.CompareTo(b.X2) : a.Z2.CompareTo(b.Z2);
        });

        return (faces, boxes);
    }

    /// <summary>
    /// One horizontal translucent water quad. Bounds and plane are given in
    /// lattice units (2 per block); the points are stored in fine units (16 per
    /// block) with the surface lowered by 1/16 block. U0..V1 keep the lattice
    /// bounds for the existing water-override/footprint checks.
    /// </summary>
    private static Face WaterFace(int x0, int z0, int x1, int z1, int plane)
    {
        const int F = Face.FineUnits / Lattice;
        int y = (plane * F) - 1;
        return new Face
        {
            Points = new[]
            {
                new Vec3i(x0 * F, y, z0 * F),
                new Vec3i(x0 * F, y, z1 * F),
                new Vec3i(x1 * F, y, z1 * F),
                new Vec3i(x1 * F, y, z0 * F),
            },
            Tex = "water_still",
            Shade = ShadeTop,
            Layer = "alpha",
            Axis = 1,
            Sign = 1,
            Plane = y,
            U0 = x0,
            U1 = x1,
            V0 = z0,
            V1 = z1,
            Surface = "SURFACE_WATER",
            UnitsPerBlock = Face.FineUnits,
        };
    }

    /// <summary>
    /// Water surface left open on top of a waterlogged stair or stairslope: the
    /// half opposite its upper step (same footprint as the mesher's stair step).
    /// </summary>
    private static Face StairWaterTop(Cell cell, int x, int y, int z)
    {
        (int ox0, int oz0, int ox1, int oz1) = Mesher.StairOpenTopBounds(cell.Facing);
        int lx = x * Lattice, lz = z * Lattice;
        return WaterFace(lx + ox0, lz + oz0, lx + ox1, lz + oz1, (y + 1) * Lattice);
    }

    /// <summary>
    /// Block columns where a 2D water box gives the wrong level to a player at
    /// some height: a lake column above a dry room or above a lower pool. Each
    /// merged rectangle lists its vertical water segments, bottom to top, with
    /// the level of the body that owns the segment. The generated Lua reads
    /// this table from HOOK_ON_FIND_WATER_LEVEL using the local player's
    /// height, so a dry room gets no water and a pool under a lake keeps its
    /// own level.
    /// </summary>
    public static List<WaterOverride> WaterOverrides(
        IReadOnlyDictionary<(int X, int Y, int Z), Cell> cells)
    {
        var water = new List<(int X, int Y, int Z)>();
        var waterSet = new HashSet<(int X, int Y, int Z)>();
        foreach (var (key, cell) in cells)
        {
            if (IsWater(cell))
            {
                water.Add(key);
                waterSet.Add(key);
            }
        }

        var firstMissing = new Dictionary<(int X, int Z), int>();
        int FirstMissing(int x, int z)
        {
            var column = (x, z);
            if (!firstMissing.TryGetValue(column, out int missing))
            {
                int yy = 0;
                while (cells.ContainsKey((x, yy, z)))
                {
                    yy++;
                }

                firstMissing[column] = missing = yy;
            }

            return missing;
        }

        var owner = new Dictionary<(int X, int Y, int Z), int>();
        var bodyLevels = new List<Dictionary<(int X, int Z), int>>();
        foreach (var start in water)
        {
            if (owner.ContainsKey(start))
            {
                continue;
            }

            // one connected body: top water level per column, then the box
            // level every column of the body joins (same rule as WaterGeometry)
            int id = bodyLevels.Count;
            var tops = new Dictionary<(int X, int Z), int>();
            var queue = new Queue<(int X, int Y, int Z)>();
            owner[start] = id;
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                var (x, y, z) = queue.Dequeue();
                var column = (x, z);
                if (!tops.TryGetValue(column, out int oldTop) || y + 1 > oldTop)
                {
                    tops[column] = y + 1;
                }

                for (int dx = -1; dx <= 1; dx++)
                {
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        for (int dz = -1; dz <= 1; dz++)
                        {
                            if (Math.Abs(dx) + Math.Abs(dy) + Math.Abs(dz) != 1)
                            {
                                continue;
                            }

                            var next = (x + dx, y + dy, z + dz);
                            if (waterSet.Contains(next) && !owner.ContainsKey(next))
                            {
                                owner[next] = id;
                                queue.Enqueue(next);
                            }
                        }
                    }
                }
            }

            var assigned = new Dictionary<(int X, int Z), int>();
            var remaining = new HashSet<(int X, int Z)>(tops.Keys);
            while (remaining.Count > 0)
            {
                int level = 0;
                foreach (var column in remaining)
                {
                    level = Math.Max(level, tops[column]);
                }

                var seed = new HashSet<(int X, int Z)>();
                foreach (var column in remaining)
                {
                    if (tops[column] == level || FirstMissing(column.X, column.Z) >= level)
                    {
                        seed.Add(column);
                        assigned[column] = level;
                    }
                }

                remaining.ExceptWith(seed);
            }

            bodyLevels.Add(assigned);
        }

        var byColumn = new Dictionary<(int X, int Z), List<int>>();
        foreach (var cell in owner.Keys)
        {
            var column = (cell.X, cell.Z);
            if (!byColumn.TryGetValue(column, out List<int>? ys))
            {
                byColumn[column] = ys = new List<int>();
            }

            ys.Add(cell.Y);
        }

        // a body with one open surface keeps its basin level (covered columns
        // under a roof still share the opening level); a body with several
        // open surfaces (a lake falling into a lower basin through a cascade)
        // uses each run's own top, so the lower basin keeps its lower level
        var openLevels = new List<HashSet<int>>();
        for (int i = 0; i < bodyLevels.Count; i++)
        {
            openLevels.Add(new HashSet<int>());
        }

        var rawRuns = new Dictionary<(int X, int Z), List<(int Bottom, int Top, int Body)>>();
        foreach (var (column, ys) in byColumn)
        {
            ys.Sort();
            var runs = new List<(int Bottom, int Top, int Body)>();
            int start = ys[0];
            int prev = ys[0];
            for (int i = 1; i <= ys.Count; i++)
            {
                if (i < ys.Count && ys[i] == prev + 1)
                {
                    prev = ys[i];
                    continue;
                }

                int top = prev + 1;
                int id = owner[(column.X, prev, column.Z)];
                runs.Add((start, top, id));
                if (!cells.TryGetValue((column.X, top, column.Z), out Cell? above) || !above.IsFull)
                {
                    openLevels[id].Add(top);
                }

                if (i < ys.Count)
                {
                    start = prev = ys[i];
                }
            }

            rawRuns[column] = runs;
        }

        var groups = new Dictionary<string, HashSet<(int X, int Z)>>(StringComparer.Ordinal);
        var segments = new Dictionary<string, List<WaterSegment>>(StringComparer.Ordinal);
        foreach (var (column, raw) in rawRuns)
        {
            var runs = raw.Select(run => new WaterSegment(
                run.Bottom,
                openLevels[run.Body].Count == 1 ? bodyLevels[run.Body][column] : run.Top)).ToList();
            int topId = raw[^1].Body;
            int topLevel = bodyLevels[topId][column];
            bool exception = false;
            for (int y = 0; y < topLevel; y++)
            {
                if (!cells.ContainsKey((column.X, y, column.Z)))
                {
                    exception = true;
                    break;
                }

                if (owner.TryGetValue((column.X, y, column.Z), out int cellOwner) && cellOwner != topId)
                {
                    exception = true;
                    break;
                }
            }

            if (!exception)
            {
                continue;
            }

            string key = string.Join(",", runs.Select(run => $"{run.Bottom}>{run.Level}"));
            if (!groups.TryGetValue(key, out HashSet<(int X, int Z)>? columns))
            {
                groups[key] = columns = new HashSet<(int X, int Z)>();
                segments[key] = runs;
            }

            columns.Add(column);
        }

        var overrides = new List<WaterOverride>();
        foreach (var (key, columns) in groups)
        {
            overrides.AddRange(MergeRects(columns).Select(rect =>
                new WaterOverride(rect.U0, rect.V0, rect.U1, rect.V1, segments[key])));
        }

        return overrides
            .OrderBy(o => o.X1).ThenBy(o => o.Z1).ThenBy(o => o.X2).ThenBy(o => o.Z2).ToList();
    }

    /// <summary>Solid faces (water cells removed) plus the visible water planes.</summary>
    public static List<Face> ZoneFaces(
        IReadOnlyDictionary<(int X, int Y, int Z), Cell> cells,
        Project project,
        int? mergeSpan = null,
        bool splitLayers = false)
    {
        var (solid, _) = SplitWater(cells);
        HashSet<string> alpha = AlphaBlocks(project);
        int span = mergeSpan ?? 4096;
        var pathCells = new Dictionary<(int X, int Y, int Z), Cell>();
        var boxCells = new Dictionary<(int X, int Y, int Z), Cell>();
        foreach (var entry in solid)
        {
            if (entry.Value.Shape == "path")
            {
                pathCells[entry.Key] = entry.Value;
            }
            else
            {
                boxCells[entry.Key] = entry.Value;
            }
        }

        List<Face> faces = Mesher.BuildFaces(
            boxCells, project.Cull, project.Optimize, alpha, span, splitLayers);
        if (pathCells.Count > 0)
        {
            faces.AddRange(Mesher.BuildPathFaces(
                pathCells, solid, project.Cull, alpha, project.Optimize, span));
        }

        faces.AddRange(WaterGeometry(cells).Faces);
        if (faces.Count == 0)
        {
            throw new InvalidOperationException("no visible faces");
        }

        return faces;
    }

    /// <summary>Faces of one zone, in zone-local mesh units (the preview uses this).</summary>
    public static (List<Face> Faces, MeshStats Stats) CompileZone(
        Zone zone, Project project, bool preview = false)
    {
        Dictionary<(int X, int Y, int Z), Cell> cells = BuildCells(zone, project.Surface);
        List<Face> faces = ZoneFaces(cells, project, splitLayers: preview);
        MeshStats stats = StatsOf(faces, cells.Count);
        return (faces, stats);
    }

    /// <summary>Chunks of a zone: split so each mesh fits the s16 vertex budget.</summary>
    public static List<Chunk> ZoneChunks(Zone zone, Project project, double s16Limit = S16Limit)
    {
        double scale = project.Scale;
        Dictionary<(int X, int Y, int Z), Cell> cells = BuildCells(zone, project.Surface);
        double sx = zone.Size.X, sy = zone.Size.Y, sz = zone.Size.Z;
        double half = Math.Max(sx, Math.Max(sy, sz)) / 2.0 * scale;

        if (half <= s16Limit)
        {
            List<Face> faces = ZoneFaces(cells, project);
            return new List<Chunk> { MakeChunk("c0", faces, cells.Count) };
        }

        // merge must not cross chunk borders, otherwise one quad would span the map
        int maxBlocks = Math.Max(2, (int)(s16Limit / scale * 0.8));
        List<Face> allFaces = ZoneFaces(cells, project, mergeSpan: maxBlocks * Lattice);

        var groups = new Dictionary<(int X, int Y, int Z), List<Face>>();
        foreach (Face face in allFaces)
        {
            Vec3d centre = FaceCentre(face);
            var key = ((int)Math.Floor(centre.X / maxBlocks),
                       (int)Math.Floor(centre.Y / maxBlocks),
                       (int)Math.Floor(centre.Z / maxBlocks));
            if (!groups.TryGetValue(key, out List<Face>? group))
            {
                group = new List<Face>();
                groups[key] = group;
            }

            group.Add(face);
        }

        var outChunks = new List<Chunk>();
        foreach (var key in groups.Keys.OrderBy(k => k.X).ThenBy(k => k.Y).ThenBy(k => k.Z))
        {
            outChunks.Add(MakeChunk($"c{outChunks.Count}", groups[key], 0));
        }

        return outChunks;
    }

    /// <summary>Chunks of a level: translation nodes carry them, so no s16 limit here.</summary>
    public static List<Chunk> LevelChunks(Zone zone, Project project)
    {
        Dictionary<(int X, int Y, int Z), Cell> cells = BuildCells(zone, project.Surface);
        List<Face> faces = ZoneFaces(cells, project, mergeSpan: ChunkBlocks * Lattice);
        (double[] lo, double[] hi) = BboxBlocks(faces);
        if (Math.Max(hi[0] - lo[0], Math.Max(hi[1] - lo[1], hi[2] - lo[2])) <= ChunkBlocks)
        {
            return new List<Chunk> { MakeChunk("c0", faces, cells.Count) };
        }

        var groups = new Dictionary<(int X, int Y, int Z), List<Face>>();
        foreach (Face face in faces)
        {
            Vec3d centre = FaceCentre(face);
            var key = ((int)Math.Floor(centre.X / ChunkBlocks),
                       (int)Math.Floor(centre.Y / ChunkBlocks),
                       (int)Math.Floor(centre.Z / ChunkBlocks));
            if (!groups.TryGetValue(key, out List<Face>? group))
            {
                group = new List<Face>();
                groups[key] = group;
            }

            group.Add(face);
        }

        var outChunks = new List<Chunk>();
        foreach (var key in groups.Keys.OrderBy(k => k.X).ThenBy(k => k.Y).ThenBy(k => k.Z))
        {
            outChunks.Add(MakeChunk($"c{outChunks.Count}", groups[key], 0));
        }

        return outChunks;
    }

    public static List<string> TextureNames(IEnumerable<Face> faces) =>
        faces.Where(f => f.Layer != "hidden" && f.Tex != "none")
            .Select(f => f.Tex)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToList();

    /// <summary>Mesh counters used by the Compile button and the export report.</summary>
    public static MeshStats StatsOf(IReadOnlyCollection<Face> faces, int cells)
    {
        int visibleFaces = 0, tris = 0, alphaFaces = 0, merged = 0;
        var textures = new HashSet<string>(StringComparer.Ordinal);
        foreach (Face face in faces)
        {
            // collision-only faces (hidden cubes, stairslope wedge) are not drawn
            if (face.Layer == "hidden")
            {
                continue;
            }

            visibleFaces++;
            tris += Math.Max(0, face.Points.Length - 2);
            if (face.Layer == "alpha")
            {
                alphaFaces++;
            }

            if (face.Mergeable)
            {
                merged++;
            }

            textures.Add(face.Tex);
        }

        return new MeshStats
        {
            Faces = visibleFaces,
            Tris = tris,
            Verts = visibleFaces * 4,
            Textures = textures.Count,
            AlphaFaces = alphaFaces,
            Merged = merged,
            Cells = cells,
        };
    }

    /// <summary>Greedy merge of unit squares into (u0, v0, u1, v1) rectangles.</summary>
    public static List<(int U0, int V0, int U1, int V1)> MergeRects(
        IEnumerable<(int U, int V)> rects, int maxSpan = 4096)
    {
        var unique = new HashSet<(int U, int V)>(rects);
        var remaining = new HashSet<(int U, int V)>(unique);
        var output = new List<(int, int, int, int)>();
        foreach (var cell in unique.OrderBy(c => c.U).ThenBy(c => c.V))
        {
            if (!remaining.Contains(cell))
            {
                continue;
            }

            int u = cell.U, v = cell.V;
            int v1 = v;
            while (remaining.Contains((u, v1 + 1)) && v1 + 1 - v < maxSpan)
            {
                v1++;
            }

            int u1 = u;
            while (u1 + 1 - u < maxSpan)
            {
                bool all = true;
                for (int vv = v; vv <= v1; vv++)
                {
                    if (!remaining.Contains((u1 + 1, vv)))
                    {
                        all = false;
                        break;
                    }
                }

                if (!all)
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

    private static Chunk MakeChunk(string name, List<Face> faces, int cells)
    {
        (double[] lo, double[] hi) = BboxBlocks(faces);
        var anchor = new Vec3d(
            Math.Round((lo[0] + hi[0]) / 2.0, 3),
            Math.Round((lo[1] + hi[1]) / 2.0, 3),
            Math.Round((lo[2] + hi[2]) / 2.0, 3));
        return new Chunk(name, anchor, faces, cells);
    }

    private static (double[] Lo, double[] Hi) BboxBlocks(IEnumerable<Face> faces)
    {
        var lo = new[] { 1e18, 1e18, 1e18 };
        var hi = new[] { -1e18, -1e18, -1e18 };
        foreach (Face face in faces)
        {
            double units = face.UnitsPerBlock;
            foreach (Vec3i point in face.Points)
            {
                double[] values = { point.X / units, point.Y / units, point.Z / units };
                for (int i = 0; i < 3; i++)
                {
                    lo[i] = Math.Min(lo[i], values[i]);
                    hi[i] = Math.Max(hi[i], values[i]);
                }
            }
        }

        return (lo, hi);
    }

    private static Vec3d FaceCentre(Face face)
    {
        double n = face.Points.Length;
        double units = face.UnitsPerBlock;
        return new Vec3d(
            face.Points.Sum(p => p.X) / n / units,
            face.Points.Sum(p => p.Y) / n / units,
            face.Points.Sum(p => p.Z) / n / units);
    }
}
