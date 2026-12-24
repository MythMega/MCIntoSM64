using System.Globalization;
using System.Text.RegularExpressions;
using MCintoSM64.Core.Models;

namespace MCintoSM64.Core.Blocks;

/// <summary>
/// Supported block catalogue, ported one-to-one from
/// <c>sm64editor.blocks.CATALOG</c>.  The catalogue is explicit on purpose:
/// every entry names the exact PNG used for its faces, so an export never
/// depends on the installed Minecraft version.
/// </summary>
public static class BlockCatalog
{
    /// <summary>A mapping target that keeps collision but renders nothing.</summary>
    public const string NoneTarget = "none";

    /// <summary>A mapping target that removes the block completely.</summary>
    public const string IgnoreTarget = "ignore";

    public static readonly (byte R, byte G, byte B) GrassTint = (0x91, 0xBD, 0x59);
    public static readonly (byte R, byte G, byte B) LeavesTint = (0x59, 0xAE, 0x30);
    public static readonly (byte R, byte G, byte B) WaterTint = (0x50, 0x96, 0xFF);

    /// <summary>Height of a dirt_path block in block units (15/16).</summary>
    public const double PathHeight = 15.0 / 16.0;

    /// <summary>Collision types the editor can put on a block (surface_terrains.h).</summary>
    public static readonly IReadOnlyList<string> Surfaces = new[]
    {
        "SURFACE_DEFAULT", "SURFACE_SLIPPERY", "SURFACE_VERY_SLIPPERY",
        "SURFACE_NOT_SLIPPERY", "SURFACE_BURNING", "SURFACE_DEATH_PLANE",
        "SURFACE_INTANGIBLE", "SURFACE_SLOW", "SURFACE_WATER", "SURFACE_HANGABLE",
    };

    /// <summary>Blocks exported as a real SM64 water volume, not solid cubes.</summary>
    public static readonly IReadOnlySet<string> WaterBlocks =
        new HashSet<string>(StringComparer.Ordinal) { "water", "flowing_water" };

    /// <summary>
    /// Underwater plants: they count as water cells (same volume, same level)
    /// and keep their own crossed quads in the alpha layer.
    /// </summary>
    public static readonly IReadOnlySet<string> WaterPlantBlocks =
        new HashSet<string>(StringComparer.Ordinal) { "seagrass", "tall_seagrass", "kelp", "kelp_plant" };

    public static readonly string[] TorchBlocks =
    {
        "torch", "wall_torch", "redstone_torch", "soul_torch", "copper_torch",
    };

    /// <summary>Static game flame emitted per torch: (model, height factor).</summary>
    public static readonly IReadOnlyDictionary<string, (string Model, double Factor)> TorchFlames =
        new Dictionary<string, (string, double)>(StringComparer.Ordinal)
        {
            ["torch"] = ("E_MODEL_RED_FLAME", 1.0),
            ["wall_torch"] = ("E_MODEL_RED_FLAME", 0.9),
            ["redstone_torch"] = ("E_MODEL_RED_FLAME", 0.9),
            ["soul_torch"] = ("E_MODEL_BLUE_FLAME", 1.0),
            ["copper_torch"] = ("E_MODEL_BLUE_FLAME", 0.9),
        };

    /// <summary>Blocks that do not become a solid cube by default.</summary>
    public static readonly IReadOnlySet<string> IgnoreBlocks = new HashSet<string>(StringComparer.Ordinal)
    {
        "air", "cave_air", "void_air", "structure_void", "barrier", "light",
        "short_grass", "tall_grass", "fern", "large_fern", "dead_bush",
        "sweet_berry_bush", "bush", "firefly_bush", "leaf_litter",
        "dandelion", "poppy", "blue_orchid", "allium", "azure_bluet",
        "red_tulip", "orange_tulip", "white_tulip", "pink_tulip",
        "oxeye_daisy", "cornflower", "lily_of_the_valley", "wither_rose",
        "torchflower", "closed_eyeblossom", "open_eyeblossom", "pink_petals",
        "wildflowers", "sunflower", "lilac", "rose_bush", "peony",
        "pitcher_plant", "spore_blossom", "brown_mushroom", "red_mushroom",
        "crimson_fungus", "warped_fungus", "nether_wart", "sugar_cane",
        "kelp", "kelp_plant", "seagrass", "tall_seagrass", "vine",
        "cave_vines", "cave_vines_plant", "glow_lichen", "hanging_roots",
        "big_dripleaf", "big_dripleaf_stem", "small_dripleaf",
        "azalea", "flowering_azalea", "moss_carpet", "pale_moss_carpet",
        "bamboo", "bamboo_sapling", "bamboo_stalk", "bamboo_large_leaves",
        "bamboo_small_leaves", "bamboo_singleleaf", "bamboo_stage0",
        "fire", "soul_fire", "snow", "lily_pad", "cactus_flower",
        "cocoa", "wheat", "carrots", "potatoes", "beetroots",
        "amethyst_cluster", "amethyst_bud", "small_amethyst_bud",
        "medium_amethyst_bud", "large_amethyst_bud", "sea_pickle",
        "brain_coral", "brain_coral_fan", "brain_coral_wall_fan",
        "bubble_coral", "bubble_coral_fan", "bubble_coral_wall_fan",
        "fire_coral", "fire_coral_fan", "fire_coral_wall_fan",
        "horn_coral", "horn_coral_fan", "horn_coral_wall_fan",
        "tube_coral", "tube_coral_fan", "tube_coral_wall_fan",
    };

    /// <summary>
    /// Plants and flowers whose Minecraft model is a cross: two upright,
    /// diagonal quads. They always render in the alpha layer, without collision.
    /// The list is taken from <c>sample_test/cross_textured_items_no_hitbox.schem</c>.
    /// </summary>
    public static readonly IReadOnlySet<string> CrossBlocks = new HashSet<string>(StringComparer.Ordinal)
    {
        "acacia_sapling", "allium", "amethyst_cluster", "azure_bluet", "birch_sapling",
        "blue_orchid", "brain_coral", "brown_mushroom", "bubble_coral", "bush",
        "cactus_flower", "cherry_sapling", "closed_eyeblossom", "cobweb", "cornflower",
        "crimson_fungus", "crimson_roots", "dandelion", "dark_oak_sapling",
        "dead_brain_coral", "dead_bubble_coral", "dead_bush", "dead_fire_coral",
        "dead_horn_coral", "dead_tube_coral", "fern", "fire_coral", "firefly_bush",
        "horn_coral", "jungle_sapling", "kelp", "kelp_plant", "large_amethyst_bud",
        "large_fern", "lilac", "lily_of_the_valley", "mangrove_propagule",
        "medium_amethyst_bud", "nether_sprouts", "oak_sapling", "open_eyeblossom",
        "orange_tulip", "oxeye_daisy", "pale_oak_sapling", "peony", "pink_tulip",
        "pitcher_plant", "poplar_sapling", "poppy", "red_mushroom", "red_shrub",
        "red_tulip", "rose_bush", "seagrass", "short_dry_grass", "short_grass",
        "small_amethyst_bud", "spruce_sapling", "sugar_cane", "sunflower",
        "sweet_berry_bush", "tall_dry_grass", "tall_grass", "tall_seagrass",
        "torchflower", "tube_coral", "twisting_vines", "twisting_vines_plant",
        "warped_fungus", "warped_roots", "weeping_vines", "weeping_vines_plant",
        "white_tulip", "wither_rose",
        // crops and blossoms with the same cross model, not in the sample
        "spore_blossom", "wheat", "carrots", "potatoes", "beetroots", "nether_wart",
        "cocoa",
    };

    /// <summary>What a block should feel like when the user leaves the surface on Auto.</summary>
    private static readonly IReadOnlyDictionary<string, string> DefaultSurfaces =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["ice"] = "SURFACE_SLIPPERY",
            ["packed_ice"] = "SURFACE_SLIPPERY",
            ["blue_ice"] = "SURFACE_VERY_SLIPPERY",
            ["lava"] = "SURFACE_BURNING",
            ["flowing_lava"] = "SURFACE_BURNING",
            ["soul_soil"] = "SURFACE_SLOW",
            ["soul_sand"] = "SURFACE_SLOW",
            ["copper_grate"] = "SURFACE_HANGABLE",
            ["exposed_copper_grate"] = "SURFACE_HANGABLE",
            ["weathered_copper_grate"] = "SURFACE_HANGABLE",
            ["oxidized_copper_grate"] = "SURFACE_HANGABLE",
            ["water"] = "SURFACE_WATER",
            ["flowing_water"] = "SURFACE_WATER",
        };

    /// <summary>Ordered family rules of <c>guess_target</c>.</summary>
    private static readonly (string[] Needles, string Target)[] GuessRules =
    {
        (new[] { "leaves" }, "oak_leaves"),
        (new[] { "log", "wood", "stem", "_hyphae" }, "oak_log"),
        (new[] { "planks" }, "oak_planks"),
        (new[]
        {
            "bamboo", "cherry", "mangrove", "poplar", "pale_oak", "spruce", "birch",
            "jungle", "acacia", "dark_oak", "crimson", "warped",
        }, "oak_planks"),
        (new[] { "glass" }, "glass"),
        (new[] { "wool", "carpet", "concrete", "terracotta" }, "white_wool"),
        (new[] { "purpur" }, "purpur_block"),
        (new[] { "quartz" }, "quartz_block"),
        (new[] { "nether_brick" }, "nether_bricks"),
        (new[] { "stone_brick" }, "stone_bricks"),
        (new[] { "deepslate_tile" }, "deepslate_tiles"),
        (new[] { "brick" }, "bricks"),
        (new[] { "sandstone" }, "sandstone"),
        (new[] { "deepslate" }, "deepslate"),
        (new[] { "andesite" }, "andesite"),
        (new[] { "granite" }, "granite"),
        (new[] { "diorite" }, "diorite"),
        (new[] { "cobble", "mossy" }, "cobblestone"),
        (new[] { "copper" }, "raw_copper_block"),
        (new[] { "diamond", "emerald", "gold", "iron", "lapis" }, "stone"),
        (new[] { "ore" }, "coal_ore"),
        (new[] { "obsidian" }, "obsidian"),
        (new[] { "nether" }, "netherrack"),
        (new[] { "snow", "ice" }, "snow_block"),
        (new[] { "clay" }, "clay"),
        (new[] { "sand", "gravel", "dirt", "podzol", "mycel", "path", "farmland" }, "dirt"),
        (new[] { "stone" }, "stone"),
    };

    private static readonly Regex IgnoredSuffix = new(
        "(_sapling|_propagule|_crop|_stage\\d+|_door(_top|_bottom)?|_trapdoor|" +
        "_sign|_hanging_sign|_banner|_bed_.*|_candle(_lit)?|_button|" +
        "_pressure_plate|_fence(_gate)?|_wall(?!_torch)|_rail|_repeater|" +
        "_comparator|_piston|_observer|_hopper|_chest|_barrel|_furnace|" +
        "_table|_anvil|_grindstone|_loom|_lectern|_stonecutter|" +
        "_smithing|_campfire|_lantern|_chain|_scaffolding|_pot|_head|" +
        "_skull|_flower_pot|_coral_fan|_coral_wall_fan)$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly object Gate = new();
    private static Dictionary<string, BlockDef> _catalog = BuildCatalog();
    private static string[] _targets = BuildTargets(_catalog);

    /// <summary>Supported blocks, in UI order.</summary>
    public static IReadOnlyDictionary<string, BlockDef> Catalog => _catalog;

    /// <summary>All mapping targets: <c>none</c>, <c>ignore</c>, then the catalogue.</summary>
    public static IReadOnlyList<string> Targets => _targets;

    public static BlockDef? Get(string id) => _catalog.GetValueOrDefault(id ?? "");

    public static string DefaultShape(string id) => Get(id)?.DefaultShape ?? "cube";

    /// <summary>
    /// Shape family of one block-list row, for the shape filter: cube, stairs,
    /// slab, slope, cross (2D texture) or torch. An explicit mapping shape wins;
    /// otherwise the source suffix and the target default shape decide.
    /// </summary>
    public static string ShapeGroup(string source, string target, string shape)
    {
        string shortName = (source ?? "").Split(':').Last().ToLowerInvariant();
        string resolved = (shape ?? "").Trim().ToLowerInvariant();
        if (resolved.Length == 0 || resolved == "auto")
        {
            if (shortName.EndsWith("_stairs", StringComparison.Ordinal))
            {
                resolved = "stairs";
            }
            else if (shortName.EndsWith("_slab", StringComparison.Ordinal))
            {
                resolved = "slab_bottom";
            }
            else
            {
                resolved = DefaultShape(string.IsNullOrEmpty(target) ? shortName : target);
            }
        }

        return resolved switch
        {
            "stairs" or "stairslope" => "stairs",
            "slab_bottom" or "slab_top" => "slab",
            "cross" => "cross",
            "torch" or "wall_torch" => "torch",
            "path" or "slope" => "slope",
            _ => "cube",
        };
    }

    /// <summary>Default texture of a cross block: its own PNG, or the first half of a tall plant.</summary>
    private static string CrossBaseTexture(string name) => name switch
    {
        "tall_grass" => "tall_grass_bottom",
        "large_fern" => "large_fern_bottom",
        "lilac" => "lilac_bottom",
        "sunflower" => "sunflower_bottom",
        "rose_bush" => "rose_bush_bottom",
        "peony" => "peony_bottom",
        "pitcher_plant" => "pitcher_crop_bottom",
        "tall_seagrass" => "tall_seagrass_bottom",
        "sweet_berry_bush" => "sweet_berry_bush_stage0",
        "wheat" => "wheat_stage7",
        "carrots" => "carrots_stage3",
        "potatoes" => "potatoes_stage3",
        "beetroots" => "beetroots_stage3",
        "nether_wart" => "nether_wart_stage2",
        "cocoa" => "cocoa_stage2",
        _ => name,
    };

    /// <summary>
    /// Texture of one cross block state: a tall plant picks its top or bottom
    /// half, a crop its growth stage. Unknown states keep the block's own PNG.
    /// </summary>
    public static string CrossTexture(BlockState state)
    {
        string name = state.Short;
        bool upper = state.Prop("half") == "upper";
        return name switch
        {
            "tall_grass" => upper ? "tall_grass_top" : "tall_grass_bottom",
            "large_fern" => upper ? "large_fern_top" : "large_fern_bottom",
            "lilac" => upper ? "lilac_top" : "lilac_bottom",
            "sunflower" => upper ? "sunflower_top" : "sunflower_bottom",
            "rose_bush" => upper ? "rose_bush_top" : "rose_bush_bottom",
            "peony" => upper ? "peony_top" : "peony_bottom",
            "pitcher_plant" => upper ? "pitcher_crop_top" : "pitcher_crop_bottom",
            "tall_seagrass" => upper ? "tall_seagrass_top" : "tall_seagrass_bottom",
            "sweet_berry_bush" => "sweet_berry_bush_stage" + Stage(state.Prop("age"), 3),
            "wheat" => "wheat_stage" + Stage(state.Prop("age"), 7),
            "carrots" => "carrots_stage" + Stage(state.Prop("age"), 3),
            "potatoes" => "potatoes_stage" + Stage(state.Prop("age"), 3),
            "beetroots" => "beetroots_stage" + Stage(state.Prop("age"), 3),
            "nether_wart" => "nether_wart_stage" + Stage(state.Prop("age"), 2),
            "cocoa" => "cocoa_stage" + Stage(state.Prop("age"), 2),
            "mangrove_propagule" => state.Prop("hanging") == "true"
                ? "mangrove_propagule_hanging" : "mangrove_propagule",
            _ => name,
        };
    }

    private static int Stage(string text, int max) =>
        int.TryParse(text, out int age) ? Math.Clamp(age, 0, max) : 0;

    private static string? CopperBulbBase(string name)
    {
        string shortName = (name ?? "").Split(':').Last().ToLowerInvariant();
        if (shortName.StartsWith("waxed_", StringComparison.Ordinal))
        {
            shortName = shortName["waxed_".Length..];
        }

        return shortName is "copper_bulb" or "exposed_copper_bulb"
            or "weathered_copper_bulb" or "oxidized_copper_bulb"
            ? shortName
            : null;
    }

    /// <summary>True for the copper bulb family, waxed variants included.</summary>
    public static bool IsCopperBulb(string name) => CopperBulbBase(name) is not null;

    /// <summary>
    /// Texture of one copper bulb state: powered and lit pick their own PNG
    /// (<c>_powered</c>, <c>_lit</c>, <c>_lit_powered</c>), like the Minecraft
    /// blockstate. Applies only when the source and target are both copper bulbs
    /// (waxed bulbs reuse the unwaxed target); empty for any other block.
    /// </summary>
    public static string CopperBulbTexture(string source, string target, BlockState state)
    {
        string? targetBase = CopperBulbBase(target);
        if (targetBase is null || CopperBulbBase(source) is null)
        {
            return "";
        }

        bool lit = string.Equals(state.Prop("lit"), "true", StringComparison.OrdinalIgnoreCase);
        bool powered = string.Equals(state.Prop("powered"), "true", StringComparison.OrdinalIgnoreCase);
        return (lit, powered) switch
        {
            (true, true) => targetBase + "_lit_powered",
            (true, false) => targetBase + "_lit",
            (false, true) => targetBase + "_powered",
            _ => targetBase,
        };
    }

    /// <summary>Collision surface implied by a Minecraft block id (empty when none).</summary>
    public static string DefaultSurface(string name)
    {
        string shortName = (name ?? "").Split(':').Last().Split('[')[0].ToLowerInvariant();
        return DefaultSurfaces.GetValueOrDefault(shortName, "");
    }

    /// <summary>True for a block whose textures carry transparency and need the alpha layer.</summary>
    public static bool IsAlphaBlock(string name)
    {
        string shortName = (name ?? "").Split(':').Last().Split('[')[0].ToLowerInvariant();
        return shortName is "glass" or "ice" or "frosted_ice" or "slime_block" or "tinted_glass"
                or "copper_grate"
            || shortName.StartsWith("glass_", StringComparison.Ordinal)
            || shortName.EndsWith("_leaves", StringComparison.Ordinal)
            || shortName.EndsWith("_stained_glass", StringComparison.Ordinal)
            || shortName.EndsWith("_copper_grate", StringComparison.Ordinal);
    }

    /// <summary>
    /// True for a texture that must blend in the transparent layer instead of
    /// the hard cutout layer: water and semi-transparent blocks (ice, slime,
    /// stained glass, tinted glass, frosted ice).
    /// </summary>
    public static bool IsTranslucentTexture(string texture)
    {
        string name = (texture ?? "").Split(':').Last().Split('[')[0].ToLowerInvariant();
        return name is "water_still" or "water_flow" or "ice" or "slime_block" or "tinted_glass"
            || name.StartsWith("frosted_ice_", StringComparison.Ordinal)
            || name.EndsWith("_stained_glass", StringComparison.Ordinal);
    }

    /// <summary>True for a Minecraft id that is not a solid cube by default.</summary>
    public static bool IsIgnored(string name)
    {
        string shortName = (name ?? "").Split(':').Last().Split('[')[0].ToLowerInvariant();
        if (CrossBlocks.Contains(shortName))
        {
            return false;
        }

        if (_catalog.ContainsKey(shortName) && TorchBlocks.Contains(shortName))
        {
            return false;
        }

        // a full cube, even though the suffix rule would drop it: the -_lantern
        // rule is meant for the thin lanterns, not for these two
        if (shortName is "sea_lantern" or "jack_o_lantern")
        {
            return false;
        }

        return IgnoreBlocks.Contains(shortName) || IgnoredSuffix.IsMatch(shortName);
    }

    /// <summary>
    /// True for a block that stops Mario. Cross plants never do: they have no
    /// collision, so they are not a floor, a ceiling or a spawn support.
    /// </summary>
    public static bool IsSolidAt(Structure? structure, int x, int y, int z)
    {
        BlockState? state = structure?.At(x, y, z);
        return state is not null && !state.IsAir && !CrossBlocks.Contains(state.Short);
    }

    /// <summary>
    /// True for a block that gives a walkable floor: air, plants, torches,
    /// water, lava and ignored blocks (fences, barriers, lights, ...) do not
    /// count. Full cubes, slabs, stairs and other solid blocks do.
    /// </summary>
    public static bool IsWalkableGroundAt(Structure? structure, int x, int y, int z)
    {
        BlockState? state = structure?.At(x, y, z);
        if (state is null || state.IsAir)
        {
            return false;
        }

        string shortName = state.Short;
        if (CrossBlocks.Contains(shortName) || TorchBlocks.Contains(shortName)
            || WaterBlocks.Contains(shortName) || shortName is "lava" or "flowing_lava")
        {
            return false;
        }

        return !IsIgnored(shortName);
    }

    /// <summary>Best supported block for an arbitrary <c>minecraft:xxx</c> name.</summary>
    public static string GuessTarget(string name)
    {
        string shortName = (name ?? "").Split(':').Last();
        if (IsIgnored(shortName))
        {
            return IgnoreTarget;
        }

        if (_catalog.ContainsKey(shortName))
        {
            return shortName;
        }

        // waxed copper reuses the unwaxed block's textures
        if (shortName.StartsWith("waxed_", StringComparison.Ordinal))
        {
            return GuessTarget(shortName["waxed_".Length..]);
        }

        // a shape variant keeps the texture of its base block: white_wool_slab
        // -> white_wool, oak_stairs -> oak_planks, purpur_slab -> purpur_block
        return GuessSuffixTarget(shortName) ?? GuessRuleTarget(shortName);
    }

    /// <summary>
    /// Fix an old automatic mapping when the source block is now in the
    /// catalogue and the stored target is the coarse fallback the old guess
    /// rules gave (oak_log for any wood, sandstone for any sandstone, dirt for
    /// podzol...). A hand-picked target that differs from that fallback is kept.
    /// </summary>
    public static string MigrateTarget(string name, string target)
    {
        string shortName = (name ?? "").Split(':').Last();
        if (string.IsNullOrEmpty(shortName) || string.IsNullOrEmpty(target)
            || shortName == target || IsIgnored(shortName))
        {
            return target;
        }

        if (_catalog.TryGetValue(shortName, out BlockDef? definition))
        {
            return (definition.DefaultShape == "cube" || definition.DefaultShape == "path")
                && target == GuessRuleTarget(shortName)
                ? shortName
                : target;
        }

        string? suffixTarget = GuessSuffixTarget(shortName);
        return suffixTarget is not null && target == GuessRuleTarget(shortName)
            ? suffixTarget
            : target;
    }

    private static string? GuessSuffixTarget(string shortName)
    {
        foreach (string suffix in new[] { "_slab", "_stairs" })
        {
            if (!shortName.EndsWith(suffix, StringComparison.Ordinal))
            {
                continue;
            }

            string baseName = shortName[..^suffix.Length];
            foreach (string candidate in new[]
                     { baseName, baseName + "_planks", baseName + "s", baseName + "_block" })
            {
                if (_catalog.ContainsKey(candidate))
                {
                    return candidate;
                }
            }
        }

        return null;
    }

    private static string GuessRuleTarget(string shortName)
    {
        foreach ((string[] needles, string target) in GuessRules)
        {
            if (needles.Any(n => shortName.Contains(n, StringComparison.Ordinal)))
            {
                return target;
            }
        }

        return "stone";
    }

    public static string CatalogLabel(string blockId, string lang = "en")
    {
        BlockDef? definition = Get(blockId);
        if (definition is null)
        {
            return blockId;
        }

        string label = lang == "en" ? definition.LabelEn : definition.LabelFr;
        if (!string.IsNullOrEmpty(label))
        {
            return label;
        }

        return Titleize(blockId.Replace('_', ' '));
    }

    /// <summary>
    /// Register every PNG of the texture pack as a generic target (same PNG on
    /// all six faces).  Keeps the picker complete without a version list.
    /// </summary>
    public static void EnsureCatalog(string assetsDir)
    {
        string? blockDir = BlockTextures.BlockTextureDir(assetsDir ?? "");
        if (blockDir is null)
        {
            return;
        }

        string[] files;
        try
        {
            files = Directory.GetFiles(blockDir, "*.png");
        }
        catch (Exception)
        {
            return;
        }

        lock (Gate)
        {
            // Copy-on-write: the UI may enumerate the catalogue on another
            // thread while the pack is scanned.
            Dictionary<string, BlockDef>? updated = null;
            foreach (string file in files.OrderBy(f => f, StringComparer.Ordinal))
            {
                string name = Path.GetFileNameWithoutExtension(file);
                if (string.IsNullOrEmpty(name) || _catalog.ContainsKey(name))
                {
                    continue;
                }

                string pretty = Titleize(name.Replace('_', ' '));
                updated ??= new Dictionary<string, BlockDef>(_catalog, StringComparer.Ordinal);
                updated[name] = C(name, en: pretty, fr: pretty);
            }

            if (updated is not null)
            {
                _catalog = updated;
                _targets = BuildTargets(updated);
            }
        }
    }

    private static string Titleize(string value)
    {
        string lower = value.ToLowerInvariant();
        return CultureInfo.InvariantCulture.TextInfo.ToTitleCase(lower);
    }

    private static string[] BuildTargets(IReadOnlyDictionary<string, BlockDef> catalog) =>
        new[] { NoneTarget, IgnoreTarget }.Concat(catalog.Keys).ToArray();

    private static BlockDef C(
        string top,
        string? side = null,
        string? bottom = null,
        BlockTintGroup tintGroup = BlockTintGroup.None,
        string shape = "cube",
        string en = "",
        string fr = "")
    {
        string sideName = side ?? top;
        return new BlockDef(top, sideName, bottom ?? sideName, tintGroup, shape, en, fr);
    }

    private static Dictionary<string, BlockDef> BuildCatalog()
    {
        var catalog = new Dictionary<string, BlockDef>(StringComparer.Ordinal)
        {
            // requested core set
            ["dirt"] = C("dirt", en: "Dirt", fr: "Terre"),
            ["stone"] = C("stone", en: "Stone", fr: "Pierre"),
            ["grass_block"] = C("grass_block_top", "grass_block_side", "dirt",
                BlockTintGroup.GrassBlock, en: "Grass block", fr: "Bloc d'herbe"),
            ["sand"] = C("sand", en: "Sand", fr: "Sable"),
            ["gravel"] = C("gravel", en: "Gravel", fr: "Gravier"),
            ["stone_bricks"] = C("stone_bricks", en: "Stone bricks", fr: "Briques de pierre"),
            // common companions
            ["cobblestone"] = C("cobblestone", en: "Cobblestone", fr: "Pavé"),
            ["mossy_cobblestone"] = C("mossy_cobblestone", en: "Mossy cobblestone", fr: "Pavé moussu"),
            ["smooth_stone"] = C("smooth_stone", en: "Smooth stone", fr: "Pierre lisse"),
            ["bricks"] = C("bricks", en: "Bricks", fr: "Briques"),
            // brick family
            ["mossy_stone_bricks"] = C("mossy_stone_bricks", en: "Mossy stone bricks", fr: "Briques de pierre moussues"),
            ["cracked_stone_bricks"] = C("cracked_stone_bricks", en: "Cracked stone bricks", fr: "Briques de pierre fissurées"),
            ["chiseled_stone_bricks"] = C("chiseled_stone_bricks", en: "Chiseled stone bricks", fr: "Briques de pierre sculptées"),
            ["deepslate_bricks"] = C("deepslate_bricks", en: "Deepslate bricks", fr: "Briques d'ardoise des abîmes"),
            ["cracked_deepslate_bricks"] = C("cracked_deepslate_bricks", en: "Cracked deepslate bricks", fr: "Briques d'ardoise fissurées"),
            ["deepslate_tiles"] = C("deepslate_tiles", en: "Deepslate tiles", fr: "Carreaux d'ardoise des abîmes"),
            ["cracked_deepslate_tiles"] = C("cracked_deepslate_tiles", en: "Cracked deepslate tiles", fr: "Carreaux d'ardoise fissurés"),
            ["nether_bricks"] = C("nether_bricks", en: "Nether bricks", fr: "Briques du Nether"),
            ["cracked_nether_bricks"] = C("cracked_nether_bricks", en: "Cracked nether bricks", fr: "Briques du Nether fissurées"),
            ["chiseled_nether_bricks"] = C("chiseled_nether_bricks", en: "Chiseled nether bricks", fr: "Briques du Nether sculptées"),
            ["red_nether_bricks"] = C("red_nether_bricks", en: "Red nether bricks", fr: "Briques du Nether rouges"),
            ["mud_bricks"] = C("mud_bricks", en: "Mud bricks", fr: "Briques de boue"),
            ["quartz_bricks"] = C("quartz_bricks", en: "Quartz bricks", fr: "Briques de quartz"),
            ["end_stone_bricks"] = C("end_stone_bricks", en: "End stone bricks", fr: "Briques de pierre de l'End"),
            ["prismarine_bricks"] = C("prismarine_bricks", en: "Prismarine bricks", fr: "Briques de prismarine"),
            ["polished_blackstone_bricks"] = C("polished_blackstone_bricks", en: "Polished blackstone bricks", fr: "Briques de basalte noir poli"),
            ["cracked_polished_blackstone_bricks"] = C("cracked_polished_blackstone_bricks", en: "Cracked polished blackstone bricks", fr: "Briques de basalte noir fissurées"),
            ["tuff_bricks"] = C("tuff_bricks", en: "Tuff bricks", fr: "Briques de tuf"),
            ["chiseled_tuff_bricks"] = C("chiseled_tuff_bricks_top", "chiseled_tuff_bricks", "chiseled_tuff_bricks_top",
                en: "Chiseled tuff bricks", fr: "Briques de tuf sculptées"),
            ["resin_bricks"] = C("resin_bricks", en: "Resin bricks", fr: "Briques de résine"),
            ["chiseled_resin_bricks"] = C("chiseled_resin_bricks", en: "Chiseled resin bricks", fr: "Briques de résine sculptées"),
            ["cinnabar_bricks"] = C("cinnabar_bricks", en: "Cinnabar bricks", fr: "Briques de cinabre"),
            ["sulfur_bricks"] = C("sulfur_bricks", en: "Sulfur bricks", fr: "Briques de soufre"),
            ["oak_planks"] = C("oak_planks", en: "Oak planks", fr: "Planches de chêne"),
            ["oak_log"] = C("oak_log_top", "oak_log", "oak_log_top", en: "Oak log", fr: "Bûche de chêne"),
            ["oak_wood"] = C("oak_log", en: "Oak wood", fr: "Bois de chêne"),
            ["stripped_oak_log"] = C("stripped_oak_log_top", "stripped_oak_log", "stripped_oak_log_top",
                en: "Stripped oak log", fr: "Bûche de chêne écorcée"),
            ["stripped_oak_wood"] = C("stripped_oak_log", en: "Stripped oak wood", fr: "Bois de chêne écorcé"),
            ["oak_leaves"] = C("oak_leaves", tintGroup: BlockTintGroup.Leaves, en: "Oak leaves", fr: "Feuilles"),
            // wood families: log = bark top/bottom + side, wood = bark on all
            // six faces, stripped variants replace the bark with the stripped
            // textures; leaves are tinted only when the PNG is greyscale
            ["spruce_planks"] = C("spruce_planks", en: "Spruce planks", fr: "Planches de sapin"),
            ["spruce_log"] = C("spruce_log_top", "spruce_log", "spruce_log_top", en: "Spruce log", fr: "Bûche de sapin"),
            ["spruce_wood"] = C("spruce_log", en: "Spruce wood", fr: "Bois de sapin"),
            ["stripped_spruce_log"] = C("stripped_spruce_log_top", "stripped_spruce_log", "stripped_spruce_log_top",
                en: "Stripped spruce log", fr: "Bûche de sapin écorcée"),
            ["stripped_spruce_wood"] = C("stripped_spruce_log", en: "Stripped spruce wood", fr: "Bois de sapin écorcé"),
            ["spruce_leaves"] = C("spruce_leaves", tintGroup: BlockTintGroup.Leaves, en: "Spruce leaves", fr: "Feuilles de sapin"),
            ["birch_planks"] = C("birch_planks", en: "Birch planks", fr: "Planches de bouleau"),
            ["birch_log"] = C("birch_log_top", "birch_log", "birch_log_top", en: "Birch log", fr: "Bûche de bouleau"),
            ["birch_wood"] = C("birch_log", en: "Birch wood", fr: "Bois de bouleau"),
            ["stripped_birch_log"] = C("stripped_birch_log_top", "stripped_birch_log", "stripped_birch_log_top",
                en: "Stripped birch log", fr: "Bûche de bouleau écorcée"),
            ["stripped_birch_wood"] = C("stripped_birch_log", en: "Stripped birch wood", fr: "Bois de bouleau écorcé"),
            ["birch_leaves"] = C("birch_leaves", tintGroup: BlockTintGroup.Leaves, en: "Birch leaves", fr: "Feuilles de bouleau"),
            ["jungle_planks"] = C("jungle_planks", en: "Jungle planks", fr: "Planches d'acajou"),
            ["jungle_log"] = C("jungle_log_top", "jungle_log", "jungle_log_top", en: "Jungle log", fr: "Bûche d'acajou"),
            ["jungle_wood"] = C("jungle_log", en: "Jungle wood", fr: "Bois d'acajou"),
            ["stripped_jungle_log"] = C("stripped_jungle_log_top", "stripped_jungle_log", "stripped_jungle_log_top",
                en: "Stripped jungle log", fr: "Bûche d'acajou écorcée"),
            ["stripped_jungle_wood"] = C("stripped_jungle_log", en: "Stripped jungle wood", fr: "Bois d'acajou écorcé"),
            ["jungle_leaves"] = C("jungle_leaves", tintGroup: BlockTintGroup.Leaves, en: "Jungle leaves", fr: "Feuilles d'acajou"),
            ["acacia_planks"] = C("acacia_planks", en: "Acacia planks", fr: "Planches d'acacia"),
            ["acacia_log"] = C("acacia_log_top", "acacia_log", "acacia_log_top", en: "Acacia log", fr: "Bûche d'acacia"),
            ["acacia_wood"] = C("acacia_log", en: "Acacia wood", fr: "Bois d'acacia"),
            ["stripped_acacia_log"] = C("stripped_acacia_log_top", "stripped_acacia_log", "stripped_acacia_log_top",
                en: "Stripped acacia log", fr: "Bûche d'acacia écorcée"),
            ["stripped_acacia_wood"] = C("stripped_acacia_log", en: "Stripped acacia wood", fr: "Bois d'acacia écorcé"),
            ["acacia_leaves"] = C("acacia_leaves", tintGroup: BlockTintGroup.Leaves, en: "Acacia leaves", fr: "Feuilles d'acacia"),
            ["dark_oak_planks"] = C("dark_oak_planks", en: "Dark oak planks", fr: "Planches de chêne noir"),
            ["dark_oak_log"] = C("dark_oak_log_top", "dark_oak_log", "dark_oak_log_top", en: "Dark oak log", fr: "Bûche de chêne noir"),
            ["dark_oak_wood"] = C("dark_oak_log", en: "Dark oak wood", fr: "Bois de chêne noir"),
            ["stripped_dark_oak_log"] = C("stripped_dark_oak_log_top", "stripped_dark_oak_log", "stripped_dark_oak_log_top",
                en: "Stripped dark oak log", fr: "Bûche de chêne noir écorcée"),
            ["stripped_dark_oak_wood"] = C("stripped_dark_oak_log", en: "Stripped dark oak wood", fr: "Bois de chêne noir écorcé"),
            ["dark_oak_leaves"] = C("dark_oak_leaves", tintGroup: BlockTintGroup.Leaves, en: "Dark oak leaves", fr: "Feuilles de chêne noir"),
            ["mangrove_planks"] = C("mangrove_planks", en: "Mangrove planks", fr: "Planches de palétuvier"),
            ["mangrove_log"] = C("mangrove_log_top", "mangrove_log", "mangrove_log_top", en: "Mangrove log", fr: "Bûche de palétuvier"),
            ["mangrove_wood"] = C("mangrove_log", en: "Mangrove wood", fr: "Bois de palétuvier"),
            ["stripped_mangrove_log"] = C("stripped_mangrove_log_top", "stripped_mangrove_log", "stripped_mangrove_log_top",
                en: "Stripped mangrove log", fr: "Bûche de palétuvier écorcée"),
            ["stripped_mangrove_wood"] = C("stripped_mangrove_log", en: "Stripped mangrove wood", fr: "Bois de palétuvier écorcé"),
            ["mangrove_leaves"] = C("mangrove_leaves", tintGroup: BlockTintGroup.Leaves, en: "Mangrove leaves", fr: "Feuilles de palétuvier"),
            ["cherry_planks"] = C("cherry_planks", en: "Cherry planks", fr: "Planches de cerisier"),
            ["cherry_log"] = C("cherry_log_top", "cherry_log", "cherry_log_top", en: "Cherry log", fr: "Bûche de cerisier"),
            ["cherry_wood"] = C("cherry_log", en: "Cherry wood", fr: "Bois de cerisier"),
            ["stripped_cherry_log"] = C("stripped_cherry_log_top", "stripped_cherry_log", "stripped_cherry_log_top",
                en: "Stripped cherry log", fr: "Bûche de cerisier écorcée"),
            ["stripped_cherry_wood"] = C("stripped_cherry_log", en: "Stripped cherry wood", fr: "Bois de cerisier écorcé"),
            ["cherry_leaves"] = C("cherry_leaves", en: "Cherry leaves", fr: "Feuilles de cerisier"),
            ["pale_oak_planks"] = C("pale_oak_planks", en: "Pale oak planks", fr: "Planches de chêne pâle"),
            ["pale_oak_log"] = C("pale_oak_log_top", "pale_oak_log", "pale_oak_log_top", en: "Pale oak log", fr: "Bûche de chêne pâle"),
            ["pale_oak_wood"] = C("pale_oak_log", en: "Pale oak wood", fr: "Bois de chêne pâle"),
            ["stripped_pale_oak_log"] = C("stripped_pale_oak_log_top", "stripped_pale_oak_log", "stripped_pale_oak_log_top",
                en: "Stripped pale oak log", fr: "Bûche de chêne pâle écorcée"),
            ["stripped_pale_oak_wood"] = C("stripped_pale_oak_log", en: "Stripped pale oak wood", fr: "Bois de chêne pâle écorcé"),
            ["pale_oak_leaves"] = C("pale_oak_leaves", en: "Pale oak leaves", fr: "Feuilles de chêne pâle"),
            ["poplar_planks"] = C("poplar_planks", en: "Poplar planks", fr: "Planches de peuplier"),
            ["poplar_log"] = C("poplar_log_top", "poplar_log", "poplar_log_top", en: "Poplar log", fr: "Bûche de peuplier"),
            ["poplar_wood"] = C("poplar_log", en: "Poplar wood", fr: "Bois de peuplier"),
            ["stripped_poplar_log"] = C("stripped_poplar_log_top", "stripped_poplar_log", "stripped_poplar_log_top",
                en: "Stripped poplar log", fr: "Bûche de peuplier écorcée"),
            ["stripped_poplar_wood"] = C("stripped_poplar_log", en: "Stripped poplar wood", fr: "Bois de peuplier écorcé"),
            ["crimson_planks"] = C("crimson_planks", en: "Crimson planks", fr: "Planches carmin"),
            ["crimson_stem"] = C("crimson_stem_top", "crimson_stem", "crimson_stem_top", en: "Crimson stem", fr: "Tige carmin"),
            ["crimson_hyphae"] = C("crimson_stem", en: "Crimson hyphae", fr: "Hyphes carmin"),
            ["stripped_crimson_stem"] = C("stripped_crimson_stem_top", "stripped_crimson_stem", "stripped_crimson_stem_top",
                en: "Stripped crimson stem", fr: "Tige carmin écorcée"),
            ["stripped_crimson_hyphae"] = C("stripped_crimson_stem", en: "Stripped crimson hyphae", fr: "Hyphes carmin écorcées"),
            ["warped_planks"] = C("warped_planks", en: "Warped planks", fr: "Planches déformées"),
            ["warped_stem"] = C("warped_stem_top", "warped_stem", "warped_stem_top", en: "Warped stem", fr: "Tige déformée"),
            ["warped_hyphae"] = C("warped_stem", en: "Warped hyphae", fr: "Hyphes déformées"),
            ["stripped_warped_stem"] = C("stripped_warped_stem_top", "stripped_warped_stem", "stripped_warped_stem_top",
                en: "Stripped warped stem", fr: "Tige déformée écorcée"),
            ["stripped_warped_hyphae"] = C("stripped_warped_stem", en: "Stripped warped hyphae", fr: "Hyphes déformées écorcées"),
            ["bamboo_planks"] = C("bamboo_planks", en: "Bamboo planks", fr: "Planches de bambou"),
            ["bamboo_mosaic"] = C("bamboo_mosaic", en: "Bamboo mosaic", fr: "Mosaïque de bambou"),
            ["bamboo_block"] = C("bamboo_block_top", "bamboo_block", "bamboo_block_top", en: "Block of bamboo", fr: "Bloc de bambou"),
            ["stripped_bamboo_block"] = C("stripped_bamboo_block_top", "stripped_bamboo_block", "stripped_bamboo_block_top",
                en: "Stripped block of bamboo", fr: "Bloc de bambou écorcé"),
            ["glass"] = C("glass", en: "Glass", fr: "Verre"),
            ["tinted_glass"] = C("tinted_glass", en: "Tinted glass", fr: "Verre teinté"),
            ["white_stained_glass"] = C("white_stained_glass", en: "White stained glass", fr: "Verre coloré blanc"),
            ["orange_stained_glass"] = C("orange_stained_glass", en: "Orange stained glass", fr: "Verre coloré orange"),
            ["magenta_stained_glass"] = C("magenta_stained_glass", en: "Magenta stained glass", fr: "Verre coloré magenta"),
            ["light_blue_stained_glass"] = C("light_blue_stained_glass", en: "Light blue stained glass", fr: "Verre coloré bleu clair"),
            ["yellow_stained_glass"] = C("yellow_stained_glass", en: "Yellow stained glass", fr: "Verre coloré jaune"),
            ["lime_stained_glass"] = C("lime_stained_glass", en: "Lime stained glass", fr: "Verre coloré vert citron"),
            ["pink_stained_glass"] = C("pink_stained_glass", en: "Pink stained glass", fr: "Verre coloré rose"),
            ["gray_stained_glass"] = C("gray_stained_glass", en: "Gray stained glass", fr: "Verre coloré gris"),
            ["light_gray_stained_glass"] = C("light_gray_stained_glass", en: "Light gray stained glass", fr: "Verre coloré gris clair"),
            ["cyan_stained_glass"] = C("cyan_stained_glass", en: "Cyan stained glass", fr: "Verre coloré cyan"),
            ["purple_stained_glass"] = C("purple_stained_glass", en: "Purple stained glass", fr: "Verre coloré violet"),
            ["blue_stained_glass"] = C("blue_stained_glass", en: "Blue stained glass", fr: "Verre coloré bleu"),
            ["brown_stained_glass"] = C("brown_stained_glass", en: "Brown stained glass", fr: "Verre coloré marron"),
            ["green_stained_glass"] = C("green_stained_glass", en: "Green stained glass", fr: "Verre coloré vert"),
            ["red_stained_glass"] = C("red_stained_glass", en: "Red stained glass", fr: "Verre coloré rouge"),
            ["black_stained_glass"] = C("black_stained_glass", en: "Black stained glass", fr: "Verre coloré noir"),
            ["sandstone"] = C("sandstone_top", "sandstone", "sandstone_bottom", en: "Sandstone", fr: "Grès"),
            ["andesite"] = C("andesite", en: "Andesite", fr: "Andésite"),
            ["granite"] = C("granite", en: "Granite", fr: "Granite"),
            ["diorite"] = C("diorite", en: "Diorite", fr: "Diorite"),
            ["deepslate"] = C("deepslate_top", "deepslate", "deepslate_top", en: "Deepslate", fr: "Ardoise des abîmes"),
            ["iron_block"] = C("iron_block", en: "Iron block", fr: "Bloc de fer"),
            ["gold_block"] = C("gold_block", en: "Gold block", fr: "Bloc d'or"),
            ["diamond_block"] = C("diamond_block", en: "Diamond block", fr: "Bloc de diamant"),
            ["emerald_block"] = C("emerald_block", en: "Emerald block", fr: "Bloc d'émeraude"),
            ["lapis_block"] = C("lapis_block", en: "Lapis block", fr: "Bloc de lapis"),
            ["coal_ore"] = C("coal_ore", en: "Coal ore", fr: "Minerai de charbon"),
            ["iron_ore"] = C("iron_ore", en: "Iron ore", fr: "Minerai de fer"),
            ["raw_copper_block"] = C("raw_copper_block", en: "Raw copper", fr: "Cuivre brut"),
            ["obsidian"] = C("obsidian", en: "Obsidian", fr: "Obsidienne"),
            ["netherrack"] = C("netherrack", en: "Netherrack", fr: "Netherrack"),
            ["snow_block"] = C("snow", en: "Snow", fr: "Neige"),
            ["clay"] = C("clay", en: "Clay", fr: "Argile"),
            // all 16 wool colours
            ["white_wool"] = C("white_wool", en: "White wool", fr: "Laine blanche"),
            ["orange_wool"] = C("orange_wool", en: "Orange wool", fr: "Laine orange"),
            ["magenta_wool"] = C("magenta_wool", en: "Magenta wool", fr: "Laine magenta"),
            ["light_blue_wool"] = C("light_blue_wool", en: "Light blue wool", fr: "Laine bleu clair"),
            ["yellow_wool"] = C("yellow_wool", en: "Yellow wool", fr: "Laine jaune"),
            ["lime_wool"] = C("lime_wool", en: "Lime wool", fr: "Laine vert citron"),
            ["pink_wool"] = C("pink_wool", en: "Pink wool", fr: "Laine rose"),
            ["gray_wool"] = C("gray_wool", en: "Gray wool", fr: "Laine grise"),
            ["light_gray_wool"] = C("light_gray_wool", en: "Light gray wool", fr: "Laine gris clair"),
            ["cyan_wool"] = C("cyan_wool", en: "Cyan wool", fr: "Laine cyan"),
            ["purple_wool"] = C("purple_wool", en: "Purple wool", fr: "Laine violette"),
            ["blue_wool"] = C("blue_wool", en: "Blue wool", fr: "Laine bleue"),
            ["brown_wool"] = C("brown_wool", en: "Brown wool", fr: "Laine marron"),
            ["green_wool"] = C("green_wool", en: "Green wool", fr: "Laine verte"),
            ["red_wool"] = C("red_wool", en: "Red wool", fr: "Laine rouge"),
            ["black_wool"] = C("black_wool", en: "Black wool", fr: "Laine noire"),
            ["melon"] = C("melon_top", "melon_side", "melon_top", en: "Melon", fr: "Melon"),
            // blocks that imply their own collision surface
            ["ice"] = C("ice", en: "Ice", fr: "Glace"),
            ["packed_ice"] = C("packed_ice", en: "Packed ice", fr: "Glace compacte"),
            ["blue_ice"] = C("blue_ice", en: "Blue ice", fr: "Glace bleue"),
            ["slime_block"] = C("slime_block", en: "Slime block", fr: "Bloc de slime"),
            ["soul_sand"] = C("soul_sand", en: "Soul sand", fr: "Sable des âmes"),
            ["soul_soil"] = C("soul_soil", en: "Soul soil", fr: "Terre des âmes"),
            ["lava"] = C("lava_still", en: "Lava", fr: "Lave"),
            ["water"] = C("water_still", en: "Water", fr: "Eau"),
            ["flowing_lava"] = C("lava_flow", en: "Flowing lava", fr: "Lave qui coule"),
            ["flowing_water"] = C("water_flow", en: "Flowing water", fr: "Eau qui coule"),
            // underwater plants: water cells that also draw their crossed quads
            ["seagrass"] = C("seagrass", shape: "cross", en: "Seagrass", fr: "Herbe marine"),
            ["tall_seagrass"] = C("tall_seagrass_bottom", shape: "cross", en: "Tall seagrass", fr: "Grande herbe marine"),
            ["kelp"] = C("kelp", shape: "cross", en: "Kelp", fr: "Varech"),
            ["kelp_plant"] = C("kelp_plant", shape: "cross", en: "Kelp plant", fr: "Tige de varech"),
            // full cubes whose top, side and bottom use different PNGs
            ["red_sandstone"] = C("red_sandstone_top", "red_sandstone", "red_sandstone_bottom",
                en: "Red sandstone", fr: "Grès rouge"),
            ["cut_sandstone"] = C("sandstone_top", "cut_sandstone", "sandstone_top",
                en: "Cut sandstone", fr: "Grès taillé"),
            ["cut_red_sandstone"] = C("red_sandstone_top", "cut_red_sandstone", "red_sandstone_top",
                en: "Cut red sandstone", fr: "Grès rouge taillé"),
            ["chiseled_sandstone"] = C("sandstone_top", "chiseled_sandstone", "sandstone_top",
                en: "Chiseled sandstone", fr: "Grès sculpté"),
            ["chiseled_red_sandstone"] = C("red_sandstone_top", "chiseled_red_sandstone", "red_sandstone_top",
                en: "Chiseled red sandstone", fr: "Grès rouge sculpté"),
            ["smooth_sandstone"] = C("sandstone_top", en: "Smooth sandstone", fr: "Grès lisse"),
            ["smooth_red_sandstone"] = C("red_sandstone_top", en: "Smooth red sandstone", fr: "Grès rouge lisse"),
            ["podzol"] = C("podzol_top", "podzol_side", "dirt", en: "Podzol", fr: "Podzol"),
            ["mycelium"] = C("mycelium_top", "mycelium_side", "dirt", en: "Mycelium", fr: "Mycélium"),
            ["dirt_path"] = C("dirt_path_top", "dirt_path_side", "dirt", shape: "path",
                en: "Dirt path", fr: "Chemin de terre"),
            ["farmland"] = C("farmland", "dirt", "dirt", en: "Farmland", fr: "Terre labourée"),
            ["crimson_nylium"] = C("crimson_nylium", "crimson_nylium_side", "netherrack",
                en: "Crimson nylium", fr: "Nylium carmin"),
            ["warped_nylium"] = C("warped_nylium", "warped_nylium_side", "netherrack",
                en: "Warped nylium", fr: "Nylium déformé"),
            ["bookshelf"] = C("oak_planks", "bookshelf", "oak_planks", en: "Bookshelf", fr: "Bibliothèque"),
            ["hay_block"] = C("hay_block_top", "hay_block_side", "hay_block_top", en: "Hay bale", fr: "Botte de foin"),
            ["cactus"] = C("cactus_top", "cactus_side", "cactus_bottom", en: "Cactus", fr: "Cactus"),
            ["chiseled_quartz_block"] = C("chiseled_quartz_block_top", "chiseled_quartz_block", "chiseled_quartz_block_top",
                en: "Chiseled quartz block", fr: "Bloc de quartz sculpté"),
            ["smooth_quartz"] = C("quartz_block_bottom", en: "Smooth quartz", fr: "Quartz lisse"),
            ["chiseled_tuff"] = C("chiseled_tuff_top", "chiseled_tuff", "chiseled_tuff_top",
                en: "Chiseled tuff", fr: "Tuf sculpté"),
            ["blackstone"] = C("blackstone_top", "blackstone", "blackstone_top", en: "Blackstone", fr: "Basalte noir"),
            ["lodestone"] = C("lodestone_top", "lodestone_side", "lodestone_top", en: "Lodestone", fr: "Magnétite"),
            ["mangrove_roots"] = C("mangrove_roots_top", "mangrove_roots_side", "mangrove_roots_top",
                en: "Mangrove roots", fr: "Racines de palétuvier"),
            ["muddy_mangrove_roots"] = C("muddy_mangrove_roots_top", "muddy_mangrove_roots_side", "muddy_mangrove_roots_top",
                en: "Muddy mangrove roots", fr: "Racines de palétuvier boueuses"),
            ["reinforced_deepslate"] = C("reinforced_deepslate_top", "reinforced_deepslate_side", "reinforced_deepslate_bottom",
                en: "Reinforced deepslate", fr: "Ardoise des abîmes renforcée"),
            ["creaking_heart"] = C("creaking_heart_top", "creaking_heart", "creaking_heart_top",
                en: "Creaking heart", fr: "Cœur de grinceur"),
            ["jukebox"] = C("jukebox_top", "jukebox_side", "jukebox_side", en: "Jukebox", fr: "Juke-box"),
            ["smoker"] = C("smoker_top", "smoker_front", "smoker_bottom", en: "Smoker", fr: "Fumoir"),
            ["beehive"] = C("beehive_end", "beehive_front", "beehive_end", en: "Beehive", fr: "Ruche"),
            ["bee_nest"] = C("bee_nest_top", "bee_nest_front", "bee_nest_bottom", en: "Bee nest", fr: "Nid d'abeilles"),
            ["dispenser"] = C("furnace_top", "dispenser_front", "furnace_top", en: "Dispenser", fr: "Distributeur"),
            ["dropper"] = C("furnace_top", "dropper_front", "furnace_top", en: "Dropper", fr: "Dropper"),
            ["sculk_catalyst"] = C("sculk_catalyst_top", "sculk_catalyst_side", "sculk_catalyst_bottom",
                en: "Sculk catalyst", fr: "Catalyseur sculk"),
            ["chiseled_bookshelf"] = C("chiseled_bookshelf_top", "chiseled_bookshelf_side", "chiseled_bookshelf_top",
                en: "Chiseled bookshelf", fr: "Bibliothèque sculptée"),
            ["trial_spawner"] = C("trial_spawner_top_inactive", "trial_spawner_side_inactive", "trial_spawner_bottom",
                en: "Trial spawner", fr: "Générateur d'épreuves"),
            ["vault"] = C("vault_top", "vault_front_off", "vault_bottom", en: "Vault", fr: "Coffre-fort"),
            ["crafter"] = C("crafter_top", "crafter_north", "crafter_bottom", en: "Crafter", fr: "Fabricateur"),
            ["respawn_anchor"] = C("respawn_anchor_top_off", "respawn_anchor_side0", "respawn_anchor_bottom",
                en: "Respawn anchor", fr: "Ancre de réapparition"),
            ["frosted_ice"] = C("frosted_ice_0", en: "Frosted ice", fr: "Glace givrée"),
            ["suspicious_sand"] = C("suspicious_sand_0", en: "Suspicious sand", fr: "Sable suspect"),
            ["suspicious_gravel"] = C("suspicious_gravel_0", en: "Suspicious gravel", fr: "Gravier suspect"),
            // copper family: each oxidation stage has its own cube_all PNG;
            // waxed variants reuse the unwaxed target (see GuessTarget)
            ["copper_block"] = C("copper_block", en: "Block of copper", fr: "Bloc de cuivre"),
            ["exposed_copper"] = C("exposed_copper", en: "Exposed copper", fr: "Cuivre exposé"),
            ["weathered_copper"] = C("weathered_copper", en: "Weathered copper", fr: "Cuivre altéré"),
            ["oxidized_copper"] = C("oxidized_copper", en: "Oxidized copper", fr: "Cuivre oxydé"),
            ["cut_copper"] = C("cut_copper", en: "Cut copper", fr: "Cuivre taillé"),
            ["exposed_cut_copper"] = C("exposed_cut_copper", en: "Exposed cut copper", fr: "Cuivre taillé exposé"),
            ["weathered_cut_copper"] = C("weathered_cut_copper", en: "Weathered cut copper", fr: "Cuivre taillé altéré"),
            ["oxidized_cut_copper"] = C("oxidized_cut_copper", en: "Oxidized cut copper", fr: "Cuivre taillé oxydé"),
            ["chiseled_copper"] = C("chiseled_copper", en: "Chiseled copper", fr: "Cuivre sculpté"),
            ["exposed_chiseled_copper"] = C("exposed_chiseled_copper", en: "Exposed chiseled copper", fr: "Cuivre sculpté exposé"),
            ["weathered_chiseled_copper"] = C("weathered_chiseled_copper", en: "Weathered chiseled copper", fr: "Cuivre sculpté altéré"),
            ["oxidized_chiseled_copper"] = C("oxidized_chiseled_copper", en: "Oxidized chiseled copper", fr: "Cuivre sculpté oxydé"),
            ["copper_grate"] = C("copper_grate", en: "Copper grate", fr: "Grille en cuivre"),
            ["exposed_copper_grate"] = C("exposed_copper_grate", en: "Exposed copper grate", fr: "Grille en cuivre exposée"),
            ["weathered_copper_grate"] = C("weathered_copper_grate", en: "Weathered copper grate", fr: "Grille en cuivre altérée"),
            ["oxidized_copper_grate"] = C("oxidized_copper_grate", en: "Oxidized copper grate", fr: "Grille en cuivre oxydée"),
            ["copper_bulb"] = C("copper_bulb", en: "Copper bulb", fr: "Ampoule en cuivre"),
            ["exposed_copper_bulb"] = C("exposed_copper_bulb", en: "Exposed copper bulb", fr: "Ampoule en cuivre exposée"),
            ["weathered_copper_bulb"] = C("weathered_copper_bulb", en: "Weathered copper bulb", fr: "Ampoule en cuivre altérée"),
            ["oxidized_copper_bulb"] = C("oxidized_copper_bulb", en: "Oxidized copper bulb", fr: "Ampoule en cuivre oxydée"),
            // shape variants (same textures, different silhouette)
            ["stone_slab"] = C("stone", shape: "slab_bottom", en: "Stone slab", fr: "Dalle de pierre"),
            ["oak_slab"] = C("oak_planks", shape: "slab_bottom", en: "Oak slab", fr: "Dalle de chêne"),
            ["stone_brick_slab"] = C("stone_bricks", shape: "slab_bottom", en: "Stone brick slab", fr: "Dalle de briques"),
            ["stone_brick_stairs"] = C("stone_bricks", shape: "stairslope", en: "Stone brick stairs", fr: "Escalier de briques"),
            ["oak_stairs"] = C("oak_planks", shape: "stairslope", en: "Oak stairs", fr: "Escalier de chêne"),
            ["cobblestone_stairs"] = C("cobblestone", shape: "stairslope", en: "Cobblestone stairs", fr: "Escalier de pavé"),
            // torches: thin post + a static game flame added by the exporter
            ["torch"] = C("torch", shape: "torch", en: "Torch", fr: "Torche"),
            ["wall_torch"] = C("torch", shape: "wall_torch", en: "Wall torch", fr: "Torche murale"),
            ["redstone_torch"] = C("redstone_torch", shape: "torch", en: "Redstone torch", fr: "Torche de redstone"),
            ["soul_torch"] = C("soul_torch", shape: "torch", en: "Soul torch", fr: "Torche des âmes"),
            ["copper_torch"] = C("copper_torch", shape: "torch", en: "Copper torch", fr: "Torche en cuivre"),
            // blocks whose textures are split into top/side/bottom files
            ["pumpkin"] = C("pumpkin_top", "pumpkin_side", "pumpkin_top", en: "Pumpkin", fr: "Citrouille"),
            ["jack_o_lantern"] = C("pumpkin_top", "jack_o_lantern", "pumpkin_top", en: "Jack o'lantern", fr: "Citrouille-lanterne"),
            ["carved_pumpkin"] = C("pumpkin_top", "carved_pumpkin", "pumpkin_top", en: "Carved pumpkin", fr: "Citrouille sculptée"),
            ["sea_lantern"] = C("sea_lantern", en: "Sea lantern", fr: "Lanterne de mer"),
            ["tnt"] = C("tnt_top", "tnt_side", "tnt_bottom", en: "TNT", fr: "TNT"),
            ["target"] = C("target_top", "target_side", "target_top", en: "Target", fr: "Cible"),
            ["ancient_debris"] = C("ancient_debris_top", "ancient_debris_side", "ancient_debris_top",
                en: "Ancient debris", fr: "Débris antiques"),
            ["basalt"] = C("basalt_top", "basalt_side", "basalt_top", en: "Basalt", fr: "Basalte"),
            ["polished_basalt"] = C("polished_basalt_top", "polished_basalt_side", "polished_basalt_top",
                en: "Polished basalt", fr: "Basalte poli"),
            ["bone_block"] = C("bone_block_top", "bone_block_side", "bone_block_top",
                en: "Bone block", fr: "Bloc d'os"),
            ["magma_block"] = C("magma", en: "Magma block", fr: "Bloc de magma"),
            ["ochre_froglight"] = C("ochre_froglight_top", "ochre_froglight_side", "ochre_froglight_top",
                en: "Ochre froglight", fr: "Luciole ocre"),
            ["verdant_froglight"] = C("verdant_froglight_top", "verdant_froglight_side", "verdant_froglight_top",
                en: "Verdant froglight", fr: "Luciole verte"),
            ["pearlescent_froglight"] = C("pearlescent_froglight_top", "pearlescent_froglight_side",
                "pearlescent_froglight_top", en: "Pearlescent froglight", fr: "Luciole nacrée"),
            ["purpur_block"] = C("purpur_block", en: "Purpur block", fr: "Bloc de purpur"),
            ["purpur_pillar"] = C("purpur_pillar_top", "purpur_pillar_side", "purpur_pillar_top",
                en: "Purpur pillar", fr: "Pilier de purpur"),
            ["quartz_block"] = C("quartz_block_top", "quartz_block_side", "quartz_block_top",
                en: "Quartz block", fr: "Bloc de quartz"),
            ["quartz_pillar"] = C("quartz_pillar_top", "quartz_pillar_side", "quartz_pillar_top",
                en: "Quartz pillar", fr: "Pilier de quartz"),
        };

        // cross-textured plants: one upright texture, no collision
        foreach (string name in CrossBlocks)
        {
            catalog.TryAdd(name, C(CrossBaseTexture(name), shape: "cross"));
        }

        return catalog;
    }
}
