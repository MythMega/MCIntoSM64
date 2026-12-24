using MCintoSM64.Core.Blocks;
using MCintoSM64.Core.Mesh;
using MCintoSM64.Core.Models;

namespace MCintoSM64.Core.Export;

/// <summary>A sign of the PANELS Lua table (level units, N64 yaw).</summary>
public sealed record SignPanel(
    int ZoneIndex, double X, double Y, double Z, int Yaw, int Dialog, string Text, int Area = 1);

/// <summary>An always-visible blue coin of the BLUECOINS Lua table.</summary>
public sealed record TrueBlueCoin(int ZoneIndex, double X, double Y, double Z, int Area = 1);

/// <summary>A torch flame of the TORCHES Lua table.</summary>
public sealed record TorchFlame(
    int ZoneIndex, double X, double Y, double Z, string Model, double Scale, int Area = 1);

/// <summary>A poundable post of the STAKES Lua table (level units).</summary>
public sealed record Stake(int ZoneIndex, double X, double Y, double Z, int Area = 1);

/// <summary>One pad of a secret teleporter pair (level units).</summary>
public sealed record SecretPad(
    int ZoneIndex, double X, double Y, double Z, string Channel,
    double TargetX, double TargetY, double TargetZ, bool Particles, int Area = 1);

/// <summary>One classic teleporter that asked for sparkles (level units).</summary>
public sealed record TeleportSpot(int ZoneIndex, double X, double Y, double Z, int Area = 1);

/// <summary>
/// Behaviour tables and level-object placement, ported from
/// <c>sm64editor/exporter.py</c>. A level script entry becomes a real
/// <c>OBJECT(...)</c>, so the engine counts it like a vanilla course.
/// </summary>
public static class LevelObjects
{
    public const int S16Limit = 30000;
    public const int ChunkBlocks = 32;
    public const double MarkerHeight = 1.5;
    public const double ItemLift = 0.5;
    public const int CourseSlots = 15;
    public const int MaxStarSlots = 6;
    public const int MaxWaterBoxes = 20;
    public const int StarBoxContent = 8;

    /// <summary>Teleporter trigger models; the trigger stays active either way.</summary>
    public const string TpMarkerModel = "MODEL_NONE";

    public const double FlyLiftUnits = 100.0;
    public const double MoleLiftUnits = 50.0;

    public static readonly IReadOnlySet<string> SkipBlocks = new HashSet<string>(StringComparer.Ordinal)
    {
        "air", "cave_air", "void_air",
    };

    public static readonly IReadOnlySet<string> WaterTextures = new HashSet<string>(StringComparer.Ordinal)
    {
        "water_still", "water_flow",
    };

    public static readonly IReadOnlySet<string> WaterBlocks = new HashSet<string>(StringComparer.Ordinal)
    {
        "water", "flowing_water",
    };

    public static readonly IReadOnlySet<string> StarKinds = new HashSet<string>(StringComparer.Ordinal)
    {
        "star", "starbox", "redstar", ProjectNames.SecretSpotKind,
    };

    /// <summary>
    /// Boss kinds whose vanilla code spawns its own course star at a fixed
    /// level position (<c>gLevelValues.starPositions</c>). The high byte of
    /// the boss behaviour parameters is the course star slot: the star copies
    /// <c>oBehParams</c> from the boss (see <c>bhv_collect_star_init</c>).
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> BossStarFields =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["bigbobomb"] = "KingBobombStarPos",
            ["whompking"] = "KingWhompStarPos",
            ["bigboo"] = "BalconyBooStarPos",
            ["bigmri"] = "MrIStarPos",
            // bhvBigBully (no minions) dies into BigBullyTrioStarPos
            ["bigbully"] = "BigBullyTrioStarPos",
            ["eyerok"] = "EyerockStarPos",
            ["bigchillbully"] = "ChillBullyStarPos",
        };

    /// <summary>Default pause-menu star name of each boss star.</summary>
    public static readonly IReadOnlyDictionary<string, string> BossStarNames =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["bigbobomb"] = "BIG BOB-OMB",
            ["whompking"] = "KING WHOMP",
            ["bigboo"] = "BIG BOO",
            ["bigmri"] = "BIG MR. I",
            ["bigbully"] = "BIG BULLY",
            ["eyerok"] = "EYEROK",
            ["bigchillbully"] = "CHILL BULLY",
        };

    /// <summary>Kinds that own a course star slot: placed stars and bosses.</summary>
    public static bool IsStarSourceKind(string kind) =>
        StarKinds.Contains(kind) || BossStarFields.ContainsKey(kind);

    public static readonly IReadOnlySet<string> BoxKinds = new HashSet<string>(StringComparer.Ordinal)
    {
        "starbox", "coinbox", "shellbox", "lifebox",
    };

    public static readonly IReadOnlyDictionary<string, int> BoxContent =
        new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["shellbox"] = 3, ["coinbox"] = 6, ["lifebox"] = 7,
        };

    public static readonly IReadOnlyDictionary<string, string> BoxModels =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["starbox"] = "MODEL_STAR",
            ["coinbox"] = "MODEL_YELLOW_COIN",
            ["shellbox"] = "MODEL_KOOPA_SHELL",
            ["lifebox"] = "MODEL_1UP",
            // cap boxes: the box spawns the cap actor, so its model is loaded too
            ["redblock"] = "MODEL_MARIOS_WING_CAP",
            ["greenblock"] = "MODEL_MARIOS_METAL_CAP",
            ["blueblock"] = "MODEL_MARIOS_CAP",
        };

    /// <summary>(model, behavior) of every level object kind.</summary>
    public static readonly IReadOnlyDictionary<string, (string Model, string Bhv)> ContentDefs =
        new Dictionary<string, (string, string)>(StringComparer.Ordinal)
        {
            ["coin"] = ("MODEL_YELLOW_COIN", "bhvYellowCoin"),
            ["redcoin"] = ("MODEL_RED_COIN", "bhvRedCoin"),
            ["star"] = ("MODEL_STAR", "bhvStar"),
            ["oneup"] = ("MODEL_1UP", "bhv1Up"),
            ["heart"] = ("MODEL_HEART", "bhvRecoveryHeart"),
            ["shell"] = ("MODEL_KOOPA_SHELL", "bhvKoopaShell"),
            ["redstar"] = ("MODEL_NONE", "bhvHiddenRedCoinStar"),
            ["starbox"] = ("MODEL_EXCLAMATION_BOX", "bhvExclamationBox"),
            ["coinbox"] = ("MODEL_EXCLAMATION_BOX", "bhvExclamationBox"),
            ["shellbox"] = ("MODEL_EXCLAMATION_BOX", "bhvExclamationBox"),
            ["lifebox"] = ("MODEL_EXCLAMATION_BOX", "bhvExclamationBox"),
            ["bluecoin"] = ("MODEL_BLUE_COIN", "bhvHiddenBlueCoin"),
            ["blueswitch"] = ("MODEL_BLUE_COIN_SWITCH", "bhvBlueCoinSwitch"),
            ["goomba"] = ("MODEL_GOOMBA", "bhvGoomba"),
            ["koopa"] = ("MODEL_KOOPA_WITH_SHELL", "bhvKoopa"),
            ["bobomb"] = ("MODEL_BLACK_BOBOMB", "bhvBobomb"),
            ["spindrift"] = ("MODEL_SPINDRIFT", "bhvSpindrift"),
            ["scuttlebug"] = ("MODEL_SCUTTLEBUG", "bhvScuttlebug"),
            ["snufit"] = ("MODEL_SNUFIT", "bhvSnufit"),
            ["thwomp"] = ("MODEL_THWOMP", "bhvThwomp"),
            ["heaveho"] = ("MODEL_HEAVE_HO", "bhvHeaveHo"),
            ["flyguy"] = ("MODEL_FLYGUY", "bhvFlyGuy"),
            ["piranha"] = ("MODEL_PIRANHA_PLANT", "bhvPiranhaPlant"),
            ["boo"] = ("MODEL_BOO", "bhvBoo"),
            ["amp"] = ("MODEL_AMP", "bhvHomingAmp"),
            ["bulletbill"] = ("MODEL_BULLET_BILL", "bhvBulletBill"),
            ["chuckya"] = ("MODEL_CHUCKYA", "bhvChuckya"),
            ["spiny"] = ("MODEL_SPINY", "bhvSpiny"),
            ["montymole"] = ("MODEL_MONTY_MOLE", "bhvMontyMole"),
            ["flame"] = ("MODEL_RED_FLAME", "bhvStaticObject"),
            ["blueflame"] = ("MODEL_BLUE_FLAME", "bhvStaticObject"),
            [ProjectNames.SecretKind] = ("MODEL_NONE", "bhvHiddenStarTrigger"),
            // second enemy batch: vanilla model + vanilla behavior pairs
            ["whomp"] = ("MODEL_WHOMP", "bhvSmallWhomp"),
            ["giantgoomba"] = ("MODEL_GOOMBA", "bhvGoomba"),
            ["snowman"] = ("MODEL_CCM_SNOWMAN_BASE", "bhvBigSnowmanWhole"),
            ["mri"] = ("MODEL_MR_I", "bhvMrI"),
            ["swoop"] = ("MODEL_SWOOP", "bhvSwoop"),
            ["bully"] = ("MODEL_BULLY", "bhvSmallBully"),
            ["pokey"] = ("MODEL_NONE", "bhvPokey"),
            ["moneybag"] = ("MODEL_MONEYBAG", "bhvMoneybag"),
            ["skeeter"] = ("MODEL_SKEETER", "bhvSkeeter"),
            ["blizzard"] = ("MODEL_MR_BLIZZARD", "bhvMrBlizzard"),
            // the small chill bully; the boss is bigchillbully
            ["chillbully"] = ("MODEL_CHILL_BULLY", "bhvSmallChillBully"),
            // bosses
            ["bigbobomb"] = ("MODEL_KING_BOBOMB", "bhvKingBobomb"),
            ["whompking"] = ("MODEL_WHOMP", "bhvWhompKingBoss"),
            ["bigboo"] = ("MODEL_BOO", "bhvBalconyBigBoo"),
            ["bigmri"] = ("MODEL_MR_I", "bhvMrI"),
            ["bigbully"] = ("MODEL_BULLY_BOSS", "bhvBigBully"),
            ["eyerok"] = ("MODEL_NONE", "bhvEyerokBoss"),
            ["bigchillbully"] = ("MODEL_BIG_CHILL_BULLY", "bhvBigChillBully"),
            // objects
            ["fireball"] = ("MODEL_RED_FLAME", "bhvStaticObject"),
            ["crate"] = ("MODEL_BREAKABLE_BOX", "bhvBreakableBox"),
            ["tree"] = ("MODEL_BOB_BUBBLY_TREE", "bhvTree"),
            ["redblock"] = ("MODEL_EXCLAMATION_BOX", "bhvExclamationBox"),
            ["greenblock"] = ("MODEL_EXCLAMATION_BOX", "bhvExclamationBox"),
            ["blueblock"] = ("MODEL_EXCLAMATION_BOX", "bhvExclamationBox"),
        };

    /// <summary>
    /// Behaviour parameters of the kinds that need one. A goomba reads its size
    /// from the second byte (1 = huge), Mr. I reads its scale as second byte + 1,
    /// and a cap box reads its content the same way (0 wing, 1 metal, 2 vanish).
    /// </summary>
    public static readonly IReadOnlyDictionary<string, uint> BehParams =
        new Dictionary<string, uint>(StringComparer.Ordinal)
        {
            ["giantgoomba"] = 1 << 16,
            // the vanilla Big Mr. I reads its size the same way: byte 1 = scale 2
            ["bigmri"] = 1 << 16,
            // the high byte marks the box as already open: a placeable cap block
            // must give its cap without waiting for the cap switch of the save
            ["redblock"] = 1 << 24,
            ["greenblock"] = (1 << 24) | (1 << 16),
            ["blueblock"] = (1 << 24) | (2 << 16),
        };

    public static readonly IReadOnlyDictionary<string, string> ModelGeos =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["MODEL_YELLOW_COIN"] = "yellow_coin_geo",
            ["MODEL_RED_COIN"] = "red_coin_geo",
            ["MODEL_BLUE_COIN"] = "blue_coin_geo",
            ["MODEL_BLUE_COIN_SWITCH"] = "blue_coin_switch_geo",
            ["MODEL_STAR"] = "star_geo",
            ["MODEL_1UP"] = "mushroom_1up_geo",
            ["MODEL_HEART"] = "heart_geo",
            ["MODEL_EXCLAMATION_BOX"] = "exclamation_box_geo",
            ["MODEL_EXCLAMATION_BOX_OUTLINE"] = "exclamation_box_outline_geo",
            ["MODEL_KOOPA_SHELL"] = "koopa_shell_geo",
            ["MODEL_KOOPA_WITHOUT_SHELL"] = "koopa_without_shell_geo",
            ["MODEL_GOOMBA"] = "goomba_geo",
            ["MODEL_KOOPA_WITH_SHELL"] = "koopa_with_shell_geo",
            ["MODEL_BLACK_BOBOMB"] = "black_bobomb_geo",
            ["MODEL_BOBOMB_BUDDY"] = "bobomb_buddy_geo",
            ["MODEL_SPINDRIFT"] = "spindrift_geo",
            ["MODEL_SCUTTLEBUG"] = "scuttlebug_geo",
            ["MODEL_SNUFIT"] = "snufit_geo",
            ["MODEL_THWOMP"] = "thwomp_geo",
            ["MODEL_HEAVE_HO"] = "heave_ho_geo",
            ["MODEL_FLYGUY"] = "flyguy_geo",
            ["MODEL_PIRANHA_PLANT"] = "piranha_plant_geo",
            ["MODEL_BOO"] = "boo_geo",
            ["MODEL_AMP"] = "amp_geo",
            ["MODEL_BULLET_BILL"] = "bullet_bill_geo",
            ["MODEL_CHUCKYA"] = "chuckya_geo",
            ["MODEL_SPINY"] = "spiny_geo",
            ["MODEL_MONTY_MOLE"] = "monty_mole_geo",
            ["MODEL_RED_FLAME"] = "red_flame_geo",
            ["MODEL_BLUE_FLAME"] = "blue_flame_geo",
            ["MODEL_BOWLING_BALL"] = "bowling_ball_geo",
            // sparkles of a teleporter whose Paramètres tab turns them on
            ["MODEL_SPARKLES"] = "sparkles_geo",
            ["MODEL_NUMBER"] = "number_geo",
            ["MODEL_WOODEN_SIGNPOST"] = "wooden_signpost_geo",
            ["MODEL_WHOMP"] = "whomp_geo",
            ["MODEL_CCM_SNOWMAN_BASE"] = "ccm_geo_0003F0",
            ["MODEL_MR_BLIZZARD"] = "mr_blizzard_geo",
            ["MODEL_CHILL_BULLY"] = "chilly_chief_geo",
            ["MODEL_WHITE_PARTICLE"] = "white_particle_geo",
            ["MODEL_MR_I"] = "mr_i_geo",
            ["MODEL_MR_I_IRIS"] = "mr_i_iris_geo",
            // Mr. I and Big Mr. I spawn MODEL_PURPLE_MARBLE particles
            ["MODEL_PURPLE_MARBLE"] = "purple_marble_geo",
            ["MODEL_SWOOP"] = "swoop_geo",
            ["MODEL_BULLY"] = "bully_geo",
            ["MODEL_BULLY_BOSS"] = "bully_boss_geo",
            ["MODEL_MONEYBAG"] = "moneybag_geo",
            ["MODEL_SKEETER"] = "skeeter_geo",
            ["MODEL_KING_BOBOMB"] = "king_bobomb_geo",
            ["MODEL_BIG_CHILL_BULLY"] = "chilly_chief_big_geo",
            ["MODEL_POKEY_HEAD"] = "pokey_head_geo",
            ["MODEL_POKEY_BODY_PART"] = "pokey_body_part_geo",
            ["MODEL_EYEROK_LEFT_HAND"] = "eyerok_left_hand_geo",
            ["MODEL_EYEROK_RIGHT_HAND"] = "eyerok_right_hand_geo",
            ["MODEL_BREAKABLE_BOX"] = "breakable_box_geo",
            ["MODEL_WOODEN_POST"] = "wooden_post_geo",
            ["MODEL_BOB_BUBBLY_TREE"] = "bubbly_tree_geo",
            ["MODEL_BITS_WARP_PIPE"] = "warp_pipe_geo",
            ["MODEL_MARIOS_WING_CAP"] = "marios_wing_cap_geo",
            ["MODEL_MARIOS_METAL_CAP"] = "marios_metal_cap_geo",
            ["MODEL_MARIOS_CAP"] = "marios_cap_geo",
        };

    /// <summary>Models a behaviour spawns later, even if only the standing one is placed.</summary>
    public static readonly IReadOnlyDictionary<string, string[]> ExtraModelLoads =
        new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["koopa"] = new[] { "MODEL_KOOPA_SHELL", "MODEL_KOOPA_WITHOUT_SHELL" },
            // a pokey spells its own head and body parts
            ["pokey"] = new[] { "MODEL_POKEY_HEAD", "MODEL_POKEY_BODY_PART" },
            // an eyerok boss spells both hands
            ["eyerok"] = new[] { "MODEL_EYEROK_LEFT_HAND", "MODEL_EYEROK_RIGHT_HAND" },
            // Mr. I and Big Mr. I spawn their eye (MODEL_MR_I_IRIS) as a
            // child and throw MODEL_PURPLE_MARBLE particles; an unloaded model
            // draws as the error box
            ["mri"] = new[] { "MODEL_PURPLE_MARBLE", "MODEL_MR_I_IRIS" },
            ["bigmri"] = new[] { "MODEL_PURPLE_MARBLE", "MODEL_MR_I_IRIS" },
            // a piranha plant bursts into purple particles
            ["piranha"] = new[] { "MODEL_PURPLE_MARBLE" },
            // a snufit shoots MODEL_BOWLING_BALL projectiles
            ["snufit"] = new[] { "MODEL_BOWLING_BALL" },
            // a small bully, a small chill bully and a moneybag spawn a yellow coin
            ["bully"] = new[] { "MODEL_YELLOW_COIN" },
            ["chillbully"] = new[] { "MODEL_YELLOW_COIN" },
            ["moneybag"] = new[] { "MODEL_YELLOW_COIN" },
            // a Mr. Blizzard throws MODEL_WHITE_PARTICLE snowballs and drops coins
            ["blizzard"] = new[] { "MODEL_WHITE_PARTICLE", "MODEL_YELLOW_COIN" },
        };

    /// <summary>Numeric model ids (include/model_ids.h), for slot-conflict aliasing.</summary>
    public static readonly IReadOnlyDictionary<string, int> ModelNumeric =
        new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["MODEL_YELLOW_COIN"] = 0x74, ["MODEL_RED_COIN"] = 0xD7,
            ["MODEL_BLUE_COIN"] = 0x76, ["MODEL_BLUE_COIN_SWITCH"] = 0x8C,
            ["MODEL_STAR"] = 0x7A, ["MODEL_1UP"] = 0xD4, ["MODEL_HEART"] = 0x78,
            ["MODEL_EXCLAMATION_BOX"] = 0x89, ["MODEL_EXCLAMATION_BOX_OUTLINE"] = 0x83,
            ["MODEL_KOOPA_SHELL"] = 0xBE, ["MODEL_KOOPA_WITHOUT_SHELL"] = 0xBF,
            ["MODEL_GOOMBA"] = 0xC0, ["MODEL_KOOPA_WITH_SHELL"] = 0x68,
            ["MODEL_BLACK_BOBOMB"] = 0xBC, ["MODEL_BOBOMB_BUDDY"] = 0xC3,
            ["MODEL_SPINDRIFT"] = 0x54, ["MODEL_SCUTTLEBUG"] = 0x65,
            ["MODEL_SNUFIT"] = 0xCE, ["MODEL_THWOMP"] = 0x58,
            ["MODEL_HEAVE_HO"] = 0x59, ["MODEL_FLYGUY"] = 0xDC,
            ["MODEL_PIRANHA_PLANT"] = 0x64, ["MODEL_BOO"] = 0x54,
            ["MODEL_AMP"] = 0xC2, ["MODEL_BULLET_BILL"] = 0x54,
            ["MODEL_CHUCKYA"] = 0xDF, ["MODEL_SPINY"] = 0x56,
            ["MODEL_MONTY_MOLE"] = 0x55, ["MODEL_RED_FLAME"] = 0x90,
            ["MODEL_BOWLING_BALL"] = 0xB4,
            ["MODEL_BLUE_FLAME"] = 0x91, ["MODEL_NUMBER"] = 0xDB,
            ["MODEL_WOODEN_SIGNPOST"] = 0x7C,
            ["MODEL_WHOMP"] = 0x67, ["MODEL_MR_I"] = 0x67,
            ["MODEL_PURPLE_MARBLE"] = 0xAA,
            ["MODEL_CCM_SNOWMAN_BASE"] = 0xD2, ["MODEL_SWOOP"] = 0x64,
            ["MODEL_MR_BLIZZARD"] = 0x56, ["MODEL_CHILL_BULLY"] = 0x64,
            ["MODEL_WHITE_PARTICLE"] = 0xA0,
            ["MODEL_BULLY"] = 0x56, ["MODEL_BULLY_BOSS"] = 0x57,
            ["MODEL_MONEYBAG"] = 0x66, ["MODEL_MR_I_IRIS"] = 0x66, ["MODEL_SKEETER"] = 0x69,
            ["MODEL_KING_BOBOMB"] = 0x56, ["MODEL_BIG_CHILL_BULLY"] = 0x65,
            ["MODEL_POKEY_HEAD"] = 0x54, ["MODEL_POKEY_BODY_PART"] = 0x55,
            ["MODEL_EYEROK_LEFT_HAND"] = 0x58, ["MODEL_EYEROK_RIGHT_HAND"] = 0x59,
            ["MODEL_BREAKABLE_BOX"] = 0x81, ["MODEL_WOODEN_POST"] = 0x6B,
            ["MODEL_BOB_BUBBLY_TREE"] = 0x17, ["MODEL_BITS_WARP_PIPE"] = 0x49,
            ["MODEL_MARIOS_WING_CAP"] = 0x87, ["MODEL_MARIOS_METAL_CAP"] = 0x86,
            ["MODEL_MARIOS_CAP"] = 0x88,
        };

    private static readonly IReadOnlySet<string> Enemies = new HashSet<string>(
        ProjectNames.EnemyKinds.Concat(ProjectNames.BossKinds), StringComparer.Ordinal);

    private static readonly IReadOnlySet<string> FloorKinds = new HashSet<string>(Enemies, StringComparer.Ordinal)
    {
        "starbox", "coinbox", "shellbox", "lifebox", "blueswitch", ProjectNames.SignKind,
        "fireball", "crate", "tree", "snowman",
        "redblock", "greenblock", "blueblock",
    };

    // ---------------------------------------------------------------------
    // star slots
    // ---------------------------------------------------------------------

    public static (int? ValidRedstar, int RedCoins, int Redstars) RedstarPlan(IZoneData zone)
    {
        int redCoins = zone.Objects.Count(o => o.Kind == "redcoin");
        List<int> redstars = zone.Objects
            .Select((obj, index) => (obj, index))
            .Where(t => t.obj.Kind == "redstar")
            .Select(t => t.index)
            .ToList();
        int? valid = redstars.Count > 0 && redCoins > 0 ? redstars[0] : null;
        return (valid, redCoins, redstars.Count);
    }

    public static bool AutoRedstar(IZoneData zone) =>
        zone.Objects.Any(o => o.Kind == "redcoin") && !zone.Objects.Any(o => o.Kind == "redstar");

    public static int SecretCount(IZoneData zone) => zone.Objects.Count(o => o.Kind == ProjectNames.SecretKind);

    public static PlacedObject? SecretSpot(IZoneData zone) =>
        zone.Objects.FirstOrDefault(o => o.Kind == ProjectNames.SecretSpotKind);

    public static bool AutoSecretstar(IZoneData zone) =>
        SecretCount(zone) > 0 && SecretSpot(zone) is null;

    public static PlacedObject? RedstarSpot(IZoneData zone) =>
        zone.Objects.FirstOrDefault(o => o.Kind == ProjectNames.RedstarSpotKind);

    /// <summary>Star source key: <c>o&lt;index&gt;</c>, <c>-1</c> red coin, <c>-2</c> secrets.</summary>
    public static string StarSourceKey(int index) => index >= 0 ? "o" + index : index.ToString();

    /// <summary>Key of a star source in the parent level: section 0 keeps the old key.</summary>
    public static string AreaSourceKey(int areaIndex, string key) =>
        areaIndex == 0 ? key : $"a{areaIndex}:{key}";

    /// <summary>Every star source of one section, in its natural (editor) order.</summary>
    public static List<(string Key, string Kind, int Index)> StarSources(IZoneData zone)
    {
        var sources = new List<(string Key, string Kind, int Index)>();
        for (int i = 0; i < zone.Objects.Count; i++)
        {
            PlacedObject obj = zone.Objects[i];
            if (!IsStarSourceKind(obj.Kind))
            {
                continue;
            }

            // a receptacle without triggers would spawn a free star
            if (obj.Kind == ProjectNames.SecretSpotKind && SecretCount(zone) == 0)
            {
                continue;
            }

            sources.Add((StarSourceKey(i), obj.Kind, i));
        }

        if (AutoRedstar(zone))
        {
            sources.Add(("-1", "redstar", -1));
        }

        if (AutoSecretstar(zone))
        {
            sources.Add(("-2", "secretstar", -2));
        }

        return sources;
    }

    /// <summary>One star source of the parent level, with its section.</summary>
    public sealed record LevelStarSource(int AreaIndex, int AreaNumber, string AreaName, int Index, string Kind, string Key);

    private static string SectionLabel(Zone zone, int areaIndex) =>
        zone.Areas.Count <= 1
            ? $"zone {zone.Name}"
            : $"zone {zone.Name} section '{zone.Areas[areaIndex].Name}'";

    /// <summary>
    /// Every star source of a level, section after section, in the order of
    /// <see cref="Zone.StarOrder"/>. A key of a later section is written
    /// <c>a&lt;section&gt;:&lt;base key&gt;</c>; an old key without a prefix
    /// belongs to the first section.
    /// </summary>
    public static List<LevelStarSource> LevelStarSources(Zone zone)
    {
        var ordered = new List<LevelStarSource>();
        for (int ai = 0; ai < zone.Areas.Count; ai++)
        {
            ZoneArea area = zone.Areas[ai];
            foreach ((string key, string kind, int index) in StarSources(area))
            {
                ordered.Add(new LevelStarSource(ai, ai + 1, area.Name, index, kind, AreaSourceKey(ai, key)));
            }
        }

        if (zone.StarOrder.Count > 0)
        {
            var rank = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < zone.StarOrder.Count; i++)
            {
                rank.TryAdd(zone.StarOrder[i], i);
            }

            ordered = ordered
                .OrderBy(source => rank.TryGetValue(source.Key, out int value) ? value : int.MaxValue)
                .ToList();
        }

        return ordered;
    }

    /// <summary>
    /// Star slots of a whole level: one dictionary per section (keyed by its
    /// object index, plus -1 auto red-coin star and -2 auto five-secret star),
    /// and the six pause-menu names.
    /// </summary>
    public static (List<Dictionary<int, int>> AreaActs, List<string> Names) LevelStarSlots(
        Zone zone, List<string>? warnings = null) => ComputeLevelStarSlots(zone, true, warnings);

    private static (List<Dictionary<int, int>> AreaActs, List<string> Names) ComputeLevelStarSlots(
        Zone zone, bool useCustomNames, List<string>? warnings)
    {
        var actsByArea = zone.Areas.Select(_ => new Dictionary<int, int>()).ToList();
        var names = Enumerable.Range(1, MaxStarSlots).Select(i => $"STAR {i}").ToList();
        if (useCustomNames)
        {
            for (int i = 0; i < MaxStarSlots && i < zone.StarNames.Count; i++)
            {
                string preset = (zone.StarNames[i] ?? "").Trim();
                if (preset.Length > 0)
                {
                    names[i] = preset[..Math.Min(preset.Length, 24)];
                }
            }
        }

        List<LevelStarSource> sources = LevelStarSources(zone);
        if (sources.Count > MaxStarSlots)
        {
            Warn(warnings, zone.Areas.Count <= 1
                ? $"zone {zone.Name}: {sources.Count} star sources, only {MaxStarSlots} " +
                  "course star slots exist (extra stars share a slot)"
                : $"zone {zone.Name}: {sources.Count} star sources over all sections, only {MaxStarSlots} " +
                  "course star slots exist (extra stars share a slot)");
        }

        for (int ai = 0; ai < zone.Areas.Count; ai++)
        {
            ZoneArea area = zone.Areas[ai];
            (_, int redCoins, int redstarCount) = RedstarPlan(area);
            if (redstarCount > 1 && redCoins > 0)
            {
                Warn(warnings, $"{SectionLabel(zone, ai)}: {redstarCount} red-coin stars, only the first one counts");
            }
            else if (redstarCount > 0 && redCoins == 0)
            {
                Warn(warnings, $"{SectionLabel(zone, ai)}: red-coin star without red coins (exported as static stars)");
            }
        }

        int slot = 0;
        var areaRedstar = zone.Areas.Select(area => RedstarPlan(area)).ToList();
        var areaRedCoins = areaRedstar.Select(plan => plan.RedCoins).ToList();
        foreach (LevelStarSource source in sources)
        {
            int act = slot % MaxStarSlots;
            actsByArea[source.AreaIndex][source.Index] = act;
            string custom = useCustomNames && act < zone.StarNames.Count
                ? (zone.StarNames[act] ?? "").Trim()
                : "";
            if (custom.Length > 0)
            {
                names[act] = custom[..Math.Min(custom.Length, 24)];
            }
            else if (source.Kind == "starbox")
            {
                names[act] = "STAR BOX";
            }
            else if (source.Kind == "redstar"
                     && (source.Index == areaRedstar[source.AreaIndex].ValidRedstar || source.Index == -1))
            {
                names[act] = $"{areaRedCoins[source.AreaIndex]} RED COINS";
            }
            else if (source.Kind is ProjectNames.SecretSpotKind or "secretstar")
            {
                names[act] = "5 SECRETS";
            }
            else if (BossStarNames.TryGetValue(source.Kind, out string? bossName))
            {
                names[act] = bossName;
            }
            else
            {
                names[act] = $"STAR {act + 1}";
            }

            slot++;
        }

        if (sources.Count <= MaxStarSlots)
        {
            var used = new HashSet<int>();
            foreach (Dictionary<int, int> acts in actsByArea)
            {
                used.UnionWith(acts.Values);
            }

            if (used.Count != sources.Count)
            {
                throw new InvalidOperationException(
                    $"zone {zone.Name}: two star sources received the same id");
            }
        }

        return (actsByArea, names);
    }

    /// <summary>Acts of the active section (kept for the single-section tests and callers).</summary>
    public static (Dictionary<int, int> Acts, List<string> Names) ZoneStarSlots(
        Zone zone, List<string>? warnings = null)
    {
        (List<Dictionary<int, int>> acts, List<string> names) = LevelStarSlots(zone, warnings);
        int active = Math.Clamp(zone.ActiveArea, 0, acts.Count - 1);
        return (acts[active], names);
    }

    /// <summary>Star source index of one object in one section: itself, or the red-coin star of a spot.</summary>
    private static int? AreaStarSourceIndex(IZoneData area, int objectIndex)
    {
        List<(string Key, string Kind, int Index)> sources = StarSources(area);
        if (area.Objects[objectIndex].Kind != ProjectNames.RedstarSpotKind)
        {
            return sources.Any(source => source.Index == objectIndex) ? objectIndex : null;
        }

        (int? validRedstar, _, _) = RedstarPlan(area);
        if (validRedstar is int valid && sources.Any(source => source.Index == valid))
        {
            return valid;
        }

        return sources.FindIndex(source => source.Kind == "redstar") is int auto and >= 0
            ? -1
            : null;
    }

    public static (int Slot, string DefaultName)? StarNameTarget(Zone zone, int objectIndex) =>
        StarNameTarget(zone, zone.ActiveArea, objectIndex);

    public static (int Slot, string DefaultName)? StarNameTarget(Zone zone, int areaIndex, int objectIndex)
    {
        if (areaIndex < 0 || areaIndex >= zone.Areas.Count)
        {
            return null;
        }

        ZoneArea area = zone.Areas[areaIndex];
        if (objectIndex < 0 || objectIndex >= area.Objects.Count)
        {
            return null;
        }

        if (AreaStarSourceIndex(area, objectIndex) is not int sourceIndex)
        {
            return null;
        }

        (List<Dictionary<int, int>> acts, List<string> defaults) = ComputeLevelStarSlots(zone, false, null);
        if (!acts[areaIndex].TryGetValue(sourceIndex, out int slot))
        {
            return null;
        }

        return (slot, defaults[slot]);
    }

    /// <summary>
    /// Custom star name of every object that owns a named star, keyed by
    /// object index, for one section (the active one by default).
    /// </summary>
    public static Dictionary<int, string> StarCustomNames(Zone zone) =>
        StarCustomNames(zone, zone.ActiveArea);

    public static Dictionary<int, string> StarCustomNames(Zone zone, int areaIndex)
    {
        var names = new Dictionary<int, string>();
        if (zone.StarNames.Count == 0 || areaIndex < 0 || areaIndex >= zone.Areas.Count)
        {
            return names;
        }

        ZoneArea area = zone.Areas[areaIndex];
        (List<Dictionary<int, int>> actsByArea, _) = ComputeLevelStarSlots(zone, false, null);
        Dictionary<int, int> acts = actsByArea[areaIndex];
        if (acts.Count == 0)
        {
            return names;
        }

        var slots = new Dictionary<int, int>();
        for (int i = 0; i < area.Objects.Count; i++)
        {
            if (AreaStarSourceIndex(area, i) is int source && acts.TryGetValue(source, out int slot))
            {
                slots[i] = slot;
            }
        }

        foreach ((int index, int slot) in slots)
        {
            string custom = slot < zone.StarNames.Count ? (zone.StarNames[slot] ?? "").Trim() : "";
            if (custom.Length > 0)
            {
                names[index] = custom;
            }
        }

        return names;
    }

    /// <summary>Custom name of the star owned by one active-section object, empty when unset or no star.</summary>
    public static string StarCustomName(Zone zone, int objectIndex) =>
        objectIndex >= 0 && objectIndex < zone.Objects.Count
            && StarCustomNames(zone).TryGetValue(objectIndex, out string? name)
                ? name
                : "";

    // ---------------------------------------------------------------------
    // content objects
    // ---------------------------------------------------------------------

    /// <summary>Level-script objects of a zone, in level-local coordinates.</summary>
    public static List<LevelObject> ZoneContentObjects(
        IZoneData zone,
        double scale,
        Vec3d centre,
        IReadOnlyDictionary<int, int> acts,
        List<string>? warnings,
        CoinGrounder? grounder = null)
    {
        var output = new List<LevelObject>();
        (int? validRedstar, _, _) = RedstarPlan(zone);
        PlacedObject? spot = RedstarSpot(zone);

        var entries = new List<(int Index, PlacedObject Obj)>();
        for (int i = 0; i < zone.Objects.Count; i++)
        {
            PlacedObject obj = zone.Objects[i];
            if (obj.Kind is "coinline" or "coincircle")
            {
                entries.AddRange(CompositeCoins(zone, obj, grounder).Select(coin => (i, coin)));
                continue;
            }

            if (ContentDefs.ContainsKey(obj.Kind))
            {
                entries.Add((i, obj));
            }
            else if (obj.Kind is ProjectNames.SignKind or ProjectNames.BlueCoinTrueKind
                     or "stake" or ProjectNames.SecretTpKind)
            {
                // signs, true blue coins and stakes are Lua objects
                // (see SignPanels / TrueBlueCoins / Stakes), not level-script
                // OBJECT() entries
                continue;
            }
            else if (obj.Kind is not ("spawn" or "teleporter" or ProjectNames.WarpPipeKind
                     or ProjectNames.RedstarSpotKind or ProjectNames.SecretSpotKind))
            {
                Warn(warnings, $"zone {zone.DisplayName}: unknown object kind '{obj.Kind}' skipped");
            }
        }

        // the usable red-coin star is emitted before its coins for readability
        entries.Sort((a, b) =>
        {
            int Rank((int Index, PlacedObject Obj) item) =>
                item.Obj.Kind == "redstar" && item.Index == validRedstar ? 0 : 1;
            return Rank(a).CompareTo(Rank(b));
        });

        foreach ((int index, PlacedObject obj) in entries)
        {
            (string model, string behavior) = ContentDefs[obj.Kind];
            if (obj.Kind == "redstar" && index != validRedstar)
            {
                (model, behavior) = ContentDefs["star"];
            }

            double px = obj.X, py = obj.Y, pz = obj.Z;
            if (obj.Kind == "redstar" && index == validRedstar && spot is not null)
            {
                px = spot.X;
                py = spot.Y;
                pz = spot.Z;
                double? floorSpot = FloorNear(zone.Structure, px, pz, py);
                if (floorSpot is not null)
                {
                    py = floorSpot.Value;
                }
            }

            if (obj.Kind == "blueswitch")
            {
                double? floor = FloorNear(zone.Structure, px, pz, py);
                if (floor is not null)
                {
                    py = floor.Value;
                }
            }

            if (grounder is not null)
            {
                py = grounder.GroundY(obj.Kind, px, py, pz);
            }

            double lift = FloorKinds.Contains(obj.Kind) ? 0.0 : ItemLift;
            if (obj.Kind is "snufit" or "bulletbill" or "swoop")
            {
                lift += FlyLiftUnits / Math.Max(1.0, scale);
            }
            else if (obj.Kind == "montymole")
            {
                lift += MoleLiftUnits / Math.Max(1.0, scale);
            }

            (int x, int y, int z) = LevelPoint(px, py + lift, pz, scale, centre);
            uint beh = BehParams.GetValueOrDefault(obj.Kind);
            if (obj.Kind == "starbox")
            {
                beh = (uint)(((acts.GetValueOrDefault(index, 0) & 0xFF) << 24)
                             | (StarBoxContent << 16));
            }
            else if (obj.Kind is "star" or "redstar")
            {
                beh = (uint)((acts.GetValueOrDefault(index, 0) & 0xFF) << 24);
            }
            else if (BossStarFields.ContainsKey(obj.Kind))
            {
                // the boss spawns its star with its own oBehParams: the high
                // byte is the course star slot (bhv_collect_star_init reads
                // oBehParams >> 24), the low bytes stay the kind's own
                beh = (beh & 0x00FFFFFFu) | ((uint)(acts.GetValueOrDefault(index, 0) & 0xFF) << 24);
            }
            else if (BoxContent.TryGetValue(obj.Kind, out int content))
            {
                beh = (uint)(content << 16);
            }

            output.Add(new LevelObject(model, behavior, x, y, z, ((obj.Facing % 360) + 360) % 360, beh));

            if (obj.Kind == "montymole")
            {
                (int hx, int hy, int hz) = LevelPoint(px, py, pz, scale, centre);
                output.Add(new LevelObject("MODEL_NONE", "bhvMontyMoleHole", hx, hy, hz));
            }
        }

        if (AutoRedstar(zone))
        {
            List<PlacedObject> coins = zone.Objects.Where(o => o.Kind == "redcoin").ToList();
            double cx, cy, cz;
            if (spot is not null)
            {
                (cx, cy, cz) = (spot.X, spot.Y, spot.Z);
            }
            else
            {
                cx = coins.Average(o => o.X);
                cy = coins.Average(o => grounder is null
                    ? o.Y
                    : grounder.GroundY("redcoin", o.X, o.Y, o.Z));
                cz = coins.Average(o => o.Z);
                Warn(warnings, $"zone {zone.DisplayName}: implicit red-coin star placed in the middle of " +
                               $"{coins.Count} red coins");
            }

            double? floor = FloorNear(zone.Structure, cx, cz, cy);
            if (floor is not null)
            {
                cy = floor.Value;
            }

            (int x, int y, int z) = LevelPoint(cx, cy + ItemLift, cz, scale, centre);
            output.Insert(0, new LevelObject(
                "MODEL_NONE", "bhvHiddenRedCoinStar", x, y, z, 0,
                (uint)((acts.GetValueOrDefault(-1, 0) & 0xFF) << 24)));
        }

        List<PlacedObject> secrets = zone.Objects.Where(o => o.Kind == ProjectNames.SecretKind).ToList();
        if (secrets.Count > 0)
        {
            PlacedObject? secretSpot = SecretSpot(zone);
            double cx, cy, cz;
            int secretIndex;
            if (secretSpot is not null)
            {
                (cx, cy, cz) = (secretSpot.X, secretSpot.Y, secretSpot.Z);
                secretIndex = zone.Objects.IndexOf(secretSpot);
            }
            else
            {
                cx = secrets.Average(o => o.X);
                cy = secrets.Average(o => o.Y);
                cz = secrets.Average(o => o.Z);
                secretIndex = -2;
                Warn(warnings, $"zone {zone.DisplayName}: implicit five-secret star placed in the middle of " +
                               $"{secrets.Count} secret triggers");
            }

            double? floor = FloorNear(zone.Structure, cx, cz, cy);
            if (floor is not null)
            {
                cy = floor.Value;
            }

            (int x, int y, int z) = LevelPoint(cx, cy + ItemLift, cz, scale, centre);
            int act = acts.GetValueOrDefault(secretIndex, acts.GetValueOrDefault(-2, 0)) & 0xFF;
            output.Insert(0, new LevelObject(
                "MODEL_NONE", "bhvHiddenStar", x, y, z, 0, (uint)((act << 24) | (4 << 16))));
        }

        int hiddenBlueCoins = zone.Objects.Count(o => o.Kind == "bluecoin");
        if (hiddenBlueCoins > 0 && !zone.Objects.Any(o => o.Kind == "blueswitch"))
        {
            Warn(warnings, $"zone {zone.DisplayName}: {hiddenBlueCoins} switch blue coins without a blue coin switch");
        }

        return output;
    }

    // ---------------------------------------------------------------------
    // Lua-side objects: sign panels, true blue coins, torch flames
    // ---------------------------------------------------------------------

    private static readonly Dictionary<string, (int X, int Z)> TorchFacing = new(StringComparer.Ordinal)
    {
        ["north"] = (0, -1),
        ["south"] = (0, 1),
        ["east"] = (1, 0),
        ["west"] = (-1, 0),
    };

    /// <summary>Sign of one zone, ready for the PANELS table.</summary>
    public static List<SignPanel> SignPanels(
        IZoneData zone, int zoneIndex, double scale, Vec3d centre, ref int panelNo, int areaNumber = 1)
    {
        var panels = new List<SignPanel>();
        foreach (PlacedObject obj in zone.Objects)
        {
            if (obj.Kind != ProjectNames.SignKind)
            {
                continue;
            }

            panelNo++;
            // a sign sits on the floor under it, not at the marker height
            double py = FloorNear(zone.Structure, obj.X, obj.Z, obj.Y) ?? obj.Y;
            (double x, double y, double z) = LevelPointF(obj.X, py, obj.Z, scale, centre);
            int yaw = Sm64Angle(obj.Facing);
            panels.Add(new SignPanel(zoneIndex, x, y, z, yaw, panelNo, SignDialogText(obj.Pages), areaNumber));
        }

        return panels;
    }

    /// <summary>Always-visible blue coins of one zone (one coin worth 5), Lua spawned.</summary>
    public static List<TrueBlueCoin> TrueBlueCoins(
        IZoneData zone, int zoneIndex, double scale, Vec3d centre, CoinGrounder? grounder = null, int areaNumber = 1)
    {
        var coins = new List<TrueBlueCoin>();
        foreach (PlacedObject obj in zone.Objects)
        {
            if (obj.Kind != ProjectNames.BlueCoinTrueKind)
            {
                continue;
            }

            double py = grounder is null
                ? obj.Y
                : grounder.GroundY(obj.Kind, obj.X, obj.Y, obj.Z);
            (double x, double y, double z) = LevelPointF(obj.X, py + 0.75, obj.Z, scale, centre);
            coins.Add(new TrueBlueCoin(zoneIndex, x, y, z, areaNumber));
        }

        return coins;
    }

    /// <summary>
    /// Collision of the pipes and the stakes. The engine behavior
    /// <c>bhvWarpPipe</c> loads the vanilla pipe collision itself: a hollow
    /// tube open on top, so Mario can drop in. An exporter box would close
    /// that mouth. A pipe that keeps the Lua trigger (new level destination)
    /// has no engine collision, so its level collision gets the same vanilla
    /// tube; a pipe whose warp was skipped gets nothing. The stake stays a
    /// solid box on the half-block lattice.
    /// </summary>
    /// <param name="luaPipes">The zone objects that become Lua-trigger pipes
    /// and need the tube in the level collision. When null, every pipe gets
    /// the tube (standalone use and tests).</param>
    public static List<Face> SolidColliders(
        IZoneData zone, double scale = 150, Vec3d centre = default,
        IReadOnlySet<PlacedObject>? luaPipes = null)
    {
        var faces = new List<Face>();
        foreach (PlacedObject obj in zone.Objects)
        {
            double py = FloorNear(zone.Structure, obj.X, obj.Z, obj.Y) ?? obj.Y;
            if (obj.Kind == ProjectNames.WarpPipeKind)
            {
                if (luaPipes is not null && !luaPipes.Contains(obj))
                {
                    continue;
                }

                AddPipeCollider(faces, obj.X, py, obj.Z, Math.Max(1.0, scale), centre);
            }
            else if (obj.Kind == "stake")
            {
                AddBox(faces, obj.X, obj.Z, py, 0.2, 1.0);
            }
        }

        return faces;
    }

    /// <summary>
    /// Vanilla warp pipe collision (<c>warp_pipe_seg3_collision_03009AC8</c>,
    /// <c>actors/warp_pipe/collision.inc.c</c>): an octagonal tube 205 tall,
    /// outer radius 154, inner radius 102, a floor at the bottom and an open
    /// top. The vertices keep the vanilla order, so the face normals match.
    /// </summary>
    private static void AddPipeCollider(
        List<Face> faces, double x, double y, double z, double scale, Vec3d centre)
    {
        int cx = (int)Math.Round((x - centre.X) * scale);
        int cy = (int)Math.Round((y - centre.Y) * scale);
        int cz = (int)Math.Round((z - centre.Z) * scale);
        var points = new Vec3i[PipeCollisionVertices.Length];
        for (int i = 0; i < points.Length; i++)
        {
            (int vx, int vy, int vz) = PipeCollisionVertices[i];
            points[i] = new Vec3i(vx + cx, vy + cy, vz + cz);
        }

        foreach ((int a, int b, int c) in PipeCollisionTriangles)
        {
            faces.Add(new Face
            {
                Points = new[] { points[a], points[b], points[c] },
                Tex = "none", Shade = 255, Layer = "hidden",
                Surface = "SURFACE_DEFAULT", Units = true,
            });
        }
    }

    private static readonly (int X, int Y, int Z)[] PipeCollisionVertices =
    {
        (-101, 0, 102), (102, 0, -101), (-101, 0, -101), (102, 0, 102),
        (0, 0, 154), (-108, 205, 109), (-108, 0, 109), (0, 205, 154),
        (-153, 205, 0), (0, 205, 102), (-71, 205, 72), (0, 0, 102),
        (72, 205, 72), (-71, 0, 72), (109, 205, 109), (-101, 0, 0),
        (-101, 205, 0), (109, 0, 109), (-153, 0, 0), (-108, 205, -108),
        (-71, 0, -71), (-108, 0, -108), (0, 205, -153), (0, 0, -101),
        (0, 0, -153), (109, 205, -108), (72, 0, -71), (109, 0, -108),
        (154, 205, 0), (102, 0, 0), (154, 0, 0), (72, 0, 72),
        (-71, 205, -71), (0, 205, -101), (72, 205, -71), (102, 205, 0),
    };

    private static readonly (int A, int B, int C)[] PipeCollisionTriangles =
    {
        (14, 12, 9), (0, 1, 2), (0, 3, 1), (4, 5, 6), (4, 7, 5),
        (6, 5, 8), (5, 9, 10), (5, 7, 9), (8, 5, 10), (11, 9, 12),
        (13, 9, 11), (13, 10, 9), (14, 9, 7), (19, 16, 32), (15, 16, 10),
        (8, 10, 16), (15, 10, 13), (17, 7, 4), (17, 14, 7), (6, 8, 18),
        (18, 8, 19), (19, 8, 16), (20, 16, 15), (20, 32, 16), (28, 25, 34),
        (21, 19, 22), (18, 19, 21), (22, 19, 32), (23, 32, 20), (23, 33, 32),
        (22, 32, 33), (24, 22, 25), (21, 22, 24), (25, 22, 33), (26, 34, 33),
        (26, 33, 23), (25, 33, 34), (24, 25, 27), (27, 25, 28), (30, 14, 17),
        (29, 34, 26), (29, 35, 34), (28, 34, 35), (30, 28, 14), (27, 28, 30),
        (28, 12, 14), (28, 35, 12), (31, 12, 35), (31, 35, 29), (11, 12, 31),
    };

    /// <summary>World blocks -> collision lattice (two units per block).</summary>
    private static void AddBox(
        List<Face> faces, double x, double z, double y, double half, double height)
    {
        // the collision lattice is half a block: keep at least one cell on each
        // side, or a small box (a stake) rounds to nothing
        int radius = Math.Max(1, (int)Math.Round(half * 2));
        int cx = (int)Math.Round(x * 2), cz = (int)Math.Round(z * 2);
        int Lx0 = cx - radius, Lx1 = cx + radius;
        int Lz0 = cz - radius, Lz1 = cz + radius;
        int Ly0 = (int)Math.Round(y * 2);
        int Ly1 = Math.Max(Ly0 + 1, (int)Math.Round((y + height) * 2));
        AddWalls(faces, Lx0, Lx1, Ly0, Ly1, Lz0, Lz1);
    }

    private static void AddWalls(
        List<Face> faces, int Lx0, int Lx1, int Ly0, int Ly1, int Lz0, int Lz1)
    {
        void Wall(Vec3i a, Vec3i b, Vec3i c, Vec3i d, Vec3d outward)
        {
            var quad = new[] { a, b, c, d };
            double ux = b.X - a.X, uy = b.Y - a.Y, uz = b.Z - a.Z;
            double vx = c.X - a.X, vy = c.Y - a.Y, vz = c.Z - a.Z;
            var normal = new Vec3d(
                uy * vz - uz * vy, uz * vx - ux * vz, ux * vy - uy * vx);
            if (normal.X * outward.X + normal.Y * outward.Y + normal.Z * outward.Z < 0)
            {
                Array.Reverse(quad);
            }

            faces.Add(new Face
            {
                Points = quad, Tex = "none", Shade = 255, Layer = "hidden",
                Surface = "SURFACE_DEFAULT",
            });
        }

        Wall(new Vec3i(Lx0, Ly0, Lz0), new Vec3i(Lx0, Ly0, Lz1), new Vec3i(Lx0, Ly1, Lz1), new Vec3i(Lx0, Ly1, Lz0), new Vec3d(-1, 0, 0));
        Wall(new Vec3i(Lx1, Ly0, Lz1), new Vec3i(Lx1, Ly0, Lz0), new Vec3i(Lx1, Ly1, Lz0), new Vec3i(Lx1, Ly1, Lz1), new Vec3d(1, 0, 0));
        Wall(new Vec3i(Lx1, Ly0, Lz0), new Vec3i(Lx0, Ly0, Lz0), new Vec3i(Lx0, Ly1, Lz0), new Vec3i(Lx1, Ly1, Lz0), new Vec3d(0, 0, -1));
        Wall(new Vec3i(Lx0, Ly0, Lz1), new Vec3i(Lx1, Ly0, Lz1), new Vec3i(Lx1, Ly1, Lz1), new Vec3i(Lx0, Ly1, Lz1), new Vec3d(0, 0, 1));
        Wall(new Vec3i(Lx0, Ly1, Lz0), new Vec3i(Lx0, Ly1, Lz1), new Vec3i(Lx1, Ly1, Lz1), new Vec3i(Lx1, Ly1, Lz0), new Vec3d(0, 1, 0));
    }

    /// <summary>
    /// Secret teleporters of a zone, in pairs: a channel must name exactly two
    /// pads of the same zone, otherwise both are left out of the mod. A zone
    /// with exactly two pads and no shared non-empty channel pairs them
    /// automatically under a unique export-time channel.
    /// </summary>
    public static List<SecretPad> SecretTeleports(
        IZoneData zone, int zoneIndex, double scale, Vec3d centre, List<string>? warnings = null, int areaNumber = 1)
    {
        var pads = new List<SecretPad>();
        List<PlacedObject> secretObjects = zone.Objects
            .Where(o => o.Kind == ProjectNames.SecretTpKind)
            .ToList();
        if (secretObjects.Count == 2)
        {
            string first = ProjectNames.NormalizeChannel(secretObjects[0].Channel);
            string second = ProjectNames.NormalizeChannel(secretObjects[1].Channel);
            string channel = first.Length > 0 && first == second
                ? first
                : UniqueSecretChannel(first, second);
            AddSecretPair(pads, zone, zoneIndex, scale, centre,
                secretObjects[0], secretObjects[1], channel, areaNumber);
            return pads;
        }

        var groups = new Dictionary<string, List<PlacedObject>>(StringComparer.Ordinal);
        var order = new List<string>();
        foreach (PlacedObject obj in secretObjects)
        {
            string channel = ProjectNames.NormalizeChannel(obj.Channel);
            if (!groups.TryGetValue(channel, out List<PlacedObject>? list))
            {
                list = new List<PlacedObject>();
                groups[channel] = list;
                order.Add(channel);
            }

            list.Add(obj);
        }

        foreach (string channel in order)
        {
            List<PlacedObject> list = groups[channel];
            if (channel.Length == 0)
            {
                Warn(warnings, $"zone {zone.DisplayName}: {list.Count} secret teleporter(s) with no channel were skipped");
                continue;
            }

            if (list.Count != 2)
            {
                Warn(warnings, $"zone {zone.DisplayName}: secret teleporter channel '{channel}' has " +
                               $"{list.Count} pads, exactly two are needed (skipped)");
                continue;
            }

            AddSecretPair(pads, zone, zoneIndex, scale, centre, list[0], list[1], channel, areaNumber);
        }

        return pads;
    }

    private static void AddSecretPair(
        List<SecretPad> pads, IZoneData zone, int zoneIndex, double scale, Vec3d centre,
        PlacedObject first, PlacedObject second, string channel, int areaNumber = 1)
    {
        (double x0, double y0, double z0) = LevelPointF(
            first.X, FloorNear(zone.Structure, first.X, first.Z, first.Y) ?? first.Y,
            first.Z, scale, centre);
        (double x1, double y1, double z1) = LevelPointF(
            second.X, FloorNear(zone.Structure, second.X, second.Z, second.Y) ?? second.Y,
            second.Z, scale, centre);
        // each pad keeps its own switch, like the Paramètres tab shows
        pads.Add(new SecretPad(zoneIndex, x0, y0, z0, channel, x1, y1, z1, first.Particles, areaNumber));
        pads.Add(new SecretPad(zoneIndex, x1, y1, z1, channel, x0, y0, z0, second.Particles, areaNumber));
    }

    /// <summary>First free channel name among <c>auto</c>, <c>auto2</c>, ...</summary>
    private static string UniqueSecretChannel(string first, string second)
    {
        int number = 1;
        while (true)
        {
            string candidate = number == 1 ? "auto" : $"auto{number}";
            if (candidate != first && candidate != second)
            {
                return candidate;
            }

            number++;
        }
    }

    /// <summary>Classic teleporters whose Paramètres tab asked for sparkles.</summary>
    public static List<TeleportSpot> TeleportSpots(
        IZoneData zone, int zoneIndex, double scale, Vec3d centre, int areaNumber = 1)
    {
        var spots = new List<TeleportSpot>();
        foreach (PlacedObject obj in zone.Objects)
        {
            if (obj.Kind != "teleporter" || !obj.Particles)
            {
                continue;
            }

            // the warp trigger sits MarkerHeight above the floor; the sparkles
            // must share it, not hang below the ring
            double py = (FloorNear(zone.Structure, obj.X, obj.Z, obj.Y) ?? obj.Y) + MarkerHeight;
            (double x, double y, double z) = LevelPointF(obj.X, py, obj.Z, scale, centre);
            spots.Add(new TeleportSpot(zoneIndex, x, y, z, areaNumber));
        }

        return spots;
    }

    /// <summary>Poundable stakes of one zone, standing on the floor under the marker.</summary>
    public static List<Stake> Stakes(IZoneData zone, int zoneIndex, double scale, Vec3d centre, int areaNumber = 1)
    {
        var stakes = new List<Stake>();
        foreach (PlacedObject obj in zone.Objects)
        {
            if (obj.Kind != "stake")
            {
                continue;
            }

            double py = FloorNear(zone.Structure, obj.X, obj.Z, obj.Y) ?? obj.Y;
            (double x, double y, double z) = LevelPointF(obj.X, py, obj.Z, scale, centre);
            stakes.Add(new Stake(zoneIndex, x, y, z, areaNumber));
        }

        return stakes;
    }

    /// <summary>Flame actor for every torch block: the mesh alone cannot animate.</summary>
    public static List<TorchFlame> Torches(
        IZoneData zone, Project project, int zoneIndex, double scale, Vec3d centre, int areaNumber = 1)
    {
        var flames = new List<TorchFlame>();
        foreach (KeyValuePair<(int X, int Y, int Z), Cell> entry in TorchCells(zone, project))
        {
            Cell cell = entry.Value;
            (string model, double factor) = BlockCatalog.TorchFlames.TryGetValue(cell.Block, out var spec)
                ? spec
                : ("E_MODEL_RED_FLAME", 1.0);
            (int dx, int dz) = TorchFacing.GetValueOrDefault(cell.Facing, (0, 1));
            double ox = 0.0, oz = 0.0, oy = 1.55;
            if (cell.Shape == "wall_torch")
            {
                ox = dx * 0.35;
                oz = dz * 0.35;
                oy = 1.85;
            }

            // the reference keeps the fractional level units here
            (double x, double y, double z) = LevelPointF(
                entry.Key.X + 0.5 + ox, entry.Key.Y + oy, entry.Key.Z + 0.5 + oz, scale, centre);
            flames.Add(new TorchFlame(zoneIndex, x, y, z, model, factor, areaNumber));
        }

        return flames;
    }

    /// <summary>Torch voxels of a zone, in the reference's y/z/x order.</summary>
    private static List<KeyValuePair<(int X, int Y, int Z), Cell>> TorchCells(IZoneData zone, Project project)
    {
        var found = new List<KeyValuePair<(int X, int Y, int Z), Cell>>();
        if (zone.Structure is null)
        {
            return found;
        }

        Dictionary<(int X, int Y, int Z), Cell> cells;
        try
        {
            cells = ZoneCompiler.BuildCells(zone, project.Surface);
        }
        catch (Exception)
        {
            return found;
        }

        foreach (KeyValuePair<(int X, int Y, int Z), Cell> entry in cells
                     .OrderBy(kv => kv.Key.Y)
                     .ThenBy(kv => kv.Key.Z)
                     .ThenBy(kv => kv.Key.X))
        {
            if (BlockCatalog.TorchBlocks.Contains(entry.Value.Block))
            {
                found.Add(entry);
            }
        }

        return found;
    }

    /// <summary>
    /// Editor pages to one SM64 dialog string: each page is padded to four
    /// lines and the join adds the fourth newline that starts the next box.
    /// </summary>
    public static string SignDialogText(IEnumerable<string> pages)
    {
        var clean = pages
            .Select(page => (page ?? string.Empty).Trim())
            .Where(page => page.Length > 0)
            .ToList();
        if (clean.Count == 0)
        {
            clean.Add("...");
        }

        var boxes = new List<string>();
        foreach (string page in clean)
        {
            var lines = new List<string>();
            string[] rawLines = page.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            foreach (string raw in rawLines)
            {
                List<string> wrapped = Wrap(raw, 26);
                if (wrapped.Count == 0)
                {
                    wrapped.Add(string.Empty);
                }

                lines.AddRange(wrapped);
            }

            if (lines.Count == 0)
            {
                lines.Add(string.Empty);
            }

            for (int i = 0; i < lines.Count; i += 4)
            {
                var box = lines.Skip(i).Take(4).ToList();
                while (box.Count < 4)
                {
                    box.Add(string.Empty);
                }

                boxes.Add(string.Join("\n", box));
            }
        }

        return string.Join("\n", boxes);
    }

    /// <summary>Greedy word wrap, like <c>textwrap.wrap(text, width)</c>.</summary>
    public static List<string> Wrap(string text, int width)
    {
        var lines = new List<string>();
        var current = new System.Text.StringBuilder();
        foreach (string word in (text ?? string.Empty).Split((char[])null!, StringSplitOptions.RemoveEmptyEntries))
        {
            string rest = word;
            while (rest.Length > width)
            {
                int room = width - current.Length - (current.Length > 0 ? 1 : 0);
                if (room <= 0 && current.Length > 0)
                {
                    lines.Add(current.ToString());
                    current.Clear();
                    room = width;
                }

                int take = Math.Min(Math.Max(1, room), rest.Length);
                if (current.Length > 0)
                {
                    current.Append(' ');
                }

                current.Append(rest[..take]);
                rest = rest[take..];
                if (current.Length >= width)
                {
                    lines.Add(current.ToString());
                    current.Clear();
                }
            }

            if (rest.Length == 0)
            {
                continue;
            }

            int extra = current.Length > 0 ? rest.Length + 1 : rest.Length;
            if (current.Length > 0 && current.Length + extra > width)
            {
                lines.Add(current.ToString());
                current.Clear();
            }

            if (current.Length > 0)
            {
                current.Append(' ');
            }

            current.Append(rest);
        }

        if (current.Length > 0)
        {
            lines.Add(current.ToString());
        }

        return lines;
    }

    /// <summary>
    /// Real yellow coins of a coin line or a coin circle. When yellow coin
    /// grounding is on, a generated coin whose start point is inside water
    /// keeps the placed height: in-water coins are not moved.
    /// </summary>
    public static List<PlacedObject> CompositeCoins(IZoneData zone, PlacedObject obj, CoinGrounder? grounder = null)
    {
        int count = obj.Kind == "coinline" ? 5 : obj.Kind == "coincircle" ? 8 : 0;
        if (count == 0)
        {
            return new List<PlacedObject>();
        }

        var offsets = new List<(double X, double Z)>();
        if (obj.Kind == "coinline")
        {
            double angle = (obj.Facing % 360) * Math.PI / 180.0;
            double dx = Math.Sin(angle), dz = Math.Cos(angle);
            for (int step = 0; step < count; step++)
            {
                double distance = step - (count - 1) / 2.0;
                offsets.Add((distance * dx, distance * dz));
            }
        }
        else
        {
            for (int i = 0; i < count; i++)
            {
                offsets.Add((Math.Sin(i * 2 * Math.PI / count) * 2.0,
                             Math.Cos(i * 2 * Math.PI / count) * 2.0));
            }
        }

        var coins = new List<PlacedObject>();
        bool keepInWater = grounder is not null && grounder.Applies("coin");
        foreach ((double ox, double oz) in offsets)
        {
            double x = obj.X + ox, z = obj.Z + oz;
            double y = keepInWater && grounder!.InWater(x, obj.Y, z)
                ? obj.Y
                : FloorNear(zone.Structure, x, z, obj.Y) ?? obj.Y;
            coins.Add(new PlacedObject { Kind = "coin", X = x, Y = y, Z = z });
        }

        return coins;
    }

    // ---------------------------------------------------------------------
    // model loads
    // ---------------------------------------------------------------------

    /// <summary><c>LOAD_MODEL_FROM_GEO</c> pairs for every model a level uses.</summary>
    public static List<(string Model, string Geo)> ModelLoads(
        List<LevelObject> objects,
        IReadOnlyList<string> kinds,
        string markerModel,
        IEnumerable<string> extraModels)
    {
        var wanted = new List<string>();
        bool hasTeleporter = false;

        void Add(string model)
        {
            if (!string.IsNullOrEmpty(model) && ModelGeos.ContainsKey(model) && !wanted.Contains(model))
            {
                wanted.Add(model);
            }
        }

        foreach (string model in extraModels)
        {
            Add(model);
        }

        foreach (LevelObject obj in objects)
        {
            Add(obj.Model);
        }

        foreach (string kind in kinds)
        {
            // a box spawns its content on its own
            if (BoxModels.TryGetValue(kind, out string? boxModel))
            {
                Add(boxModel);
                Add("MODEL_EXCLAMATION_BOX_OUTLINE");
            }

            foreach (string extra in ExtraModelLoads.GetValueOrDefault(kind, Array.Empty<string>()))
            {
                Add(extra);
            }

            if (ProjectNames.IsWarp(kind))
            {
                hasTeleporter = true;
            }
        }

        if (hasTeleporter)
        {
            Add(markerModel);
        }

        // Mr. I spawns its iris child with MODEL_MR_I_IRIS, even when only
        // MODEL_MR_I was placed by hand
        if (wanted.Contains("MODEL_MR_I"))
        {
            Add("MODEL_MR_I_IRIS");
        }

        // several actors share one vanilla model id (0x67 Whomp/Mr. I, 0x66
        // Moneybag/Mr. I iris, 0x54 Pokey head/Boo/Bullet Bill/Spindrift, ...).
        // A model the engine code spawns or sets by its vanilla id stays on
        // that slot; the other model is loaded in a free slot and the placed
        // objects are rewritten to point at it.
        var used = new Dictionary<int, string>();
        var placed = new HashSet<string>(StringComparer.Ordinal);
        var alias = new Dictionary<string, int>(StringComparer.Ordinal);
        var pinned = new (string Model, int Slot)[]
        {
            // spawned by bhv_moneybag_hidden_loop; wins 0x66 over the iris
            ("MODEL_MONEYBAG", 0x66),
            // spawned by bhvMrI as a child (0x66)
            ("MODEL_MR_I_IRIS", 0x66),
            // bhvMrI sets its own body model to MODEL_MR_I
            ("MODEL_MR_I", 0x67),
            // spawned by bhvPokey / bhvEyerokBoss / bhvKoopa / bhvBobomb /
            // Mr. I particles with their vanilla ids
            ("MODEL_POKEY_HEAD", 0x54),
            ("MODEL_POKEY_BODY_PART", 0x55),
            ("MODEL_EYEROK_LEFT_HAND", 0x58),
            ("MODEL_EYEROK_RIGHT_HAND", 0x59),
            ("MODEL_KOOPA_SHELL", 0xBE),
            ("MODEL_BLACK_BOBOMB", 0xBC),
            ("MODEL_PURPLE_MARBLE", 0xAA),
            // shot by bhvSnufit with the vanilla MODEL_BOWLING_BALL id
            ("MODEL_BOWLING_BALL", 0xB4),
        };
        // ids with no vanilla model (0xE8 is Toad, 0xE2..0xF7 are player models):
        // alias into one of these, never into a used slot
        int[] candidates =
        {
            0xBD, 0xC4, 0xC5, 0xC6, 0xD3, 0x9D, 0xA9, 0xAB, 0x92, 0x93, 0x7E, 0x8D,
            0x97, 0x98, 0x99, 0x9A, 0x9B,
        };
        int nextCandidate = 0;
        var reserved = new HashSet<int>(ModelNumeric.Values);
        foreach ((string model, int slot) in pinned)
        {
            if (!wanted.Contains(model) || used.ContainsKey(slot))
            {
                continue;
            }

            used[slot] = model;
            placed.Add(model);
        }

        foreach (string model in wanted)
        {
            if (placed.Contains(model) || !ModelNumeric.TryGetValue(model, out int number))
            {
                continue;
            }

            if (used.ContainsKey(number))
            {
                while (nextCandidate < candidates.Length
                       && (used.ContainsKey(candidates[nextCandidate]) || reserved.Contains(candidates[nextCandidate])))
                {
                    nextCandidate++;
                }

                int slot;
                if (nextCandidate < candidates.Length)
                {
                    slot = candidates[nextCandidate++];
                }
                else
                {
                    slot = 0x100;
                    while (reserved.Contains(slot) || used.ContainsKey(slot))
                    {
                        slot++;
                    }
                }

                alias[model] = slot;
                used[slot] = model;
                placed.Add(model);
            }
            else
            {
                used[number] = model;
                placed.Add(model);
            }
        }

        if (alias.Count > 0)
        {
            for (int i = 0; i < objects.Count; i++)
            {
                if (alias.TryGetValue(objects[i].Model, out int slot))
                {
                    objects[i] = objects[i] with { Model = $"0x{slot:X2}" };
                }
            }
        }

        var loads = new List<(string Model, string Geo)>();
        foreach (string model in wanted)
        {
            loads.Add((alias.TryGetValue(model, out int slot) ? $"0x{slot:X2}" : model, ModelGeos[model]));
        }

        return loads;
    }

    /// <summary>Models of box contents, sign posts and torches, which Lua spawns later.</summary>
    public static List<string> ExtraModels(IZoneData zone, Project project)
    {
        var extra = new List<string>();
        if (zone.Objects.Any(o => o.Kind == ProjectNames.BlueCoinTrueKind))
        {
            extra.Add("MODEL_BLUE_COIN");
        }

        if (zone.Objects.Any(o => o.Kind == ProjectNames.SignKind))
        {
            extra.Add("MODEL_WOODEN_SIGNPOST");
        }

        if (zone.Objects.Any(o => o.Kind == ProjectNames.WarpPipeKind))
        {
            extra.Add("MODEL_BITS_WARP_PIPE");
        }

        if (zone.Objects.Any(o => o.Kind is "flame" or "blueflame")
            || zone.Structure is not null && TorchCells(zone, project).Count > 0)
        {
            extra.Add("MODEL_RED_FLAME");
            extra.Add("MODEL_BLUE_FLAME");
        }

        if (zone.Objects.Any(o => o.Kind == "stake"))
        {
            extra.Add("MODEL_WOODEN_POST");
        }

        // sparkles are per teleporter now, classic or secret
        if (zone.Objects.Any(o => (o.Kind is ProjectNames.SecretTpKind or "teleporter")
                                  && o.Particles))
        {
            extra.Add("MODEL_SPARKLES");
        }

        if (AutoRedstar(zone) || AutoSecretstar(zone)
            || zone.Objects.Any(o => IsStarSourceKind(o.Kind)))
        {
            extra.Add("MODEL_STAR");
        }

        return extra;
    }

    // ---------------------------------------------------------------------
    // preflight
    // ---------------------------------------------------------------------

    /// <summary>Every problem the UI should confirm before writing a mod.</summary>
    public static List<string> Preflight(IEnumerable<Zone> zones)
    {
        var issues = new List<string>();
        foreach (Zone zone in zones)
        {
            if (zone.Areas.Count > Zone.MaxAreas)
            {
                issues.Add($"zone {zone.Name}: {zone.Areas.Count} sections, only {Zone.MaxAreas} " +
                           "areas fit in one SM64 level");
            }

            bool multi = zone.Areas.Count > 1;
            if (multi && zone.HasAnyStructure)
            {
                foreach (ZoneArea empty in zone.Areas.Where(area => !area.HasStructure))
                {
                    issues.Add($"zone {zone.Name}: section '{empty.Name}' is empty (ignored by the export)");
                }
            }

            // Red coins, the red-coin star and the five secrets live in one
            // SM64 area at a time: each section is checked on its own, so a
            // level can hold one complete red-coin star per section.
            for (int ai = 0; ai < zone.Areas.Count; ai++)
            {
                ZoneArea area = zone.Areas[ai];
                string label = multi ? $"zone {zone.Name} section '{area.Name}'" : $"zone {zone.Name}";
                int coins = area.Objects.Count(o => o.Kind == "redcoin");
                if (coins > 0)
                {
                    var details = new List<string>();
                    if (coins != 8)
                    {
                        details.Add(coins < 8
                            ? $"{coins} red coins (8 needed for the star)"
                            : $"{coins} red coins (only 8 fit the red-coin star)");
                    }

                    if (!area.Objects.Any(o => o.Kind is "redstar" or ProjectNames.RedstarSpotKind))
                    {
                        details.Add("no red-coin star and no appearance spot");
                    }

                    if (details.Count > 0)
                    {
                        issues.Add($"{label}: red coins: " + string.Join("; ", details));
                    }
                }

                int secrets = SecretCount(area);
                bool hasSecretSpot = SecretSpot(area) is not null;
                if (secrets > 0 || hasSecretSpot)
                {
                    var details = new List<string>();
                    if (secrets > 0 && secrets != 5)
                    {
                        details.Add($"{secrets} secret triggers (5 needed)");
                    }

                    if (secrets > 0 && !hasSecretSpot)
                    {
                        details.Add("no secret star receptacle");
                    }

                    if (hasSecretSpot && secrets == 0)
                    {
                        details.Add("secret receptacle without triggers");
                    }

                    if (details.Count > 0)
                    {
                        issues.Add($"{label}: five secrets: " + string.Join("; ", details));
                    }
                }
            }

            int sources = LevelStarSources(zone).Count;
            if (sources > MaxStarSlots)
            {
                issues.Add($"zone {zone.Name}: {sources} star sources" +
                           (multi ? " over all sections" : "") +
                           $", only {MaxStarSlots} course star slots exist");
            }
        }

        return issues;
    }

    /// <summary>Preflight with teleporter destination checks across sections.</summary>
    public static List<string> Preflight(Project project)
    {
        List<string> issues = Preflight(project.Zones.Where(zone => zone.HasAnyStructure));
        foreach (Zone zone in project.Zones.Where(zone => zone.HasAnyStructure))
        {
            if (zone.EntryArea < 0 || zone.EntryArea >= zone.Areas.Count
                || !zone.Areas[zone.EntryArea].HasStructure)
            {
                issues.Add($"zone {zone.Name}: the entry section has no structure");
            }

            foreach (ZoneArea area in zone.Areas)
            {
                string label = $"zone {zone.Name}/{area.Name}";
                for (int oi = 0; oi < area.Objects.Count; oi++)
                {
                    PlacedObject obj = area.Objects[oi];
                    if (!ProjectNames.IsWarp(obj.Kind) || obj.Target < 0)
                    {
                        continue;
                    }

                    if (obj.Target >= project.Zones.Count)
                    {
                        issues.Add($"{label}: {obj.Kind} destination zone {obj.Target + 1} does not exist");
                        continue;
                    }

                    Zone target = project.Zones[obj.Target];
                    if (!target.HasAnyStructure)
                    {
                        issues.Add($"{label}: {obj.Kind} destination '{target.Name}' has no structure");
                        continue;
                    }

                    if (ReferenceEquals(target, zone) && obj.TargetArea == zone.Areas.IndexOf(area))
                    {
                        issues.Add($"{label}: {obj.Kind} points at its own section and is skipped");
                        continue;
                    }

                    if (obj.TargetArea < 0 || obj.TargetArea >= target.Areas.Count)
                    {
                        issues.Add($"{label}: {obj.Kind} destination '{target.Name}' has no section {obj.TargetArea + 1}");
                    }
                    else if (!target.Areas[obj.TargetArea].HasStructure)
                    {
                        issues.Add($"{label}: {obj.Kind} destination '{target.Name}/{target.Areas[obj.TargetArea].Name}' has no structure");
                    }
                }
            }
        }

        return issues;
    }

    // ---------------------------------------------------------------------
    // shared helpers
    // ---------------------------------------------------------------------

    public static void Warn(List<string>? warnings, string message)
    {
        if (warnings is not null && !warnings.Contains(message))
        {
            warnings.Add(message);
        }
    }

    /// <summary>Degrees to SM64 angle units (0x10000 = 360 degrees).</summary>
    public static int Sm64Angle(double degrees) =>
        (int)Math.Round((((degrees % 360) + 360) % 360) * 65536 / 360.0) % 65536;

    /// <summary>SM64 angle units to whole degrees (0x10000 = 360 degrees).</summary>
    public static int AngleDegrees(int angle) =>
        (int)Math.Round((angle & 0xFFFF) * 360.0 / 65536.0) % 360;

    /// <summary>World lattice position -> level-local units.</summary>
    public static (int X, int Y, int Z) LevelPoint(double x, double y, double z, double scale, Vec3d centre) =>
        ((int)Math.Round((x - centre.X) * scale),
         (int)Math.Round((y - centre.Y) * scale),
         (int)Math.Round((z - centre.Z) * scale));

    /// <summary>Same conversion without rounding, for the Lua tables.</summary>
    public static (double X, double Y, double Z) LevelPointF(double x, double y, double z, double scale, Vec3d centre) =>
        ((x - centre.X) * scale, (y - centre.Y) * scale, (z - centre.Z) * scale);

    public static double? FloorNear(Structure? structure, double x, double z, double y) =>
        Terrain.FloorNear(structure, x, z, y);

    /// <summary>
    /// True for a block that stops Mario. Cross plants never do: they have no
    /// collision, so they are not a floor, a ceiling or a spawn support.
    /// </summary>
    public static bool SolidAt(Structure? structure, int x, int y, int z) =>
        BlockCatalog.IsSolidAt(structure, x, y, z);

    public static List<double> FloorLevels(Structure? structure, double x, double z) =>
        Terrain.FloorLevels(structure, x, z);

    public static int Clearance(Structure? structure, double x, double z, double level) =>
        Terrain.Clearance(structure, x, z, level);

    public static double? PlacementFloor(Structure? structure, double x, double z, int minClearance = 3) =>
        Terrain.PlacementFloor(structure, x, z, minClearance);

    public static double? SafeFloor(Structure? structure, double x, double z, double currentY,
        int minClearance = 3) =>
        Terrain.SafeFloor(structure, x, z, currentY, minClearance);
}
