using MCintoSM64.Core.Models;

namespace MCintoSM64.Core.Structures;

/// <summary>
/// Minecraft structure readers. One NBT code path for the four formats:
/// Sponge <c>.schem</c> v1/v2/v3, MCEdit/WorldEdit <c>.schematic</c>,
/// Litematica <c>.litematic</c> and the vanilla structure <c>.nbt</c>.
/// Port of <c>sm64editor/structures.py</c>.
/// </summary>
public static class StructureReader
{
    private static readonly string[] PayloadSigns =
    {
        "Blocks", "Regions", "palette", "Palette", "size", "Width", "blocks", "Width",
    };

    public static readonly string[] SupportedExtensions = { ".litematic", ".nbt", ".schem", ".schematic" };

    public static Structure Read(string path)
    {
        string extension = Path.GetExtension(path).ToLowerInvariant();
        byte[] data = File.ReadAllBytes(path);
        return ReadBytes(data, extension, path);
    }

    public static Structure ReadBytes(byte[] data, string extension, string name = "")
    {
        string ext = (extension ?? "").ToLowerInvariant();
        if (!ext.StartsWith('.'))
        {
            ext = "." + ext;
        }

        Func<NbtCompound, Structure>? reader = ext switch
        {
            ".schem" => root => ReadSchem(root, name),
            ".schematic" => root => ReadSchematic(root, name),
            ".litematic" => root => ReadLitematic(root, name),
            ".nbt" => root => ReadStructureNbt(root, name),
            _ => null,
        };
        if (reader is null)
        {
            throw new StructureException(
                $"unsupported extension '{ext}' (expected {string.Join(", ", SupportedExtensions)})");
        }

        NbtFile file = NbtParser.Parse(data);
        NbtCompound root = Unwrap((NbtCompound)file.Root);
        Structure structure = reader(root);
        if (structure.CellCount == 0)
        {
            throw new StructureException("structure contains no blocks");
        }

        return structure;
    }

    /// <summary>
    /// Some tools wrap the payload in an extra compound (a "Schematic" root, a
    /// project folder, ...). Descend while the current level has no known key.
    /// </summary>
    private static NbtCompound Unwrap(NbtCompound root)
    {
        for (int depth = 0; depth < 4; depth++)
        {
            if (root.Keys.Any(key => PayloadSigns.Contains(key, StringComparer.Ordinal)))
            {
                return root;
            }

            NbtCompound? next = null;
            foreach (string key in root.Keys)
            {
                if (root.Get(key) is NbtCompound child
                    && child.Keys.Any(k => PayloadSigns.Contains(k, StringComparer.Ordinal)))
                {
                    next = child;
                    break;
                }
            }

            if (next is null)
            {
                return root;
            }

            root = next;
        }

        return root;
    }

    private static int Product(int a, int b, int c, string what)
    {
        long total = (long)a * b * c;
        if (total <= 0 || total > int.MaxValue)
        {
            throw new StructureException($"{what} size {a}x{b}x{c} is not supported");
        }

        return (int)total;
    }

    // -----------------------------------------------------------------------
    // Sponge .schem
    // -----------------------------------------------------------------------

    private static Structure ReadSchem(NbtCompound root, string path)
    {
        int width = root.Get("Width").AsInt() ?? throw new StructureException(".schem without Width");
        int height = root.Get("Height").AsInt() ?? throw new StructureException(".schem without Height");
        int length = root.Get("Length").AsInt() ?? throw new StructureException(".schem without Length");
        int cells = Product(width, height, length, ".schem");

        NbtTag? blocksTag = root.Get("Blocks");
        if (blocksTag is null)
        {
            throw new StructureException(".schem without Blocks");
        }

        var palette = new PaletteInterner();
        var grid = new int[cells];
        Array.Fill(grid, -1);

        if (blocksTag is NbtCompound blocksCompound)          // Sponge v3
        {
            Dictionary<int, BlockState> idToState = ReadPaletteMap(blocksCompound.Get("Palette"));
            List<int> data = VarInts(blocksCompound.Get("Data").AsByteArray() ?? Array.Empty<byte>());
            int limit = Math.Min(data.Count, grid.Length);
            for (int i = 0; i < limit; i++)
            {
                if (idToState.TryGetValue(data[i], out BlockState? state))
                {
                    grid[i] = palette.Intern(state);
                }
            }
        }
        else                                                  // Sponge v1/v2
        {
            byte[] raw = blocksTag.AsByteArray() ?? Array.Empty<byte>();
            Dictionary<int, BlockState> idToState = ReadPaletteMap(root.Get("Palette"));
            Dictionary<int, BlockState> extraIds = ReadPaletteMap(root.Get("BlockDataPalette"));
            List<int> variants = root.Get("BlockData") is NbtTag blockData
                ? VarInts(blockData.AsByteArray() ?? Array.Empty<byte>())
                : new List<int>();

            int limit = Math.Min(raw.Length, grid.Length);
            for (int i = 0; i < limit; i++)
            {
                if (!idToState.TryGetValue(raw[i], out BlockState? state))
                {
                    continue;
                }

                if (i < variants.Count && variants[i] != 0 && extraIds.TryGetValue(variants[i], out BlockState? variant))
                {
                    state = variant;
                }

                grid[i] = palette.Intern(state);
            }
        }

        (int X, int Y, int Z) origin = ReadVector(root.Get("Offset"));
        return new Structure((width, height, length), palette.States, grid, origin, "schem", path,
            ReadMarkers(root));
    }

    /// <summary>Object tag of a sm64 marker -> object kind.</summary>
    private static readonly IReadOnlyDictionary<string, string> MarkerTags = BuildMarkerTags();

    /// <summary>Object kind -> datapack tag written back in a .schem.</summary>
    private static readonly IReadOnlyDictionary<string, string> MarkerKindTags = BuildMarkerKindTags();

    /// <summary>
    /// One tag/kind pair per marker the editor knows: the coin, star and
    /// secret tags, the two star-spawn spots (<c>star_redcoin</c>,
    /// <c>star_secret</c>), the switchable blue coin
    /// (<c>switchable_blue_coin</c>), the blue coin switch
    /// (<c>blue_coin_switch</c>), the world spawn (<c>world_spawn</c>), the
    /// star box (<c>star_boxe</c>), the coin, shell and 1-up boxes
    /// (<c>coins_boxe</c>, <c>shell_boxe</c>, <c>hpup_boxe</c>), the cap
    /// power-up boxes (<c>metalcap_boxe</c>, <c>vanishcap_boxe</c>,
    /// <c>wingcap_boxe</c>), the place/object functions (warp pipe, teleporter,
    /// secret teleporter, heart, 1-up), every mob kind and every decor kind
    /// under its own name.
    /// </summary>
    private static IEnumerable<(string Tag, string Kind)> CanonicalMarkerTags()
    {
        yield return ("yellow_coin", "coin");
        yield return ("red_coin", "redcoin");
        yield return ("blue_coin", ProjectNames.BlueCoinTrueKind);
        yield return ("switchable_blue_coin", ProjectNames.BlueCoinHiddenKind);
        yield return ("blue_coin_switch", "blueswitch");
        yield return ("world_spawn", "spawn");
        yield return ("star", "star");
        yield return ("secret", ProjectNames.SecretKind);
        yield return ("star_redcoin", ProjectNames.RedstarSpotKind);
        yield return ("star_secret", ProjectNames.SecretSpotKind);
        yield return ("star_boxe", "starbox");
        yield return ("coins_boxe", "coinbox");
        yield return ("shell_boxe", "shellbox");
        yield return ("hpup_boxe", "lifebox");
        yield return ("metalcap_boxe", "greenblock");
        yield return ("vanishcap_boxe", "blueblock");
        yield return ("wingcap_boxe", "redblock");
        // place/object markers: same name as their kind, like the mobs
        yield return (ProjectNames.WarpPipeKind, ProjectNames.WarpPipeKind);
        yield return ("teleporter", "teleporter");
        yield return (ProjectNames.SecretTpKind, ProjectNames.SecretTpKind);
        yield return ("heart", "heart");
        yield return ("oneup", "oneup");
        foreach (string mob in ProjectNames.EnemyKinds.Concat(ProjectNames.BossKinds)
                     .Concat(ProjectNames.DecorKinds))
        {
            yield return (mob, mob);
        }
    }

    private static Dictionary<string, string> BuildMarkerTags()
    {
        var tags = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach ((string tag, string kind) in CanonicalMarkerTags())
        {
            tags[tag] = kind;
        }

        tags["bluecoin_true"] = ProjectNames.BlueCoinTrueKind;
        return tags;
    }

    private static Dictionary<string, string> BuildMarkerKindTags()
    {
        var tags = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach ((string tag, string kind) in CanonicalMarkerTags())
        {
            tags[kind] = tag;
        }

        return tags;
    }

    /// <summary>Datapack tag written back for an object kind; null if none.</summary>
    public static string? MarkerTagFor(string kind) =>
        MarkerKindTags.TryGetValue(kind, out string? tag) ? tag : null;

    /// <summary>
    /// SM64 markers of a schematic: <c>minecraft:marker</c> entities whose
    /// <c>Data.Tags</c> hold one object tag. The <c>sm64</c> tag of older
    /// schematics is accepted but not required: some tools write only the
    /// object tag. A marker with no known object tag is ignored.
    /// </summary>
    public static List<StructureMarker> ReadMarkers(NbtCompound root)
    {
        var markers = new List<StructureMarker>();
        if (root.Get("Entities") is not NbtList entities)
        {
            return markers;
        }

        foreach (NbtTag item in entities.Items)
        {
            if (item is not NbtCompound entity)
            {
                continue;
            }

            if (!string.Equals(entity.Get("Id").AsString(), "minecraft:marker", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (entity.Get("Data") is not NbtCompound data || data.Get("Tags") is not NbtList tags)
            {
                continue;
            }

            string? kind = null;
            foreach (NbtTag tag in tags.Items)
            {
                string? text = tag.AsString();
                if (text is null)
                {
                    continue;
                }

                if (kind is null && MarkerTags.TryGetValue(text, out string? mapped))
                {
                    kind = mapped;
                }
            }

            if (kind is null || entity.Get("Pos") is not NbtList pos || pos.Items.Count < 3)
            {
                continue;
            }

            markers.Add(new StructureMarker(
                kind,
                pos.Items[0].AsDouble() ?? 0,
                pos.Items[1].AsDouble() ?? 0,
                pos.Items[2].AsDouble() ?? 0));
        }

        return markers;
    }

    private static Dictionary<int, BlockState> ReadPaletteMap(NbtTag? tag)
    {
        var result = new Dictionary<int, BlockState>();
        if (tag is not NbtCompound compound)
        {
            return result;
        }

        foreach (var entry in compound.Entries)
        {
            int? id = entry.Value.AsInt();
            if (id is not null)
            {
                result[id.Value] = BlockState.Parse(entry.Key);
            }
        }

        return result;
    }

    private static (int X, int Y, int Z) ReadVector(NbtTag? tag)
    {
        if (tag is NbtList list && list.Items.Count >= 3)
        {
            return (list.Items[0].AsInt() ?? 0, list.Items[1].AsInt() ?? 0, list.Items[2].AsInt() ?? 0);
        }

        if (tag is NbtIntArray array && array.Value.Length >= 3)
        {
            return (array.Value[0], array.Value[1], array.Value[2]);
        }

        if (tag is NbtCompound compound)
        {
            return (compound.Get("x").AsInt() ?? 0,
                    compound.Get("y").AsInt() ?? 0,
                    compound.Get("z").AsInt() ?? 0);
        }

        return (0, 0, 0);
    }

    // -----------------------------------------------------------------------
    // MCEdit / WorldEdit .schematic
    // -----------------------------------------------------------------------

    private static readonly Dictionary<int, string> LegacyIds = new()
    {
        [1] = "stone", [2] = "grass_block", [3] = "dirt", [4] = "cobblestone", [5] = "oak_planks",
        [6] = "oak_sapling", [7] = "bedrock", [8] = "water", [9] = "water", [10] = "lava", [11] = "lava",
        [12] = "sand", [13] = "gravel", [14] = "gold_ore", [15] = "iron_ore", [16] = "coal_ore",
        [17] = "oak_log", [18] = "oak_leaves", [19] = "sponge", [20] = "glass", [21] = "lapis_ore",
        [22] = "lapis_block", [23] = "dispenser", [24] = "sandstone", [25] = "note_block",
        [26] = "red_bed", [27] = "powered_rail", [28] = "detector_rail", [29] = "sticky_piston",
        [30] = "cobweb", [31] = "short_grass", [32] = "dead_bush", [33] = "piston", [34] = "piston_head",
        [35] = "white_wool", [41] = "gold_block", [42] = "iron_block", [43] = "stone_slab",
        [44] = "stone_slab", [45] = "bricks", [46] = "tnt", [47] = "bookshelf", [48] = "mossy_cobblestone",
        [49] = "obsidian", [50] = "torch", [51] = "fire", [52] = "spawner", [53] = "oak_stairs",
        [54] = "chest", [55] = "redstone_wire", [56] = "diamond_ore", [57] = "diamond_block",
        [58] = "crafting_table", [59] = "wheat", [60] = "farmland", [61] = "furnace", [62] = "furnace",
        [63] = "oak_sign", [64] = "oak_door", [65] = "ladder", [66] = "rail", [67] = "cobblestone_stairs",
        [68] = "oak_wall_sign", [69] = "lever", [70] = "stone_pressure_plate", [71] = "iron_door",
        [72] = "oak_pressure_plate", [73] = "redstone_ore", [76] = "redstone_torch",
        [77] = "stone_button", [78] = "snow", [79] = "ice", [80] = "snow_block", [81] = "cactus",
        [82] = "clay", [83] = "sugar_cane", [84] = "jukebox", [85] = "oak_fence", [86] = "carved_pumpkin",
        [87] = "netherrack", [88] = "soul_sand", [89] = "glowstone", [90] = "nether_portal",
        [91] = "jack_o_lantern", [95] = "white_stained_glass", [96] = "oak_trapdoor",
        [97] = "infested_stone", [98] = "stone_bricks", [99] = "brown_mushroom_block",
        [100] = "red_mushroom_block", [101] = "iron_bars", [102] = "glass_pane", [103] = "melon",
        [106] = "vine", [107] = "oak_fence_gate", [108] = "brick_stairs", [109] = "stone_brick_stairs",
        [110] = "mycelium", [111] = "lily_pad", [112] = "nether_bricks", [113] = "nether_brick_fence",
        [114] = "nether_brick_stairs", [115] = "nether_wart", [116] = "enchanting_table",
        [120] = "end_portal_frame", [121] = "end_stone", [123] = "redstone_lamp", [125] = "oak_slab",
        [126] = "oak_slab", [128] = "sandstone_stairs", [129] = "emerald_ore", [133] = "emerald_block",
        [134] = "spruce_stairs", [135] = "birch_stairs", [136] = "jungle_stairs",
        [137] = "command_block", [139] = "cobblestone_wall", [145] = "anvil", [146] = "chest",
        [152] = "redstone_block", [153] = "nether_quartz_ore", [155] = "quartz_block",
        [156] = "quartz_stairs", [159] = "white_terracotta", [160] = "white_stained_glass_pane",
        [161] = "acacia_leaves", [162] = "acacia_log", [163] = "acacia_stairs", [164] = "dark_oak_stairs",
        [168] = "prismarine", [169] = "sea_lantern", [170] = "hay_block", [171] = "white_carpet",
        [172] = "terracotta", [173] = "coal_block", [174] = "packed_ice", [175] = "sunflower",
        [179] = "red_sandstone", [181] = "red_sandstone_slab", [182] = "red_sandstone_slab",
        [201] = "purpur_block", [206] = "end_stone_bricks", [208] = "dirt_path", [251] = "white_concrete",
    };

    private static Structure ReadSchematic(NbtCompound root, string path)
    {
        int width = root.Get("Width").AsInt() ?? throw new StructureException(".schematic without Width");
        int height = root.Get("Height").AsInt() ?? throw new StructureException(".schematic without Height");
        int length = root.Get("Length").AsInt() ?? throw new StructureException(".schematic without Length");
        int cells = Product(width, height, length, ".schematic");

        byte[] blocks = root.Get("Blocks").AsByteArray() ?? Array.Empty<byte>();
        if (blocks.Length != cells)
        {
            throw new StructureException("schematic size does not match Width*Height*Length");
        }

        var ids = new int[blocks.Length];
        for (int i = 0; i < blocks.Length; i++)
        {
            ids[i] = blocks[i];
        }

        if (root.Get("AddBlocks") is NbtTag addTag)
        {
            byte[] add = addTag.AsByteArray() ?? Array.Empty<byte>();
            for (int i = 0; i < add.Length; i++)
            {
                int high = (i % 2 == 0) ? (add[i] & 0x0F) : (add[i] >> 4);
                if (i / 2 < ids.Length)
                {
                    ids[i / 2] |= high << 8;
                }
            }
        }

        Dictionary<int, BlockState> named = ReadPaletteMap(root.Get("Palette"));
        var palette = new PaletteInterner();
        var grid = new int[cells];
        Array.Fill(grid, -1);
        for (int i = 0; i < ids.Length; i++)
        {
            int raw = ids[i];
            if (raw == 0)
            {
                continue;
            }

            BlockState? state = named.GetValueOrDefault(raw);
            if (state is null)
            {
                string idName = LegacyIds.GetValueOrDefault(raw, "stone");
                state = BlockState.Parse("minecraft:" + idName);
            }

            grid[i] = palette.Intern(state);
        }

        return new Structure((width, height, length), palette.States, grid, (0, 0, 0), "schematic", path);
    }

    // -----------------------------------------------------------------------
    // Litematica
    // -----------------------------------------------------------------------

    private static Structure ReadLitematic(NbtCompound root, string path)
    {
        NbtCompound regions = root.Get("Regions") as NbtCompound
                              ?? throw new StructureException("litematic without Regions");

        var boxes = new List<(NbtCompound Region, (int X, int Y, int Z) Size, (int X, int Y, int Z) Pos)>();
        int loX = 1 << 30, loY = 1 << 30, loZ = 1 << 30;
        int hiX = -(1 << 30), hiY = -(1 << 30), hiZ = -(1 << 30);
        foreach (var entry in regions.Entries)
        {
            if (entry.Value is not NbtCompound region)
            {
                continue;
            }

            (int X, int Y, int Z) sizeRaw = ReadVector(region.Get("Size"));
            (int X, int Y, int Z) position = ReadVector(region.Get("Position"));
            var size = (X: Math.Abs(sizeRaw.X), Y: Math.Abs(sizeRaw.Y), Z: Math.Abs(sizeRaw.Z));
            boxes.Add((region, size, position));
            loX = Math.Min(loX, position.X);
            loY = Math.Min(loY, position.Y);
            loZ = Math.Min(loZ, position.Z);
            hiX = Math.Max(hiX, position.X + size.X);
            hiY = Math.Max(hiY, position.Y + size.Y);
            hiZ = Math.Max(hiZ, position.Z + size.Z);
        }

        if (boxes.Count == 0)
        {
            throw new StructureException("litematic without regions");
        }

        int tx = hiX - loX, ty = hiY - loY, tz = hiZ - loZ;
        int cells = Product(tx, ty, tz, "litematic");
        var palette = new PaletteInterner();
        var grid = new int[cells];
        Array.Fill(grid, -1);

        foreach (var (region, size, position) in boxes)
        {
            NbtTag? paletteTag = region.Get("BlockStatePalette");
            var states = new List<BlockState>();
            if (paletteTag is NbtList paletteList)
            {
                foreach (NbtTag item in paletteList.Items)
                {
                    states.Add(StateFromEntry(item));
                }
            }

            long[] longs = region.Get("BlockStates") is NbtTag rawTag && rawTag is NbtLongArray longArray
                ? longArray.Value
                : Array.Empty<long>();
            int bits = Math.Max(2, BitsNeeded(Math.Max(2, states.Count)));
            long count = (long)size.X * size.Y * size.Z;
            if (count > int.MaxValue)
            {
                throw new StructureException("litematic region is too large");
            }

            List<int> indices = UnpackLongs(longs, (int)count, bits);
            var remap = new int[states.Count];
            for (int i = 0; i < states.Count; i++)
            {
                remap[i] = palette.Intern(states[i]);
            }

            int ox = position.X - loX, oy = position.Y - loY, oz = position.Z - loZ;
            int sx = size.X, sz = size.Z;
            for (int i = 0; i < indices.Count; i++)
            {
                int source = indices[i];
                if (source >= remap.Length || remap[source] < 0)
                {
                    continue;
                }

                int x = i % sx;
                int z = (i / sx) % sz;
                int y = i / (sx * sz);
                grid[((oy + y) * tz + (oz + z)) * tx + (ox + x)] = remap[source];
            }
        }

        return new Structure((tx, ty, tz), palette.States, grid, (loX, loY, loZ), "litematic", path);
    }

    private static int BitsNeeded(int count)
    {
        int bits = 0;
        int value = Math.Max(1, count - 1);
        while (value > 0)
        {
            bits++;
            value >>= 1;
        }

        return bits;
    }

    /// <summary>Litematica bit packing: little-endian, entries never span two longs.</summary>
    private static List<int> UnpackLongs(long[] longs, int count, int bits)
    {
        bits = Math.Max(2, bits);
        ulong mask = (1UL << bits) - 1;
        var result = new List<int>(count);
        var data = new ulong[longs.Length];
        for (int i = 0; i < longs.Length; i++)
        {
            data[i] = unchecked((ulong)longs[i]);
        }

        for (int i = 0; i < count; i++)
        {
            long start = (long)i * bits;
            int li = (int)(start >> 6);
            int off = (int)(start & 63);
            if (li >= data.Length)
            {
                break;
            }

            ulong value = data[li] >> off;
            if (off + bits > 64 && li + 1 < data.Length)
            {
                value |= data[li + 1] << (64 - off);
            }

            result.Add((int)(value & mask));
        }

        return result;
    }

    // -----------------------------------------------------------------------
    // Vanilla structure .nbt
    // -----------------------------------------------------------------------

    private static Structure ReadStructureNbt(NbtCompound root, string path)
    {
        NbtTag? sizeTag = root.Get("size");
        if (sizeTag is not NbtList sizeList || sizeList.Items.Count < 3)
        {
            throw new StructureException(".nbt without size");
        }

        int sx = sizeList.Items[0].AsInt() ?? 0;
        int sy = sizeList.Items[1].AsInt() ?? 0;
        int sz = sizeList.Items[2].AsInt() ?? 0;
        int cells = Product(sx, sy, sz, ".nbt");

        var states = new List<BlockState>();
        if (root.Get("palette") is NbtList paletteList)
        {
            foreach (NbtTag item in paletteList.Items)
            {
                states.Add(StateFromEntry(item));
            }
        }

        var palette = new PaletteInterner();
        var remap = new int[states.Count];
        for (int i = 0; i < states.Count; i++)
        {
            remap[i] = palette.Intern(states[i]);
        }

        var grid = new int[cells];
        Array.Fill(grid, -1);

        if (root.Get("blocks") is NbtList blocks)
        {
            foreach (NbtTag item in blocks.Items)
            {
                if (item is not NbtCompound entry)
                {
                    continue;
                }

                int stateIndex = entry.Get("state").AsInt() ?? 0;
                if (stateIndex >= remap.Length || remap[stateIndex] < 0)
                {
                    continue;
                }

                (int X, int Y, int Z) pos = ReadVector(entry.Get("pos"));
                if (pos.X >= 0 && pos.X < sx && pos.Y >= 0 && pos.Y < sy && pos.Z >= 0 && pos.Z < sz)
                {
                    grid[(pos.Y * sz + pos.Z) * sx + pos.X] = remap[stateIndex];
                }
            }
        }

        return new Structure((sx, sy, sz), palette.States, grid, (0, 0, 0), "nbt", path);
    }

    // -----------------------------------------------------------------------
    // helpers
    // -----------------------------------------------------------------------

    private static BlockState StateFromEntry(NbtTag item)
    {
        if (item is not NbtCompound entry)
        {
            return BlockState.Parse("minecraft:air");
        }

        BlockState? state = null;
        foreach (string key in new[] { "Name", "id", "name", "block" })
        {
            string? value = entry.Get(key).AsString();
            if (value is not null)
            {
                state = BlockState.Parse(value);
                break;
            }
        }

        if (state is null)
        {
            return BlockState.Parse("minecraft:air");
        }

        if (entry.Get("Properties") is NbtCompound properties && properties.Count > 0)
        {
            var merged = state.Props.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
            foreach (var property in properties.Entries)
            {
                merged[property.Key] = property.Value.AsString() ?? "";
            }

            state = new BlockState(state.Name, merged);
        }

        return state;
    }

    private static List<int> VarInts(byte[] buffer)
    {
        var result = new List<int>();
        int current = 0, shift = 0;
        foreach (byte value in buffer)
        {
            current |= (value & 0x7F) << shift;
            if ((value & 0x80) != 0)
            {
                shift += 7;
            }
            else
            {
                result.Add(current);
                current = 0;
                shift = 0;
            }
        }

        if (shift != 0)
        {
            result.Add(current);
        }

        return result;
    }

    /// <summary>Collects block states and hands out dense indices (air is dropped).</summary>
    private sealed class PaletteInterner
    {
        private readonly Dictionary<string, int> _index = new(StringComparer.Ordinal);

        public List<BlockState> States { get; } = new();

        public int Intern(BlockState state)
        {
            if (state.IsAir)
            {
                return -1;
            }

            if (_index.TryGetValue(state.Key, out int existing))
            {
                return existing;
            }

            int index = States.Count;
            _index[state.Key] = index;
            States.Add(state);
            return index;
        }
    }
}
