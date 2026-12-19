using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using MCintoSM64.Core.Blocks;
using MCintoSM64.Core.Mesh;
using MCintoSM64.Core.Models;
using MCintoSM64.Core.Imaging;
using MCintoSM64.Core.Render;
using SkiaSharp;

namespace MCintoSM64.Core.Export;

public sealed record ExportReport(
    string ModDir,
    IReadOnlyList<string> Files,
    IReadOnlyList<string> Warnings);

/// <summary>
/// Project -> mod folder: one real SM64 level per zone, plus <c>main.lua</c>
/// and <c>commands.txt</c>. The engine compiles the generated C sources at
/// load time, so the editor never writes DynOS binaries.
/// </summary>
public static class ModExporter
{
    private static readonly string[] SkyboxBackgroundNames =
    {
        "BACKGROUND_OCEAN_SKY", "BACKGROUND_FLAMING_SKY",
        "BACKGROUND_UNDERWATER_CITY", "BACKGROUND_BELOW_CLOUDS",
        "BACKGROUND_SNOW_MOUNTAINS", "BACKGROUND_DESERT",
        "BACKGROUND_HAUNTED", "BACKGROUND_GREEN_SKY",
        "BACKGROUND_ABOVE_CLOUDS", "BACKGROUND_PURPLE_SKY",
    };

    /// <summary>Every problem the UI should confirm before writing a mod.</summary>
    public static IReadOnlyList<string> Preflight(Project project) =>
        LevelObjects.Preflight(project.Zones.Where(z => z.HasStructure));

    /// <summary>
    /// Write the mod folder. <paramref name="outputDir"/> may be the parent
    /// folder (<c>&lt;outputDir&gt;/&lt;slug&gt;/</c> is created) or the mod
    /// folder itself (it already holds <c>main.lua</c>).
    /// </summary>
    public static ExportReport Export(
        Project project,
        string outputDir,
        Func<string, string>? translate = null,
        CoinGroundSettings coinGround = default)
    {
        string slug = Slugify(project.Name);
        double scale = project.Scale;

        List<Zone> zones = project.Zones.Where(z => z.HasStructure).ToList();
        if (zones.Count == 0)
        {
            throw new InvalidOperationException("no structure loaded");
        }

        project.DedupeZoneNames();
        project.ResolveStartZone();

        string assetsDir = ResolveAssetsDir(project.AssetsDir);
        var warnings = new List<string>();
        List<int> courses = AssignCourses(zones, warnings);

        // Option B needs one hub: it replaces the castle grounds, the level
        // the engine uses for the start and the game over. Extra level zones
        // beyond the 15 courses stay new levels (level_register + a constant
        // 0xF1 hub destination in their script).
        int hubCount = zones.Count(z => z.IsHub);
        if (hubCount == 0)
        {
            throw new InvalidOperationException(
                "option B needs one hub zone with a structure: the hub replaces the castle " +
                "grounds and is the level the game starts in");
        }

        if (hubCount > 1)
        {
            throw new InvalidOperationException(
                "option B supports one hub zone only: two zones cannot both replace the " +
                "castle grounds");
        }

        var replacements = new VanillaLevel?[zones.Count];
        var folders = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < zones.Count; i++)
        {
            VanillaLevel? replacement = zones[i].IsHub
                ? VanillaLevels.Hub
                : zones[i].IsBonus
                    ? VanillaLevels.ForBonusCourse(courses[i])
                    : VanillaLevels.ForCourse(courses[i]);
            if (replacement is not null && !folders.Add(replacement.Folder))
            {
                throw new InvalidOperationException(
                    $"two zones would replace the same vanilla level '{replacement.Folder}'");
            }

            replacements[i] = replacement;
        }

        var plan = new List<LevelPlanEntry>();
        for (int i = 0; i < zones.Count; i++)
        {
            Zone zone = zones[i];
            List<Chunk> chunks = ZoneCompiler.LevelChunks(zone, project);
            (Vec3d lo, Vec3d hi) = BboxBlocks(chunks.SelectMany(c => c.Faces));
            var centre = new Vec3d(
                Math.Round((lo.X + hi.X) / 2.0, 3),
                Math.Round((lo.Y + hi.Y) / 2.0, 3),
                Math.Round((lo.Z + hi.Z) / 2.0, 3));

            double topY = chunks.SelectMany(c => c.Faces)
                .SelectMany(f => f.Points.Select(p => p.Y / (double)f.UnitsPerBlock))
                .DefaultIfEmpty(zone.Size.Y).Max();
            double span = LevelSpan(zone, chunks, centre, scale, topY);
            if (span > LevelObjects.S16Limit)
            {
                int maxScale = (int)(scale * LevelObjects.S16Limit / span);
                throw new InvalidOperationException(
                    $"zone '{zone.Name}' is too big for a real SM64 level at scale {project.Scale}: " +
                    $"the level is limited to +-{LevelObjects.S16Limit} units. Lower the scale to " +
                    $"{maxScale} or split the structure.");
            }

            (Dictionary<int, int> acts, List<string> actNames) = LevelObjects.ZoneStarSlots(zone, warnings);
            (double spawnX, double spawnY, double spawnZ, int spawnYaw) = ZoneSpawn(zone, topY);
            (int sx, int sy, int sz) = LevelObjects.LevelPoint(spawnX, spawnY, spawnZ, scale, centre);
            double deathY = ZoneDeathY(chunks, centre, scale);
            int zoneIndex = project.Zones.IndexOf(zone);
            VanillaLevel? replacement = replacements[i];
            string levelName = replacement?.Folder ?? $"{slug}_z{zoneIndex}";
            string levelConst = replacement?.LevelConst ?? string.Empty;
            plan.Add(new LevelPlanEntry(
                zoneIndex, zone, chunks, centre, scale, courses[i], acts, actNames,
                sx, sy, sz, spawnYaw, deathY, levelName, levelConst));
        }

        // The engine boots in the hub (the replaced castle grounds). The start
        // zone is the hub by default; if the project chose another zone, the
        // Lua keeps one warp for that exception.
        int hubIndex = plan.FindIndex(p => p.Zone.IsHub);
        if (hubIndex < 0)
        {
            throw new InvalidOperationException(
                "the hub zone has no structure: option B cannot replace the castle grounds");
        }

        int projectStart = project.StartZoneIndex();
        Zone startZone = project.Zones[projectStart];
        int startIndex = plan.FindIndex(p => ReferenceEquals(p.Zone, startZone));
        if (startIndex < 0)
        {
            startIndex = hubIndex;
            LevelObjects.Warn(warnings,
                $"start zone '{startZone.Name}' is not exported; starting in '{plan[hubIndex].Zone.Name}'");
        }

        project.StartZone = projectStart;

        List<string> allNames = plan
            .SelectMany(p => p.Chunks)
            .SelectMany(c => ZoneCompiler.TextureNames(c.Faces))
            .Distinct()
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToList();

        TextureBank bank = TextureBank.Load(assetsDir, allNames);
        if (project.Textures && bank.Missing.Count > 0)
        {
            throw new InvalidOperationException(
                "missing Minecraft textures for the textured export: "
                + string.Join(", ", bank.Missing.Take(6)));
        }

        // Every zone can pick its own leaves, grass and grass_block colours:
        // bake the averages and tint tables per distinct setting before the
        // shared texture sizes are halved.
        var tintData = new Dictionary<BlockTints, Dictionary<string, (byte R, byte G, byte B)>>();
        foreach (BlockTints tints in plan.Select(p => p.Zone.Tints).Distinct())
        {
            Dictionary<string, (byte R, byte G, byte B)> zoneColours = bank.AveragesFor(tints);
            zoneColours.TryAdd("water_still", (56, 116, 190));
            tintData[tints] = zoneColours;
        }

        // Decide every texture size once, before any zone is written: a texture
        // halved for one zone keeps the same resolution in every other zone.
        if (project.Textures)
        {
            FitTextureSizes(plan, bank, warnings);
        }

        string root = Path.GetFullPath(outputDir);
        string modDir = Path.GetFileName(root).Equals(slug, StringComparison.OrdinalIgnoreCase)
                        || File.Exists(Path.Combine(root, "main.lua"))
            ? root
            : Path.Combine(root, slug);
        Directory.CreateDirectory(modDir);

        var keepLevels = new HashSet<string>(plan.Select(p => p.LevelName), StringComparer.Ordinal);
        CleanOldOutput(modDir, slug, keepLevels);

        var files = new List<string>();

        void Write(string relative, string text)
        {
            string path = Path.Combine(modDir, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text, new UTF8Encoding(false));
            files.Add(path);
        }

        double radius = Math.Max(64.0, scale * 1.25);
        double height = Math.Max(160.0, scale * 2.5);
        string markerModel = LevelObjects.TpMarkerModel;

        // Option C resolves every teleporter before any script is written: the
        // hub's per-course entry nodes must be known when a course points its
        // 0xF1 at them, and that course may come before the hub in the plan.
        var warpsByIndex = new List<List<WarpInfo>>(plan.Count);
        for (int i = 0; i < plan.Count; i++)
        {
            warpsByIndex.Add(BuildWarps(plan[i], plan, project, markerModel, warnings));
        }

        (List<HubEntry> hubEntries, Dictionary<int, int> hubEntryByCourse) =
            BuildHubEntries(plan[hubIndex], warpsByIndex[hubIndex], plan, warnings);
        // Mr. I's iris needs a fenced redirect when another model (moneybag)
        // keeps the vanilla 0x66 slot and the iris is loaded in a free slot
        bool irisAlias = false;

        for (int planIndex = 0; planIndex < plan.Count; planIndex++)
        {
            LevelPlanEntry entry = plan[planIndex];
            Zone zone = entry.Zone;
            string lvl = entry.LevelName;
            string levelDir = Path.Combine("levels", lvl);

            // re-export: drop the previous generated sources of this level
            string stale = Path.Combine(modDir, levelDir);
            if (Directory.Exists(stale))
            {
                foreach (string old in Directory.EnumerateFiles(stale, "*", SearchOption.AllDirectories))
                {
                    string ext = Path.GetExtension(old).ToLowerInvariant();
                    if (ext is ".c" or ".h" or ".png" or ".lvl")
                    {
                        File.Delete(old);
                    }
                }
            }

            // DynOS caches the compiled level next to the source folder
            string compiled = Path.Combine(modDir, "levels", $"level_{lvl}_entry.lvl");
            if (File.Exists(compiled))
            {
                try
                {
                    File.Delete(compiled);
                }
                catch (IOException)
                {
                    LevelObjects.Warn(warnings, $"could not remove stale compiled level {compiled}");
                }
            }

            var infos = new List<ChunkInfo>();
            var usedTex = new List<string>();
            foreach (Chunk chunk in entry.Chunks)
            {
                string mesh = $"{lvl}_{chunk.Name}";
                // Same rule as the model: the geo cannot disagree with it.
                (bool opaque, bool cutout, bool blend) =
                    LevelCExporter.Passes(chunk.Faces, project.Textures);
                infos.Add(new ChunkInfo(
                    mesh,
                    (int)Math.Round((chunk.Anchor.X - entry.Centre.X) * entry.Scale),
                    (int)Math.Round((chunk.Anchor.Y - entry.Centre.Y) * entry.Scale),
                    (int)Math.Round((chunk.Anchor.Z - entry.Centre.Z) * entry.Scale),
                    opaque,
                    cutout,
                    blend));
                foreach (string name in ZoneCompiler.TextureNames(chunk.Faces))
                {
                    if (!usedTex.Contains(name))
                    {
                        usedTex.Add(name);
                    }
                }
            }

            // a custom skybox is independent of the block materials: the level
            // geo points at its own 80-entry texture list
            List<TextureImage> skyTiles = zone.Skybox == Zone.SkyboxCustom && zone.SkyboxBytes.Length > 0
                ? BlockTextures.SkyboxTiles(zone.SkyboxBytes)
                : new List<TextureImage>();

            string modelText = EmitLevelModelWithRetry(
                lvl, zone, entry.Chunks, entry.Scale, entry.Centre, project.Textures,
                tintData[zone.Tints], bank, warnings);
            if (skyTiles.Count > 0)
            {
                modelText += LevelCExporter.EmitSkyboxModel(lvl, skyTiles.Count);
            }

            Write(Path.Combine(levelDir, "model.inc.c"), modelText);

            SkyboxBackground background = zone.Skybox switch
            {
                Zone.SkyboxNone => new SkyboxBackground(Color: 0x0001),
                Zone.SkyboxCustom when skyTiles.Count > 0 =>
                    new SkyboxBackground(PtrList: lvl + "_sky_ptrlist"),
                Zone.SkyboxCustom => new SkyboxBackground(Color: 0x7E3F),
                >= 0 and <= 9 => new SkyboxBackground(EnumName: SkyboxBackgroundNames[zone.Skybox]),
                _ => new SkyboxBackground(EnumName: "BACKGROUND_OCEAN_SKY"),
            };

            Write(Path.Combine(levelDir, "areas", "1", "geo.inc.c"),
                LevelCExporter.EmitLevelGeo(lvl, infos, background));
            Write(Path.Combine(levelDir, "geo.c"), LevelCExporter.EmitLevelGeoC(lvl));

            bool hasCollision = project.Collision;
            Write(Path.Combine(levelDir, "leveldata.c"),
                LevelCExporter.EmitLevelDataC(lvl, hasCollision));
            Write(Path.Combine(levelDir, "areas", "1", "macro.inc.c"),
                LevelCExporter.EmitEmptyMacro(lvl));

            // a bhvWarpPipe object loads the vanilla hollow pipe collision
            // itself (no exporter box, or the box closes the pipe mouth). Only
            // a pipe that keeps the Lua trigger (new level destination) needs
            // the tube in the level collision; a skipped warp gets nothing.
            var luaPipes = new HashSet<PlacedObject>();
            foreach (WarpInfo warp in warpsByIndex[planIndex])
            {
                if (warp.Pipe && !warp.Vanilla && warp.Source is not null)
                {
                    luaPipes.Add(warp.Source);
                }
            }

            // water is a volume: its plane is not collision, it becomes a water box
            List<Face> collisionFaces = CollisionFaces(entry.Chunks)
                .Concat(DeathPlane(entry.Chunks, entry.Scale, entry.Centre))
                .Concat(LevelObjects.SolidColliders(zone, entry.Scale, entry.Centre, luaPipes))
                .ToList();
            if (zone.WorldLimit)
            {
                collisionFaces.AddRange(BoundsWalls(entry.Chunks, entry.Scale, entry.Centre));
            }

            var waterBoxes = new List<WaterBox>();
            if (hasCollision)
            {
                Dictionary<(int X, int Y, int Z), Cell> cells =
                    ZoneCompiler.BuildCells(zone, project.Surface);
                List<WaterBox> raw = ZoneCompiler.WaterGeometry(cells).Boxes;
                if (raw.Count > LevelObjects.MaxWaterBoxes)
                {
                    LevelObjects.Warn(warnings,
                        $"zone '{zone.Name}': {raw.Count} water volumes, the engine reads only " +
                        $"{LevelObjects.MaxWaterBoxes} per area");
                }

                foreach (WaterBox box in raw.Take(LevelObjects.MaxWaterBoxes))
                {
                    waterBoxes.Add(ToEngineWaterBox(box, entry.Scale, entry.Centre));
                }

                Write(Path.Combine(levelDir, "areas", "1", "collision.inc.c"),
                    LevelCExporter.EmitLevelCollision(
                        lvl, collisionFaces, entry.Scale, entry.Centre, project.Surface, waterBoxes));
            }

            Write(Path.Combine(levelDir, "header.h"),
                LevelCExporter.EmitLevelHeader(lvl, hasCollision));

            List<WarpInfo> warps = warpsByIndex[planIndex];

            CoinGrounder? coinGrounder = CoinGrounder.Create(zone, project.Surface, coinGround);
            var content = LevelObjects.ZoneContentObjects(
                zone, entry.Scale, entry.Centre, entry.Acts, warnings, coinGrounder);
            var kinds = zone.Objects.Select(o => o.Kind).ToList();
            kinds.AddRange(Enumerable.Repeat("teleporter", warps.Count));
            List<string> extraModels = LevelObjects.ExtraModels(zone, project);
            List<(string Model, string Geo)> loads =
                LevelObjects.ModelLoads(content, kinds, markerModel, extraModels);
            irisAlias |= loads.Any(l => l.Geo == "mr_i_iris_geo"
                && l.Model.StartsWith("0x", StringComparison.Ordinal));

            int course = entry.IsVanilla ? entry.Course : 0;
            Write(Path.Combine(levelDir, "script.c"),
                LevelCExporter.EmitLevelScript(
                    lvl,
                    (entry.SpawnX, entry.SpawnY, entry.SpawnZ, entry.SpawnYaw),
                    warps, content, markerModel, hasCollision, loads,
                    selfLevel: entry.IsVanilla ? entry.LevelConst : "0",
                    hubLevel: VanillaLevels.Hub.LevelConst,
                    course: course,
                    hubEntryNode: entry.IsVanilla && entry.Course > 0
                        && hubEntryByCourse.TryGetValue(entry.Course, out int hubNode)
                        ? hubNode
                        : 0x0A,
                    hubEntries: ReferenceEquals(entry.Zone, plan[hubIndex].Zone)
                        ? hubEntries
                        : null));

            if (project.Textures)
            {
                List<string> sorted = usedTex.Distinct().OrderBy(n => n, StringComparer.Ordinal).ToList();
                for (int i = 0; i < sorted.Count; i++)
                {
                    string path = Path.Combine(modDir, levelDir, $"tex_{i:00}.rgba16.png");
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    if (!bank.SavePng(sorted[i], path, zone.Tints))
                    {
                        throw new InvalidOperationException($"no texture image for '{sorted[i]}'");
                    }

                    files.Add(path);
                }
            }

            // sky tiles are 32x32 and always written, even with block textures off
            for (int i = 0; i < skyTiles.Count; i++)
            {
                string path = Path.Combine(modDir, levelDir, $"sky_{i:00}.rgba16.png");
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                using SKBitmap tile = Bitmap.FromTextureImage(skyTiles[i]);
                if (!Bitmap.SavePng(tile, path))
                {
                    throw new InvalidOperationException($"could not write skybox tile '{path}'");
                }

                files.Add(path);
            }
        }

        Write("main.lua", LuaWriter.Mod(
            project, slug, plan, hubIndex, startIndex, radius, height, warnings, irisAlias, coinGround));
        Write("levels/.mcintosm64_levels", string.Join('\n', keepLevels.OrderBy(name => name, StringComparer.Ordinal)) + "\n");
        Write("commands.txt", LuaWriter.Commands(plan, slug));

        return new ExportReport(modDir, files, warnings);
    }

    /// <summary>
    /// Halve the textures whose faces overflow the s16 UV range, for the
    /// whole plan, before any model is emitted. One block still maps to one
    /// full texture, so a smaller texture gives proportionally smaller UVs.
    /// </summary>
    private static void FitTextureSizes(
        IReadOnlyList<LevelPlanEntry> plan,
        TextureBank bank,
        List<string> warnings)
    {
        var targets = new Dictionary<string, int>(StringComparer.Ordinal);
        var zones = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (LevelPlanEntry entry in plan)
        {
            foreach (Chunk chunk in entry.Chunks)
            {
                foreach (Face face in chunk.Faces)
                {
                    if (face.Layer == "hidden" || string.IsNullOrEmpty(face.Tex)
                        || face.Tex == "none" || LevelCExporter.Pass(face, true) == LevelCExporter.FacePass.None)
                    {
                        continue;
                    }

                    string tex = face.Tex;
                    int current = targets.TryGetValue(tex, out int target) ? target : bank.SizeOf(tex);
                    int size = current;
                    while (size > 1 && !LevelCExporter.UvFits(face, size))
                    {
                        size /= 2;
                    }

                    if (size < current)
                    {
                        targets[tex] = size;
                        if (!zones.ContainsKey(tex))
                        {
                            zones[tex] = entry.Zone.Name;
                        }
                    }
                }
            }
        }

        foreach (var (tex, target) in targets.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            if (!bank.Has(tex))
            {
                continue;
            }

            int oldSize = bank.SizeOf(tex);
            while (bank.SizeOf(tex) > target && bank.Halve(tex))
            {
            }

            int newSize = bank.SizeOf(tex);
            if (newSize < oldSize)
            {
                LevelObjects.Warn(warnings,
                    $"zone '{zones[tex]}': texture '{tex}' UVs overflow the 16-bit range; " +
                    $"texture divided by 2 ({oldSize}x{oldSize} -> {newSize}x{newSize}) and export retried");
            }
        }
    }

    /// <summary>
    /// Emit the level model; if one texture's UVs still overflow the s16
    /// range, halve that texture, warn and retry. FitTextureSizes handles the
    /// normal case; this is the safety net.
    /// </summary>
    private static string EmitLevelModelWithRetry(
        string lvl,
        Zone zone,
        IReadOnlyList<Chunk> chunks,
        double scale,
        Vec3d centre,
        bool textures,
        IReadOnlyDictionary<string, (byte R, byte G, byte B)> colours,
        TextureBank bank,
        List<string> warnings)
    {
        while (true)
        {
            try
            {
                return LevelCExporter.EmitLevelModel(
                    lvl, chunks, scale, centre, textures, colours, BlockTextures.TexSize, bank.Sizes);
            }
            catch (LevelCExporter.TextureUvOverflowException overflow)
            {
                int oldSize = bank.SizeOf(overflow.Texture);
                if (!bank.Halve(overflow.Texture))
                {
                    throw new InvalidOperationException(
                        $"zone '{zone.Name}': texture '{overflow.Texture}' is still outside the signed " +
                        $"16-bit vertex range at {oldSize}x{oldSize} (chunk '{overflow.Chunk}', " +
                        $"{overflow.Axis} {overflow.Value}): lower the scale or split the build" +
                        " (SM64 vertices are s16)", overflow);
                }

                int newSize = bank.SizeOf(overflow.Texture);
                LevelObjects.Warn(warnings,
                    $"zone '{zone.Name}': texture '{overflow.Texture}' UVs overflow the 16-bit range; " +
                    $"texture divided by 2 ({oldSize}x{oldSize} -> {newSize}x{newSize}) and export retried");
            }
        }
    }

    // ---------------------------------------------------------------------
    // plan helpers
    // ---------------------------------------------------------------------

    public static string Slugify(string name, int maxLength = 20)
    {
        string slug = Regex.Replace(name ?? string.Empty, "[^A-Za-z0-9_]+", "_").Trim('_').ToLowerInvariant();
        if (slug.Length == 0)
        {
            slug = "build";
        }

        if (char.IsDigit(slug[0]))
        {
            slug = "m_" + slug;
        }

        return slug.Length > maxLength ? slug[..maxLength] : slug;
    }

    private static List<int> AssignCourses(IReadOnlyList<Zone> zones, List<string> warnings)
    {
        var courses = new List<int>();
        int nextCourse = 1;
        int nextBonus = 0;
        int extras = 0;
        int bonusExtras = 0;
        foreach (Zone zone in zones)
        {
            if (zone.IsHub)
            {
                courses.Add(0);
            }
            else if (zone.IsBonus)
            {
                // secret courses 19..24: their stars go to their own save slot
                // and count as castle secret stars in the pause menu
                if (nextBonus < VanillaLevels.BonusCourses.Count)
                {
                    courses.Add(VanillaLevels.BonusCourses[nextBonus].Course);
                    nextBonus++;
                }
                else
                {
                    courses.Add(0);
                    bonusExtras++;
                }
            }
            else if (nextCourse <= LevelObjects.CourseSlots)
            {
                courses.Add(nextCourse);
                nextCourse++;
            }
            else
            {
                courses.Add(0);
                extras++;
            }
        }

        if (extras > 0)
        {
            LevelObjects.Warn(warnings,
                $"{extras} level zone(s) beyond the {LevelObjects.CourseSlots} course slots " +
                "stay on COURSE_NONE (no coin counter, no star save)");
        }

        if (bonusExtras > 0)
        {
            LevelObjects.Warn(warnings,
                $"{bonusExtras} bonus zone(s) beyond the {VanillaLevels.BonusCourses.Count} " +
                "secret course slots become new levels on COURSE_NONE (stars use the shared " +
                "castle secret star flags, without a per-zone slot)");
        }

        return courses;
    }

    /// <summary>Block-unit water box -> engine-unit collision box, surface lowered by 1/16 block.</summary>
    public static WaterBox ToEngineWaterBox(WaterBox box, double scale, Vec3d centre) => new(
        (int)Math.Round((box.X1 - centre.X) * scale),
        (int)Math.Round((box.Z1 - centre.Z) * scale),
        (int)Math.Round((box.X2 - centre.X) * scale),
        (int)Math.Round((box.Z2 - centre.Z) * scale),
        (int)Math.Round((ZoneCompiler.LoweredWaterLevel(box.Y) - centre.Y) * scale));

    public static (Vec3d Lo, Vec3d Hi) BboxBlocks(IEnumerable<Face> faces)
    {
        double lox = double.MaxValue, loy = double.MaxValue, loz = double.MaxValue;
        double hix = double.MinValue, hiy = double.MinValue, hiz = double.MinValue;
        foreach (Face face in faces)
        {
            double units = face.UnitsPerBlock;
            foreach (Vec3i point in face.Points)
            {
                double x = point.X / units, y = point.Y / units, z = point.Z / units;
                lox = Math.Min(lox, x);
                loy = Math.Min(loy, y);
                loz = Math.Min(loz, z);
                hix = Math.Max(hix, x);
                hiy = Math.Max(hiy, y);
                hiz = Math.Max(hiz, z);
            }
        }

        if (lox > hix)
        {
            return (new Vec3d(0, 0, 0), new Vec3d(0, 0, 0));
        }

        return (new Vec3d(lox, loy, loz), new Vec3d(hix, hiy, hiz));
    }

    private static (double X, double Y, double Z) FaceCentre(Face face)
    {
        double n = face.Points.Length;
        double units = face.UnitsPerBlock;
        return (face.Points.Sum(p => p.X) / n / units,
                face.Points.Sum(p => p.Y) / n / units,
                face.Points.Sum(p => p.Z) / n / units);
    }

    private static double LevelSpan(
        Zone zone, IReadOnlyList<Chunk> chunks, Vec3d centre, double scale, double topY)
    {
        double worst = 0;
        foreach (Chunk chunk in chunks)
        {
            foreach (Face face in chunk.Faces)
            {
                double units = face.UnitsPerBlock;
                foreach (Vec3i point in face.Points)
                {
                    worst = Math.Max(worst, Math.Abs((point.X / units - centre.X) * scale));
                    worst = Math.Max(worst, Math.Abs((point.Y / units - centre.Y) * scale));
                    worst = Math.Max(worst, Math.Abs((point.Z / units - centre.Z) * scale));
                }
            }
        }

        (double sx, double sy, double sz, _) = ZoneSpawn(zone, topY);
        worst = Math.Max(worst, Math.Abs((sx - centre.X) * scale));
        worst = Math.Max(worst, Math.Abs((sy - centre.Y) * scale));
        worst = Math.Max(worst, Math.Abs((sz - centre.Z) * scale));
        foreach (PlacedObject obj in zone.Objects)
        {
            worst = Math.Max(worst, Math.Abs((obj.X - centre.X) * scale));
            worst = Math.Max(worst, Math.Abs((obj.Y - centre.Y) * scale));
            worst = Math.Max(worst, Math.Abs((obj.Z - centre.Z) * scale));
        }

        return worst;
    }

    /// <summary>
    /// Teleporters of one zone. A destination that is a replaced course or the
    /// hub becomes an engine warp node and a bhvWarp/bhvWarpPipe (option C); a
    /// new level keeps the Lua trigger, because its number is only known at
    /// runtime. The returned positions are level-local units.
    /// </summary>
    private static List<WarpInfo> BuildWarps(
        LevelPlanEntry entry,
        IReadOnlyList<LevelPlanEntry> plan,
        Project project,
        string markerModel,
        List<string> warnings)
    {
        Zone zone = entry.Zone;
        var warps = new List<WarpInfo>();
        int nextNode = 0x10;
        foreach (PlacedObject obj in zone.Objects)
        {
            if (!ProjectNames.IsWarp(obj.Kind))
            {
                continue;
            }

            Zone? targetZone = obj.Target >= 0 && obj.Target < project.Zones.Count
                ? project.Zones[obj.Target]
                : null;
            if (targetZone is null || ReferenceEquals(targetZone, zone))
            {
                LevelObjects.Warn(warnings,
                    $"zone '{zone.Name}': {obj.Kind} without a valid destination skipped");
                continue;
            }

            int targetIndex = -1;
            for (int i = 0; i < plan.Count; i++)
            {
                if (ReferenceEquals(plan[i].Zone, targetZone))
                {
                    targetIndex = i;
                    break;
                }
            }

            if (targetIndex < 0)
            {
                LevelObjects.Warn(warnings,
                    $"zone '{zone.Name}': teleporter destination '{targetZone.Name}' has no structure; skipped");
                continue;
            }

            LevelPlanEntry target = plan[targetIndex];
            bool vanilla = target.IsVanilla && target.LevelConst.Length > 0;
            if (vanilla && nextNode > 0x7F)
            {
                LevelObjects.Warn(warnings,
                    $"zone '{zone.Name}': more than 112 engine warps, the next teleporter stays a Lua trigger");
                vanilla = false;
            }

            int node = 0;
            if (vanilla)
            {
                node = nextNode++;
            }

            bool pipe = obj.Kind == ProjectNames.WarpPipeKind;
            double floorY = LevelObjects.FloorNear(zone.Structure, obj.X, obj.Z, obj.Y) ?? obj.Y;
            // an engine warp sits on the floor, where Mario's hitbox can reach
            // it; the Lua ring keeps its marker height
            double tpY = vanilla || pipe
                ? floorY
                : MarkerLevelY(zone, obj.X, obj.Z, obj.Y, obj.Kind);
            (int x, int y, int z) = LevelObjects.LevelPoint(obj.X, tpY, obj.Z, entry.Scale, entry.Centre);
            string model = pipe ? "MODEL_BITS_WARP_PIPE" : markerModel;
            int yaw = ((obj.Facing % 360) + 360) % 360;
            warps.Add(new WarpInfo(
                x, y, z, targetIndex, model, pipe,
                vanilla, vanilla ? target.LevelConst : "0", yaw, node, obj));
        }

        return warps;
    }

    /// <summary>
    /// Option C hub spawn nodes: one per replaced course that a hub teleporter
    /// leads to. The marker sits 140 units behind a teleporter (220 behind a
    /// pipe: its vanilla solid collision has a 154-unit outer radius, so 140
    /// would be inside the wall), on the floor at that back point,
    /// MarkerHeight above it like the 0x0A spawn. Its yaw is stored in SM64
    /// angle units. A second teleporter to the same course warns: the first
    /// one already defined the course entry.
    /// </summary>
    public static (List<HubEntry> Entries, Dictionary<int, int> ByCourse) BuildHubEntries(
        LevelPlanEntry hub,
        IReadOnlyList<WarpInfo> hubWarps,
        IReadOnlyList<LevelPlanEntry> plan,
        List<string> warnings)
    {
        var entries = new List<HubEntry>();
        var byCourse = new Dictionary<int, int>();
        foreach (WarpInfo warp in hubWarps)
        {
            if (!warp.Vanilla)
            {
                continue;
            }

            LevelPlanEntry target = plan[warp.Target];
            if (!target.IsVanilla || target.Course <= 0)
            {
                continue;
            }

            if (byCourse.TryGetValue(target.Course, out int firstNode))
            {
                LevelObjects.Warn(warnings,
                    $"hub '{hub.Zone.Name}': more than one teleporter leads to " +
                    $"'{target.LevelName}' (course {target.Course}); the course entry stays " +
                    $"node 0x{firstNode:X2}, set by the first teleporter");
                continue;
            }

            // One node per course, away from the teleporter trigger so a
            // returning Mario does not immediately warp back out.
            int node = 0x80 + target.Course;
            byCourse[target.Course] = node;

            double angle = warp.Yaw * Math.PI / 180.0;
            // a pipe is solid: clear its 154-unit collision plus Mario's radius
            double back = warp.Pipe ? 220.0 : 140.0;
            int backX = warp.X - (int)Math.Round(Math.Sin(angle) * back);
            int backZ = warp.Z - (int)Math.Round(Math.Cos(angle) * back);

            // The back point can stand on another block (a stair, a ledge):
            // take the floor there, not the teleporter's floor, then lift the
            // marker like the 0x0A spawn.
            double bx = backX / hub.Scale + hub.Centre.X;
            double bz = backZ / hub.Scale + hub.Centre.Z;
            double by = warp.Y / hub.Scale + hub.Centre.Y;
            List<double> floors = LevelObjects.FloorLevels(hub.Zone.Structure, bx, bz);
            double top;
            if (hub.Zone.Structure is null)
            {
                top = by;
            }
            else
            {
                if (floors.Count == 0)
                {
                    throw new InvalidOperationException(
                        $"hub entry in zone '{hub.Zone.Name}' has no floor at the back point " +
                        $"of the teleporter to '{target.LevelName}'; move the teleporter");
                }

                // the highest floor at or below the teleporter; on a step up,
                // the lowest floor above it.
                double? below = floors.Where(f => f <= by + 1e-6)
                    .Select(f => (double?)f).Max();
                top = SafeFloorY(hub.Zone, bx, bz, below ?? floors.Min(), "hub entry");
            }

            int y = (int)Math.Round((top + LevelObjects.MarkerHeight - hub.Centre.Y) * hub.Scale);

            entries.Add(new HubEntry(node, backX, y, backZ, LevelObjects.Sm64Angle(warp.Yaw + 180)));
        }

        return (entries, byCourse);
    }

    private static double ZoneDeathY(IReadOnlyList<Chunk> chunks, Vec3d centre, double scale)
    {
        double low = double.MaxValue;
        foreach (Chunk chunk in chunks)
        {
            foreach (Face face in chunk.Faces)
            {
                if (face.NoCollision)
                {
                    continue;
                }

                double units = face.UnitsPerBlock;
                foreach (Vec3i point in face.Points)
                {
                    low = Math.Min(low, point.Y / units);
                }
            }
        }

        if (low == double.MaxValue)
        {
            return -20 * scale;
        }

        // keep the same floor as DeathPlane, so the Lua chill bully limit
        // stays above the exported collision death plane
        double deathY = Math.Round((low - centre.Y) * scale - 20 * scale, 2);
        return Math.Max(deathY, Math.Round(-LevelObjects.S16Limit * 0.85, 2));
    }

    // ---------------------------------------------------------------------
    // spawn and marker heights
    // ---------------------------------------------------------------------

    private static (double X, double Y, double Z, int Yaw) ZoneSpawn(Zone zone, double? topY)
    {
        PlacedObject? spawn = zone.Objects.FirstOrDefault(o => o.Kind == "spawn");
        (int sx, int sy, int sz) = zone.Size;
        if (spawn is not null)
        {
            double? air = FirstAir(zone, spawn.X, spawn.Z, spawn.Y) ?? ColumnTop(zone, spawn.X, spawn.Z);
            double top = air ?? topY ?? sy;
            top = SafeFloorY(zone, spawn.X, spawn.Z, top, "spawn");
            return (spawn.X, top + LevelObjects.MarkerHeight, spawn.Z,
                    ((spawn.Facing % 360) + 360) % 360);
        }

        double? column = ColumnTop(zone, sx / 2.0, sz / 2.0);
        double fallback = column ?? topY ?? sy;
        return (sx / 2.0, fallback + LevelObjects.MarkerHeight, sz / 2.0, 0);
    }

    private static double MarkerLevelY(Zone zone, double x, double z, double markerY, string what)
    {
        double baseY = SafeFloorY(zone, x, z, markerY, what);
        List<double> floors = LevelObjects.FloorLevels(zone.Structure, x, z);
        List<double> below = floors.Where(f => f <= baseY + 1e-6).ToList();
        if (below.Count > 0)
        {
            baseY = below.Max();
        }

        return baseY + LevelObjects.MarkerHeight;
    }

    private static double SafeFloorY(Zone zone, double x, double z, double y, string what)
    {
        Structure? structure = zone.Structure;
        if (structure is null || LevelObjects.FloorLevels(structure, x, z).Count == 0)
        {
            return y;
        }

        double? safe = LevelObjects.SafeFloor(structure, x, z, y);
        if (safe is null)
        {
            throw new InvalidOperationException(
                $"{what} in zone '{zone.Name}' has no floor with 3 blocks of headroom; " +
                "move it to a safe floor in the editor");
        }

        return safe.Value;
    }

    private static double? ColumnTop(Zone zone, double x, double z)
    {
        Structure? structure = zone.Structure;
        if (structure is null)
        {
            return null;
        }

        if (x < 0 || z < 0 || x >= structure.Size.X || z >= structure.Size.Z)
        {
            return structure.Size.Y;
        }

        List<double> floors = LevelObjects.FloorLevels(structure, x, z);
        return floors.Count > 0 ? floors.Max() : 0.0;
    }

    private static double? FirstAir(Zone zone, double x, double z, double startY)
    {
        Structure? structure = zone.Structure;
        if (structure is null)
        {
            return null;
        }

        if (x < 0 || z < 0 || x >= structure.Size.X || z >= structure.Size.Z)
        {
            return structure.Size.Y;
        }

        int y = Math.Max(0, Math.Min(structure.Size.Y, (int)startY));
        while (y < structure.Size.Y && LevelObjects.SolidAt(structure, (int)x, y, (int)z))
        {
            y++;
        }

        return y;
    }

    // ---------------------------------------------------------------------
    // collision extras
    // ---------------------------------------------------------------------

    private static List<Face> CollisionFaces(IReadOnlyList<Chunk> chunks) =>
        chunks.SelectMany(c => c.Faces)
            .Where(f => !f.NoCollision && !LevelObjects.WaterTextures.Contains(f.Tex))
            .ToList();

    /// <summary>One huge death plane below the build (SURFACE_DEATH_PLANE).</summary>
    private static List<Face> DeathPlane(IReadOnlyList<Chunk> chunks, double scale, Vec3d centre)
    {
        List<Face> faces = chunks.SelectMany(c => c.Faces).Where(f => !f.NoCollision).ToList();
        if (faces.Count == 0)
        {
            return new List<Face>();
        }

        (Vec3d lo, Vec3d hi) = BboxBlocks(faces);
        double limit = LevelObjects.S16Limit * 0.9;

        double Level(double v, int axis) => (v - (axis == 0 ? centre.X : axis == 1 ? centre.Y : centre.Z)) * scale;
        int Lattice(double v, int axis) =>
            (int)Math.Round((v / scale + (axis == 0 ? centre.X : axis == 1 ? centre.Y : centre.Z)) * 2);

        double y = Math.Max(Level(lo.Y, 1) - 20 * scale, -LevelObjects.S16Limit * 0.85);
        double margin = 5.0 * scale;
        int x0 = Lattice(Math.Max(Level(lo.X, 0) - margin, -limit), 0);
        int x1 = Lattice(Math.Min(Level(hi.X, 0) + margin, limit), 0);
        int z0 = Lattice(Math.Max(Level(lo.Z, 2) - margin, -limit), 2);
        int z1 = Lattice(Math.Min(Level(hi.Z, 2) + margin, limit), 2);
        int yl = Lattice(y, 1);

        var quad = new List<Vec3i>
        {
            new(x0, yl, z0), new(x1, yl, z0), new(x1, yl, z1), new(x0, yl, z1),
        };
        if (PolyNormal(quad).Y < 0)
        {
            quad.Reverse();
        }

        return new List<Face>
        {
            new()
            {
                Points = quad.ToArray(), Tex = "none", Shade = 255, Layer = "hidden",
                Surface = "SURFACE_DEATH_PLANE",
            },
        };
    }

    /// <summary>Four invisible collision walls exactly at the structure bounds.</summary>
    private static List<Face> BoundsWalls(IReadOnlyList<Chunk> chunks, double scale, Vec3d centre)
    {
        List<Face> faces = chunks.SelectMany(c => c.Faces).Where(f => !f.NoCollision).ToList();
        if (faces.Count == 0)
        {
            return new List<Face>();
        }

        (Vec3d lo, Vec3d hi) = BboxBlocks(faces);
        double limit = LevelObjects.S16Limit * 0.9;

        double Level(double v, int axis) => (v - (axis == 0 ? centre.X : axis == 1 ? centre.Y : centre.Z)) * scale;
        int Lattice(double v, int axis) =>
            (int)Math.Round((v / scale + (axis == 0 ? centre.X : axis == 1 ? centre.Y : centre.Z)) * 2);

        int y0 = Lattice(Math.Max(Level(lo.Y, 1) - 20 * scale, -LevelObjects.S16Limit * 0.85), 1);
        int y1 = Lattice(Math.Min(Level(hi.Y, 1) + 10 * scale, LevelObjects.S16Limit * 0.85), 1);
        int x0 = Lattice(Math.Max(Level(lo.X, 0), -limit), 0);
        int x1 = Lattice(Math.Min(Level(hi.X, 0), limit), 0);
        int z0 = Lattice(Math.Max(Level(lo.Z, 2), -limit), 2);
        int z1 = Lattice(Math.Min(Level(hi.Z, 2), limit), 2);

        Face Wall(Vec3i[] quad, Vec3d inward)
        {
            Vec3d normal = PolyNormal(quad);
            if (normal.X * inward.X + normal.Y * inward.Y + normal.Z * inward.Z < 0)
            {
                Array.Reverse(quad);
            }

            return new Face
            {
                Points = quad, Tex = "none", Shade = 255, Layer = "hidden",
                Surface = "SURFACE_DEFAULT",
            };
        }

        return new List<Face>
        {
            Wall(new[] { new Vec3i(x0, y0, z0), new Vec3i(x0, y0, z1), new Vec3i(x0, y1, z1), new Vec3i(x0, y1, z0) }, new Vec3d(1, 0, 0)),
            Wall(new[] { new Vec3i(x1, y0, z1), new Vec3i(x1, y0, z0), new Vec3i(x1, y1, z0), new Vec3i(x1, y1, z1) }, new Vec3d(-1, 0, 0)),
            Wall(new[] { new Vec3i(x1, y0, z0), new Vec3i(x0, y0, z0), new Vec3i(x0, y1, z0), new Vec3i(x1, y1, z0) }, new Vec3d(0, 0, 1)),
            Wall(new[] { new Vec3i(x0, y0, z1), new Vec3i(x1, y0, z1), new Vec3i(x1, y1, z1), new Vec3i(x0, y1, z1) }, new Vec3d(0, 0, -1)),
        };
    }

    private static Vec3d PolyNormal(IReadOnlyList<Vec3i> points)
    {
        Vec3i a = points[0], b = points[1], c = points[2];
        double ux = b.X - a.X, uy = b.Y - a.Y, uz = b.Z - a.Z;
        double vx = c.X - a.X, vy = c.Y - a.Y, vz = c.Z - a.Z;
        return new Vec3d(uy * vz - uz * vy, uz * vx - ux * vz, ux * vy - uy * vx);
    }

    // ---------------------------------------------------------------------
    // output cleanup
    // ---------------------------------------------------------------------

    private static void CleanOldOutput(string modDir, string slug, HashSet<string> keepLevels)
    {
        string actors = Path.Combine(modDir, "actors");
        if (Directory.Exists(actors))
        {
            string[] names = Directory.GetFileSystemEntries(actors)
                .Select(Path.GetFileName)
                .Where(n => n is not null)
                .Select(n => n!)
                .ToArray();
            if (names.Length > 0 && names.All(n => n == slug || n.StartsWith(slug + "_", StringComparison.Ordinal)))
            {
                Directory.Delete(actors, true);
            }
        }

        string levels = Path.Combine(modDir, "levels");
        if (!Directory.Exists(levels))
        {
            return;
        }

        // The previous export wrote this list. It is the only safe way to know
        // which vanilla folders (bob, wf, castle_grounds, ...) belong to the
        // mod: a user folder with the same name must not be deleted.
        var previous = new HashSet<string>(StringComparer.Ordinal);
        string manifest = Path.Combine(levels, ".mcintosm64_levels");
        if (!File.Exists(manifest))
        {
            // exports made before the rename keep their level list under this name
            manifest = Path.Combine(levels, ".poca_levels");
        }

        if (File.Exists(manifest))
        {
            foreach (string line in File.ReadAllLines(manifest))
            {
                string name = line.Trim();
                if (name.Length > 0)
                {
                    previous.Add(name);
                }
            }
        }

        var removed = new HashSet<string>(StringComparer.Ordinal);
        foreach (string dir in Directory.GetDirectories(levels))
        {
            string name = Path.GetFileName(dir);
            if (keepLevels.Contains(name))
            {
                continue;
            }

            bool ours = previous.Contains(name)
                || name.StartsWith(slug + "_z", StringComparison.Ordinal)
                || (VanillaLevels.IsKnownFolder(name) && IsGeneratedLevelDir(dir));
            if (ours)
            {
                removed.Add(name);
                Directory.Delete(dir, true);
            }
        }

        // A folder that is already gone but was in the manifest still leaves a
        // compiled level at the root of levels/. Remove it, or it would keep
        // replacing a vanilla level that the project no longer uses.
        foreach (string name in previous)
        {
            if (!keepLevels.Contains(name))
            {
                removed.Add(name);
            }
        }

        foreach (string file in Directory.EnumerateFiles(levels, "*.lvl"))
        {
            string fileName = Path.GetFileNameWithoutExtension(file);
            if (!fileName.StartsWith("level_", StringComparison.Ordinal)
                || !fileName.EndsWith("_entry", StringComparison.Ordinal))
            {
                continue;
            }

            string folder = fileName["level_".Length..^"_entry".Length];
            if (removed.Contains(folder))
            {
                File.Delete(file);
            }
        }
    }

    private static bool IsGeneratedLevelDir(string dir)
    {
        string script = Path.Combine(dir, "script.c");
        return File.Exists(script)
            && File.ReadAllText(script).Contains("Generated by SM64CoopDX Build Editor", StringComparison.Ordinal);
    }

    // ---------------------------------------------------------------------
    // assets
    // ---------------------------------------------------------------------

    /// <summary>Locate the <c>minecraft</c> folder that holds <c>textures/block</c>.</summary>
    public static string ResolveAssetsDir(string start)
    {
        var roots = new List<string>();
        if (!string.IsNullOrWhiteSpace(start))
        {
            roots.Add(start);
        }

        roots.Add(Directory.GetCurrentDirectory());
        roots.Add(AppContext.BaseDirectory);
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        roots.Add(Path.Combine(home, ".minecraft", "assets"));

        foreach (string root in roots)
        {
            string? found = ProbeAssets(root);
            if (found is not null)
            {
                return found;
            }
        }

        return "";
    }

    private static string? ProbeAssets(string start)
    {
        string current = Path.GetFullPath(start);
        for (int depth = 0; depth < 6; depth++)
        {
            foreach (string relative in new[]
                     {
                         "", "minecraft", "texture_minecraft", "texture_minecraft/assets",
                         "assets", "assets/minecraft",
                     })
            {
                string candidate = relative.Length == 0 ? current : Path.Combine(current, relative);
                if (Directory.Exists(Path.Combine(candidate, "textures", "block")))
                {
                    return candidate;
                }
            }

            DirectoryInfo? parent = Directory.GetParent(current);
            if (parent is null)
            {
                break;
            }

            current = parent.FullName;
        }

        return null;
    }

    private static string? BlockTextureDir(string assetsDir)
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

    /// <summary>16x16 raw RGBA textures; each zone tints its own copy on save.</summary>
    private sealed class TextureBank
    {
        private readonly Dictionary<string, SKBitmap> _images = new(StringComparer.Ordinal);

        public Dictionary<string, int> Sizes { get; } = new(StringComparer.Ordinal);

        public List<string> Missing { get; } = new();

        public static TextureBank Load(string assetsDir, IEnumerable<string> names)
        {
            var bank = new TextureBank();
            string? blockDir = BlockTextureDir(assetsDir);
            var wanted = names.Distinct().OrderBy(n => n, StringComparer.Ordinal).ToList();
            if (blockDir is not null
                && wanted.Contains(BlockTextures.GrassSideTexture)
                && !wanted.Contains(BlockTextures.GrassSideOverlayTexture)
                && File.Exists(Path.Combine(blockDir, BlockTextures.GrassSideOverlayTexture + ".png")))
            {
                wanted.Add(BlockTextures.GrassSideOverlayTexture);
                wanted.Sort(StringComparer.Ordinal);
            }

            foreach (string name in wanted)
            {
                if (blockDir is null)
                {
                    bank.Missing.Add(name);
                    continue;
                }

                string path = Path.Combine(blockDir, name + ".png");
                if (!File.Exists(path))
                {
                    bank.Missing.Add(name);
                    continue;
                }

                try
                {
                    SKBitmap? decoded = Bitmap.Decode(path);
                    if (decoded is null)
                    {
                        bank.Missing.Add(name);
                        continue;
                    }

                    // animated textures are a vertical film strip: keep frame 1
                    SKBitmap frame = decoded;
                    if (decoded.Height > 16 && decoded.Height % 16 == 0)
                    {
                        frame = Bitmap.Crop(decoded, 0, 0, decoded.Width, 16);
                        decoded.Dispose();
                    }

                    if (frame.Width != 16 || frame.Height != 16)
                    {
                        SKBitmap resized = Bitmap.Resize(frame, 16, 16, SKFilterQuality.None);
                        frame.Dispose();
                        frame = resized;
                    }

                    // always store RGBA, like the Python exporter: a source PNG
                    // without an alpha channel would otherwise be written as RGB
                    SKBitmap rgba = Bitmap.Copy(frame);
                    frame.Dispose();

                    // the bank owns the bitmap until the export finishes
                    bank._images[name] = rgba;
                    bank.Sizes[name] = 16;
                }
                catch (Exception)
                {
                    bank.Missing.Add(name);
                }
            }

            return bank;
        }

        /// <summary>Average colours of the raw textures with one zone's tints applied.</summary>
        public Dictionary<string, (byte R, byte G, byte B)> AveragesFor(BlockTints tints)
        {
            var averages = new Dictionary<string, (byte R, byte G, byte B)>(StringComparer.Ordinal);
            IReadOnlyDictionary<string, (byte R, byte G, byte B)> table = BlockTextures.TintedTextures(tints);
            foreach ((string name, SKBitmap image) in _images)
            {
                TextureImage texture = Bitmap.ToTextureImage(image);
                if (name == BlockTextures.GrassSideTexture)
                {
                    if (_images.TryGetValue(BlockTextures.GrassSideOverlayTexture, out SKBitmap? overlayImage))
                    {
                        texture = BlockTextures.CompositeGrassSide(
                            texture, Bitmap.ToTextureImage(overlayImage), BlockTextures.GrassBlockTint(tints));
                    }
                }
                else if (table.TryGetValue(name, out (byte R, byte G, byte B) tint))
                {
                    texture = BlockTextures.TintImage(texture, tint);
                }

                averages[name] = BlockTextures.AverageColor(texture);
            }

            return averages;
        }

        public bool Has(string name) => _images.ContainsKey(name);

        public int SizeOf(string name) => Sizes.GetValueOrDefault(name, BlockTextures.TexSize);

        /// <summary>Divide one texture's resolution by two, keeping the tint.</summary>
        public bool Halve(string name)
        {
            if (!_images.TryGetValue(name, out SKBitmap? image))
            {
                return false;
            }

            int size = SizeOf(name);
            if (size <= 1)
            {
                return false;
            }

            int next = Math.Max(1, size / 2);
            SKBitmap resized = Bitmap.Resize(image, next, next, SKFilterQuality.None);
            _images[name] = resized;
            image.Dispose();
            Sizes[name] = next;

            // Keep the grass side overlay aligned when the base texture is halved.
            if (name == BlockTextures.GrassSideTexture
                && _images.TryGetValue(BlockTextures.GrassSideOverlayTexture, out SKBitmap? overlay)
                && SizeOf(BlockTextures.GrassSideOverlayTexture) > next)
            {
                SKBitmap resizedOverlay = Bitmap.Resize(overlay, next, next, SKFilterQuality.None);
                _images[BlockTextures.GrassSideOverlayTexture] = resizedOverlay;
                overlay.Dispose();
                Sizes[BlockTextures.GrassSideOverlayTexture] = next;
            }

            return true;
        }

        public bool SavePng(string name, string path, BlockTints? tints = null)
        {
            if (!_images.TryGetValue(name, out SKBitmap? image))
            {
                return false;
            }

            if (name == BlockTextures.GrassSideTexture)
            {
                TextureImage composite = Bitmap.ToTextureImage(image);
                if (_images.TryGetValue(BlockTextures.GrassSideOverlayTexture, out SKBitmap? overlayImage))
                {
                    composite = BlockTextures.CompositeGrassSide(
                        composite, Bitmap.ToTextureImage(overlayImage), BlockTextures.GrassBlockTint(tints));
                }

                using SKBitmap composed = Bitmap.FromTextureImage(composite);
                return Bitmap.SavePng(composed, path);
            }

            IReadOnlyDictionary<string, (byte R, byte G, byte B)> table = BlockTextures.TintedTextures(tints);
            if (!table.TryGetValue(name, out (byte R, byte G, byte B) tint))
            {
                return Bitmap.SavePng(image, path);
            }

            SKBitmap tinted = Bitmap.Copy(image);
            try
            {
                ApplyTint(tinted, tint);
                return Bitmap.SavePng(tinted, path);
            }
            finally
            {
                tinted.Dispose();
            }
        }

        private static void ApplyTint(SKBitmap image, (byte R, byte G, byte B) tint)
        {
            for (int y = 0; y < image.Height; y++)
            {
                for (int x = 0; x < image.Width; x++)
                {
                    SKColor pixel = image.GetPixel(x, y);
                    image.SetPixel(x, y, new SKColor(
                        (byte)(pixel.Red * tint.R / 255),
                        (byte)(pixel.Green * tint.G / 255),
                        (byte)(pixel.Blue * tint.B / 255),
                        pixel.Alpha));
                }
            }
        }

    }
}
