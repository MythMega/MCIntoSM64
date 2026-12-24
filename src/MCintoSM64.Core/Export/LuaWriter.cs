using System.Globalization;
using System.Text;
using MCintoSM64.Core.Models;

namespace MCintoSM64.Core.Export;

/// <summary>
/// One exported section: an SM64 area of its parent level. <c>AreaIndex</c>
/// is the zero-based section index; the engine area number is AreaIndex + 1.
/// </summary>
public sealed record AreaPlanEntry(
    int AreaIndex,
    ZoneArea Area,
    List<Mesh.Chunk> Chunks,
    Mesh.Vec3d Centre,
    double Scale,
    IReadOnlyDictionary<int, int> Acts,
    int SpawnX,
    int SpawnY,
    int SpawnZ,
    int SpawnYaw,
    double DeathY)
{
    public int AreaNumber => AreaIndex + 1;
}

/// <summary>One exported level: its folder, course, star names and sections.</summary>
public sealed record LevelPlanEntry(
    int ZoneIndex,
    Zone Zone,
    List<AreaPlanEntry> Areas,
    double Scale,
    int Course,
    IReadOnlyList<string> ActNames,
    string LevelName,
    string LevelConst)
{
    /// <summary>True when this zone replaces a vanilla level entry (option B).</summary>
    public bool IsVanilla => LevelConst.Length > 0;

    /// <summary>The exported section used when a warp does not name one.</summary>
    public AreaPlanEntry EntryArea =>
        Areas.FirstOrDefault(area => area.AreaIndex == Zone.EntryArea) ?? Areas[0];
}

/// <summary>
/// <c>main.lua</c> and <c>commands.txt</c> of a generated mod.
/// The Lua keeps level registration, the start-zone guard, the death
/// respawn, the teleporters, the chat warp command and the borrowed-course
/// star flags in step with the Python exporter.
/// </summary>
public static class LuaWriter
{
    /// <summary>Water profile segment in engine units, surface lowered by 1/16 block.</summary>
    public static (int Bottom, int Level) WaterSegmentUnits(WaterSegment seg, Mesh.Vec3d centre, double scale) =>
        ((int)Math.Round((seg.Bottom - centre.Y) * scale),
         (int)Math.Round((ZoneCompiler.LoweredWaterLevel(seg.Level) - centre.Y) * scale));

    public static string Commands(IReadOnlyList<LevelPlanEntry> plan, string slug)
    {
        var builder = new StringBuilder();
        for (int i = 0; i < plan.Count; i++)
        {
            LevelPlanEntry entry = plan[i];
            builder.Append($"# teleport to zone {i + 1} {entry.Zone.Name} ({entry.Zone.Kind})\n");
            builder.Append($"/{slug}-warp {entry.Zone.Name}\n");
            foreach (AreaPlanEntry area in entry.Areas.OrderBy(a => a.AreaNumber))
            {
                if (area.AreaIndex != entry.EntryArea.AreaIndex)
                {
                    builder.Append($"# section {area.Area.Name} (area {area.AreaNumber})\n");
                    builder.Append($"/{slug}-warp {entry.Zone.Name} {area.Area.Name}\n");
                }
            }

            builder.Append('\n');
        }

        return builder.ToString();
    }

    public static string Mod(
        Project project,
        string slug,
        IReadOnlyList<LevelPlanEntry> plan,
        int hubIndex,
        int startIndex,
        double radius,
        double height,
        List<string>? warnings = null,
        bool irisAlias = false,
        CoinGroundSettings coinGround = default)
    {
        string zones = ZoneTable(plan);
        var panels = new List<SignPanel>();
        var bluecoins = new List<TrueBlueCoin>();
        var torches = new List<TorchFlame>();
        var stakes = new List<Stake>();
        var secretPads = new List<SecretPad>();
        var teleports = new List<TeleportSpot>();
        var bossStars = new List<(int ZoneIndex, int Area, string Field, double X, double Y, double Z)>();
        var waterRows = new List<string>();
        int panelNo = 0;
        for (int i = 0; i < plan.Count; i++)
        {
            LevelPlanEntry entry = plan[i];
            foreach (AreaPlanEntry section in entry.Areas.OrderBy(area => area.AreaNumber))
            {
                int ai = section.AreaNumber;
                panels.AddRange(LevelObjects.SignPanels(
                    section.Area, i + 1, section.Scale, section.Centre, ref panelNo, ai));
                torches.AddRange(LevelObjects.Torches(
                    section.Area, project, i + 1, section.Scale, section.Centre, ai));
                stakes.AddRange(LevelObjects.Stakes(section.Area, i + 1, section.Scale, section.Centre, ai));
                secretPads.AddRange(LevelObjects.SecretTeleports(
                    section.Area, i + 1, section.Scale, section.Centre, warnings, ai));
                teleports.AddRange(LevelObjects.TeleportSpots(
                    section.Area, i + 1, section.Scale, section.Centre, ai));
                var waterCells = ZoneCompiler.BuildCells(section.Area, project.Surface);
                CoinGrounder? blueGrounder = CoinGrounder.Create(section.Area, waterCells, coinGround);
                bluecoins.AddRange(LevelObjects.TrueBlueCoins(
                    section.Area, i + 1, section.Scale, section.Centre, blueGrounder, ai));
                foreach (WaterOverride over in ZoneCompiler.WaterOverrides(waterCells))
                {
                    int x1 = (int)Math.Round((over.X1 - section.Centre.X) * section.Scale);
                    int z1 = (int)Math.Round((over.Z1 - section.Centre.Z) * section.Scale);
                    int x2 = (int)Math.Round((over.X2 - section.Centre.X) * section.Scale);
                    int z2 = (int)Math.Round((over.Z2 - section.Centre.Z) * section.Scale);
                    string segs = string.Join(", ", over.Segments.Select(seg =>
                    {
                        (int b, int l) = WaterSegmentUnits(seg, section.Centre, section.Scale);
                        return $"{{ b = {b}, l = {l} }}";
                    }));
                    waterRows.Add(
                        $"    {{ zi = {i + 1}, ai = {ai}, x1 = {x1}, z1 = {z1}, x2 = {x2}, z2 = {z2}, " +
                        $"segs = {{ {segs} }} }},");
                }

                foreach (PlacedObject obj in section.Area.Objects)
                {
                    if (!LevelObjects.BossStarFields.TryGetValue(obj.Kind, out string? field))
                    {
                        continue;
                    }

                    (double bx, double by, double bz) = LevelObjects.LevelPointF(
                        obj.X, obj.Y + LevelObjects.ItemLift, obj.Z, section.Scale, section.Centre);
                    // a little above the floor marker, like a vanilla star
                    bossStars.Add((i + 1, ai, field, bx, by + 120, bz));
                }
            }
        }

        string panelRows = string.Join("\n", panels.Select(panel =>
            $"    {{ zi = {panel.ZoneIndex}, ai = {panel.Area}, x = {Num(panel.X)}, y = {Num(panel.Y)}, z = {Num(panel.Z)}, " +
            $"yaw = {panel.Yaw}, dialog = {panel.Dialog}, text = {LuaQuote(panel.Text)} }},"));
        string bluecoinRows = string.Join("\n", bluecoins.Select(coin =>
            $"    {{ zi = {coin.ZoneIndex}, ai = {coin.Area}, x = {Num(coin.X)}, y = {Num(coin.Y)}, z = {Num(coin.Z)} }},"));
        string torchRows = string.Join("\n", torches.Select(flame =>
            $"    {{ zi = {flame.ZoneIndex}, ai = {flame.Area}, x = {Num(flame.X)}, y = {Num(flame.Y)}, z = {Num(flame.Z)}, " +
            $"model = {flame.Model}, scale = {Num(flame.Scale)} }},"));
        string stakeRows = string.Join("\n", stakes.Select(stake =>
            $"    {{ zi = {stake.ZoneIndex}, ai = {stake.Area}, x = {Num(stake.X)}, y = {Num(stake.Y)}, z = {Num(stake.Z)} }},"));
        string secretRows = string.Join("\n", secretPads.Select(pad =>
            $"    {{ zi = {pad.ZoneIndex}, ai = {pad.Area}, x = {Num(pad.X)}, y = {Num(pad.Y)}, z = {Num(pad.Z)}, " +
            $"ch = {LuaQuote(pad.Channel)}, tx = {Num(pad.TargetX)}, ty = {Num(pad.TargetY)}, " +
            $"tz = {Num(pad.TargetZ)}, sparkles = {(pad.Particles ? "true" : "false")} }},"));
        string teleportRows = string.Join("\n", teleports.Select(spot =>
            $"    {{ zi = {spot.ZoneIndex}, ai = {spot.Area}, x = {Num(spot.X)}, y = {Num(spot.Y)}, " +
            $"z = {Num(spot.Z)} }},"));
        string bossRows = string.Join("\n", bossStars.Select(boss =>
            $"    {{ zi = {boss.ZoneIndex}, ai = {boss.Area}, field = {LuaQuote(boss.Field)}, " +
            $"x = {Num(boss.X)}, y = {Num(boss.Y)}, z = {Num(boss.Z)} }},"));

        string template = Template
            .Replace("@TITLE@", LuaQuote(project.Name))
            .Replace("@SLUG@", slug)
            .Replace("@ZONES@", zones)
            .Replace("@PANELS@", panelRows)
            .Replace("@BLUECOINS@", bluecoinRows)
            .Replace("@WATERPROFILES@", string.Join("\n", waterRows))
            .Replace("@TORCHES@", torchRows)
            .Replace("@STAKES@", stakeRows)
            .Replace("@SECRETPADS@", secretRows)
            .Replace("@BOSSSTARS@", bossRows)
            .Replace("@PANEL_CODE@", PanelCode)
            .Replace("@MODEL_FIX@", irisAlias ? IrisAliasCode : string.Empty)
            // Lua tables are 1-based: the plan index 0 is LEVELS[1]
            .Replace("@HUB@", (hubIndex + 1).ToString(CultureInfo.InvariantCulture))
            .Replace("@START@", (startIndex + 1).ToString(CultureInfo.InvariantCulture))
            .Replace("@START_AREA@", plan[Math.Clamp(startIndex, 0, plan.Count - 1)].EntryArea.AreaNumber
                .ToString(CultureInfo.InvariantCulture))
            .Replace("@START_CODE@", StartCode)
            .Replace("@COURSE_SLOTS@", LevelObjects.CourseSlots.ToString(CultureInfo.InvariantCulture))
            .Replace("@RADIUS@", Num(radius))
            .Replace("@HEIGHT@", Num(height))
            .Replace("@TELEPORTS@", teleportRows)
            .Replace("@DEVLOG@", project.DevLog ? "true" : "false");
        return template;
    }

    private static int LuaSkyboxValue(ZoneArea area) =>
        area.Skybox == Zone.SkyboxCustom && area.SkyboxBytes.Length > 0
            ? 10
            : area.Skybox is >= 0 and <= 9 ? area.Skybox : -1;

    private static string ZoneTable(IReadOnlyList<LevelPlanEntry> plan)
    {
        var builder = new StringBuilder();
        foreach (LevelPlanEntry entry in plan)
        {
            Zone zone = entry.Zone;
            AreaPlanEntry primary = entry.EntryArea;
            string acts = string.Join(",\n            ", entry.ActNames.Select(LuaQuote));
            string courseName = LuaQuote($"{entry.Course,2} {zone.Name.ToUpperInvariant()}");
            string levelNum = entry.IsVanilla ? entry.LevelConst : "0";
            builder.Append("    {\n");
            builder.Append($"        level = \"level_{entry.LevelName}_entry\",\n");
            // A vanilla replacement is already registered by the engine; only
            // a new level (a 16th zone) needs level_register() at runtime.
            builder.Append($"        level_num = {levelNum},\n");
            builder.Append($"        name = {LuaQuote(zone.Name)},\n");
            builder.Append($"        kind = \"{ZoneKind.Normalize(zone.Kind)}\",\n");
            builder.Append($"        course = {entry.Course},\n");
            builder.Append($"        course_name = {courseName},\n");
            builder.Append($"        entry_area = {primary.AreaNumber},\n");
            builder.Append("        acts = {\n");
            builder.Append($"            {acts}\n");
            builder.Append("        },\n");
            // Kept at zone level for old readers: values of the entry section.
            builder.Append($"        world_limit = {(primary.Area.WorldLimit ? "true" : "false")},\n");
            builder.Append($"        skybox = {LuaSkyboxValue(primary.Area)},\n");
            builder.Append($"        death_y = {Num(primary.DeathY)},\n");
            builder.Append($"        spawn_x = {primary.SpawnX},\n");
            builder.Append($"        spawn_y = {primary.SpawnY},\n");
            builder.Append($"        spawn_z = {primary.SpawnZ},\n");
            // the Lua side stores N64 angle units (0x10000 = 360 degrees)
            int yaw = LevelObjects.Sm64Angle(primary.SpawnYaw);
            builder.Append($"        spawn_yaw = {yaw},\n");
            builder.Append("        areas = {\n");
            foreach (AreaPlanEntry section in entry.Areas.OrderBy(area => area.AreaNumber))
            {
                string areaYaw = LevelObjects.Sm64Angle(section.SpawnYaw).ToString(CultureInfo.InvariantCulture);
                builder.Append($"            [{section.AreaNumber}] = {{ name = {LuaQuote(section.Area.Name)}, " +
                               $"world_limit = {(section.Area.WorldLimit ? "true" : "false")}, " +
                               $"skybox = {LuaSkyboxValue(section.Area)}, death_y = {Num(section.DeathY)}, " +
                               $"spawn_x = {section.SpawnX}, spawn_y = {section.SpawnY}, spawn_z = {section.SpawnZ}, " +
                               $"spawn_yaw = {areaYaw} }},\n");
            }

            builder.Append("        },\n");
            builder.Append("    },\n");
        }

        return builder.ToString().TrimEnd('\r', '\n');
    }

    public static string LuaQuote(string text)
    {
        var builder = new StringBuilder("\"");
        foreach (char c in text ?? string.Empty)
        {
            switch (c)
            {
                case '\\': builder.Append("\\\\"); break;
                case '"': builder.Append("\\\""); break;
                case '\r': builder.Append("\\r"); break;
                case '\n': builder.Append("\\n"); break;
                case '\t': builder.Append("\\t"); break;
                default: builder.Append(c); break;
            }
        }

        return builder.Append('"').ToString();
    }

    public static string Num(double value)
    {
        if (Math.Abs(value - Math.Round(value)) < 1e-6)
        {
            return ((long)Math.Round(value)).ToString(CultureInfo.InvariantCulture);
        }

        return value.ToString("0.####", CultureInfo.InvariantCulture);
    }

    /// <summary>Behaviors and spawner of the Lua-only objects (signs, coins, flames).</summary>
    private const string PanelCode = """
-- Allocate one custom dialog per sign. ids are allocated at runtime, so
-- signs are not limited to the free vanilla dialog ids.
local PANEL_DIALOG_IDS = {}
for i, p in ipairs(PANELS) do
    local id = smlua_text_utils_allocate_dialog()
    if id ~= nil and id >= 0 then
        smlua_text_utils_dialog_replace(id, 1, 4, 30, 190, p.text)
        PANEL_DIALOG_IDS[i] = id
    else
        print("[" .. MOD .. "] could not allocate a dialog for a sign")
    end
end

local function bhv_zone_panel_init(o)
    o.oFlags = OBJ_FLAG_UPDATE_GFX_POS_AND_ANGLE
    o.oInteractType = INTERACT_TEXT
    o.oInteractionSubtype = INT_SUBTYPE_NPC
    o.oIntangibleTimer = 0
    obj_set_hitbox_radius_and_height(o, 150, 100)
end

local function bhv_zone_panel_loop(o)
    -- NPC dialogue is started by the engine as ACT_WAITING_FOR_DIALOG.
    -- Switching to the automatic-dialog action lets us use IDs above 255,
    -- unlike the vanilla sign behavior (whose dialog id is one byte).
    o.oIntangibleTimer = 0
    local m = gMarioStates[0]
    if m == nil or m.usedObj ~= o or m.action ~= ACT_WAITING_FOR_DIALOG then
        return
    end
    local idx = o.oBehParams
    local id = PANEL_DIALOG_IDS[idx + 1]
    if id ~= nil then
        o.oInteractStatus = 0
        set_mario_action(m, ACT_READING_AUTOMATIC_DIALOG, id)
    end
end

-- OBJ_LIST_GENACTOR is one of the lists check_player_object_collision()
-- scans. A behavior in OBJ_LIST_DEFAULT is never collision-checked against
-- Mario, so its hitbox, oInteractType and oIntangibleTimer were all ignored.
id_bhvZonePanel = hook_behavior(nil, OBJ_LIST_GENACTOR, false,
    bhv_zone_panel_init, bhv_zone_panel_loop, MOD .. "_panel")

-- A real blue coin: always visible and worth five coins, unlike
-- bhvHiddenBlueCoin which only appears after a blue-coin switch.
local function bhv_zone_bluecoin_init(o)
    o.oFlags = OBJ_FLAG_UPDATE_GFX_POS_AND_ANGLE
    o.oInteractType = INTERACT_COIN
    o.oDamageOrCoinValue = 5
    o.oIntangibleTimer = 0
    obj_set_hitbox_radius_and_height(o, 90, 80)
end

local function bhv_zone_bluecoin_loop(o)
    o.oFaceAngleYaw = (o.oFaceAngleYaw + 0x500) % 65536
    o.oIntangibleTimer = 0
    -- The engine's INTERACT_COIN handler already ran (it increments numCoins,
    -- heals, checks the 100-coin star and networks the pickup); only remove
    -- the object here or the coin would be counted twice.
    if (o.oInteractStatus & INT_STATUS_INTERACTED) ~= 0 then
        o.oInteractStatus = 0
        play_sound(SOUND_GENERAL_COIN, o.header.gfx.pos)
        obj_mark_for_deletion(o)
    end
end

id_bhvZoneBlueCoin = hook_behavior(nil, OBJ_LIST_GENACTOR, false,
    bhv_zone_bluecoin_init, bhv_zone_bluecoin_loop, MOD .. "_bluecoin")

-- Minecraft torch flames: the vanilla flame model has eight animation frames
-- (red/orange and soul-blue). No hitbox and no interaction: it is only the
-- light at the top of the torch block.
local function bhv_zone_torch_init(o)
    o.oFlags = OBJ_FLAG_UPDATE_GFX_POS_AND_ANGLE
    o.oAnimState = math.random(0, 7)
    o.oIntangibleTimer = -1
end

local function bhv_zone_torch_loop(o)
    o.oAnimState = (o.oAnimState + 1) % 8
end

id_bhvZoneTorch = hook_behavior(nil, OBJ_LIST_DEFAULT, false,
    bhv_zone_torch_init, bhv_zone_torch_loop, MOD .. "_torch")

-- Stake: three ground pounds drive it into the earth and give one coin.
local function bhv_zone_stake_init(o)
    o.oFlags = OBJ_FLAG_UPDATE_GFX_POS_AND_ANGLE
    o.oIntangibleTimer = -1
    o.oAction = 0
end

local function bhv_zone_stake_loop(o)
    local m = gMarioStates[0]
    if m == nil or m.marioObj == nil then
        return
    end
    local pound = m.action == ACT_GROUND_POUND_LAND and m.prevAction ~= ACT_GROUND_POUND_LAND
    if not pound then
        return
    end
    if lateral_dist_between_objects(o, m.marioObj) > 90 then
        return
    end
    local hits = o.oAction + 1
    if hits > 3 then
        return
    end
    o.oAction = hits
    o.oPosY = o.oPosY - 20
    if hits == 3 then
        local coin = spawn_non_sync_object(id_bhvYellowCoin, E_MODEL_YELLOW_COIN,
            o.oPosX, o.oPosY + 90, o.oPosZ, nil)
        if coin ~= nil then
            coin.oVelY = 40
        end
    end
end

id_bhvZoneStake = hook_behavior(nil, OBJ_LIST_DEFAULT, false,
    bhv_zone_stake_init, bhv_zone_stake_loop, MOD .. "_stake")

-- Secret teleporter (the base-game style pad): standing still on it for half
-- a second drifts Mario to the partner pad of the same channel. Moving cancels
-- the countdown. Only complete pairs (two pads on one channel) reach the mod
-- (LevelObjects.SecretTeleports pairs the two pads of a zone automatically).
local SECRET_TP_RADIUS2 = 240 * 240
local SECRET_TP_WAIT = 30          -- 0.5 s at 60 fps
local SECRET_TP_FRAMES = 3        -- the drift is almost instant
local secret_warp = nil

local function bhv_zone_secret_tp_init(o)
    o.oFlags = OBJ_FLAG_UPDATE_GFX_POS_AND_ANGLE
    o.oIntangibleTimer = -1
    o.oAction = 0
end

local function bhv_zone_secret_tp_loop(o)
    local p = SECRETPADS[o.oBehParams & 0xFFFF]
    local m = gMarioStates[0]
    if p == nil or m == nil or secret_warp ~= nil then return end
    local dx = m.pos.x - p.x
    local dz = m.pos.z - p.z
    local speed2 = m.vel.x * m.vel.x + m.vel.z * m.vel.z
    if dx * dx + dz * dz > SECRET_TP_RADIUS2
            or math.abs(m.pos.y - p.y) > 200 or speed2 > 25 then
        o.oAction = 0
        return
    end
    o.oAction = o.oAction + 1
    if o.oAction < SECRET_TP_WAIT then return end
    o.oAction = 0
    secret_warp = {
        t = 0, sx = m.pos.x, sy = m.pos.y, sz = m.pos.z,
        tx = p.tx, ty = p.ty, tz = p.tz,
    }
    dlog(string.format("secret pad %d: warp (%.0f, %.0f, %.0f) -> (%.0f, %.0f, %.0f)",
        o.oBehParams & 0xFFFF, m.pos.x, m.pos.y, m.pos.z, p.tx, p.ty, p.tz))
end

id_bhvZoneSecretTp = hook_behavior(nil, OBJ_LIST_DEFAULT, false,
    bhv_zone_secret_tp_init, bhv_zone_secret_tp_loop, MOD .. "_secret_tp")

local function spawn_zone_extras(zi, ai)
    local spawned, pads = 0, 0
    for i, p in ipairs(PANELS) do
        if p.zi == zi and (p.ai or 1) == ai then
            local o = spawn_non_sync_object(id_bhvZonePanel, E_MODEL_WOODEN_SIGNPOST,
                p.x, p.y, p.z, nil)
            if o ~= nil then
                o.oBehParams = p.dialog - 1
                o.oFaceAngleYaw = p.yaw
            end
            spawned = spawned + 1
        end
    end
    for _, c in ipairs(BLUECOINS) do
        if c.zi == zi and (c.ai or 1) == ai then
            spawn_non_sync_object(id_bhvZoneBlueCoin, E_MODEL_BLUE_COIN,
                c.x, c.y, c.z, nil)
            spawned = spawned + 1
        end
    end
    for _, t in ipairs(TORCHES) do
        if t.zi == zi and (t.ai or 1) == ai then
            local o = spawn_non_sync_object(id_bhvZoneTorch, t.model,
                t.x, t.y, t.z, nil)
            if o ~= nil then
                obj_set_gfx_scale(o, t.scale, t.scale, t.scale)
            end
            spawned = spawned + 1
        end
    end
    for _, s in ipairs(STAKES) do
        if s.zi == zi and (s.ai or 1) == ai then
            spawn_non_sync_object(id_bhvZoneStake, E_MODEL_WOODEN_POST,
                s.x, s.y, s.z, nil)
            spawned = spawned + 1
        end
    end
    for i, p in ipairs(SECRETPADS) do
        if p.zi == zi and (p.ai or 1) == ai then
            -- the pad itself is invisible: the build already has its block
            local o = spawn_non_sync_object(id_bhvZoneSecretTp, E_MODEL_NONE,
                p.x, p.y + 20, p.z, nil)
            if o ~= nil then
                o.oBehParams = ((p.zi - 1) << 16) | i
            end
            pads = pads + 1
            if p.sparkles then
                spawn_non_sync_object(id_bhvSparkleSpawn, E_MODEL_SPARKLES,
                    p.x, p.y + 50, p.z, nil)
            end
        end
    end
    -- classic teleporters: the Paramètres tab of the object turns the sparkles on
    for _, t in ipairs(TELEPORTS) do
        if t.zi == zi and (t.ai or 1) == ai then
            spawn_non_sync_object(id_bhvSparkleSpawn, E_MODEL_SPARKLES,
                t.x, t.y + 50, t.z, nil)
        end
    end
    dlog(string.format("zone %d area %d extras: %d objects, %d secret pads",
        zi, ai, spawned + pads, pads))
end
""";

    /// <summary>
    /// Only used when the project's start zone is not the hub. Under option B
    /// the engine boots in the replaced castle grounds; this single warp keeps
    /// the editor's "start zone" setting for that case.
    /// </summary>
    private const string StartCode = """
-- The start zone chosen in the editor is not the hub. The engine always
-- boots in the hub (the castle grounds replacement), then this single warp
-- goes to the selected zone.
local start_waited = 0
local start_done = not network_is_server()
hook_event(HOOK_UPDATE, function()
    if start_done then return end
    local np = gNetworkPlayers[0]
    if np == nil or not np.currAreaSyncValid then return end
    if np.currLevelNum == START and np.currAreaIndex == START_AREA then
        start_done = true
        return
    end
    start_waited = start_waited + 1
    if start_waited < 30 then return end
    if start_waited == 30 or start_waited % 120 == 0 then
        dlog("start: warp to level " .. tostring(START) .. " area " .. tostring(START_AREA))
        warp_to_level(START, START_AREA, 1)
    end
end)
""";

    /// <summary>
    /// Mr. I's body is spawned as a child with the vanilla magic number 0x66
    /// (MODEL_MR_I_IRIS). When the moneybag keeps that slot, point the child
    /// at the iris model loaded in its free slot instead.
    /// </summary>
    private const string IrisAliasCode = """
-- The moneybag uses the vanilla 0x66 slot (MODEL_MR_I_IRIS) in this mod:
-- redirect Mr. I's iris child to the iris model loaded in its free slot.
local iris_fixing = false
hook_event(HOOK_OBJECT_SET_MODEL, function(obj, modelID, _modelExtendedId)
    if iris_fixing or obj == nil or modelID ~= 0x66 then return end
    if obj_has_behavior_id(obj, id_bhvMrIBody) == 0 then return end
    iris_fixing = true
    obj_set_model_extended(obj, E_MODEL_MR_I_IRIS)
    iris_fixing = false
end)

""";

    private const string Template = """
-- @TITLE@
-- Generated by MCintoSM64 (port of the SM64CoopDX Build Editor). Do not edit.
-- category: romhack
-- incompatible: romhack

local MOD = "@SLUG@"

-- Dev log (Project tab): print a lot to the mod console.
local DEV_LOG = @DEVLOG@
local function dlog(text)
    if DEV_LOG then
        print("[" .. MOD .. "] " .. text)
    end
end

local ZONES = {
@ZONES@
}

-- Signs and always-visible blue coins are local Lua objects: they need a
-- behavior, not a vanilla OBJECT() entry. Their coordinates are already in
-- level units. Each sign page is padded to four lines and the fourth newline
-- is the engine's page break; PANEL_DIALOG_IDS gets its ids at runtime.
local PANELS = {
@PANELS@
}

local BLUECOINS = {
@BLUECOINS@
}

local TORCHES = {
@TORCHES@
}

local STAKES = {
@STAKES@
}

-- Secret teleport pads: one row per pad, ch is the shared channel, tx/ty/tz
-- is the partner pad.
local SECRETPADS = {
@SECRETPADS@
}

-- Classic teleporters with particles on (Paramètres tab of the object).
local TELEPORTS = {
@TELEPORTS@
}

-- Where each boss star must appear: the vanilla boss code spawns the course
-- star at a fixed level position, so point that position at the boss marker.
-- Its star slot (and save flag) comes from the high byte of the boss
-- behaviour parameters written in the level script.
local BOSS_STARS = {
@BOSSSTARS@
}

-- The star positions are plain C fields: write them one by one, a dynamic
-- string index on a struct is not guaranteed to work.
local function apply_boss_star_positions(zi, ai)
    local sp = gLevelValues.starPositions
    for _, b in ipairs(BOSS_STARS) do
        if b.zi == zi and (b.ai or 1) == ai then
            local f = b.field
            if f == "KingBobombStarPos" then
                sp.KingBobombStarPos.x, sp.KingBobombStarPos.y, sp.KingBobombStarPos.z = b.x, b.y, b.z
            elseif f == "KingWhompStarPos" then
                sp.KingWhompStarPos.x, sp.KingWhompStarPos.y, sp.KingWhompStarPos.z = b.x, b.y, b.z
            elseif f == "BalconyBooStarPos" then
                sp.BalconyBooStarPos.x, sp.BalconyBooStarPos.y, sp.BalconyBooStarPos.z = b.x, b.y, b.z
            elseif f == "MrIStarPos" then
                sp.MrIStarPos.x, sp.MrIStarPos.y, sp.MrIStarPos.z = b.x, b.y, b.z
            elseif f == "BigBullyTrioStarPos" then
                sp.BigBullyTrioStarPos.x, sp.BigBullyTrioStarPos.y, sp.BigBullyTrioStarPos.z = b.x, b.y, b.z
            elseif f == "EyerockStarPos" then
                sp.EyerockStarPos.x, sp.EyerockStarPos.y, sp.EyerockStarPos.z = b.x, b.y, b.z
            elseif f == "ChillBullyStarPos" then
                sp.ChillBullyStarPos.x, sp.ChillBullyStarPos.y, sp.ChillBullyStarPos.z = b.x, b.y, b.z
            end
        end
    end
end

for _, z in ipairs(ZONES) do
    if z.course > 0 then
        smlua_text_utils_course_acts_replace(z.course, z.course_name,
            z.acts[1], z.acts[2], z.acts[3], z.acts[4], z.acts[5], z.acts[6])
    end
end

-- Option B: a zone that replaces a vanilla entry already has a level number
-- (LEVEL_BOB, LEVEL_CASTLE_GROUNDS, ...). Only a new level (the 16th zone and
-- later) needs level_register(), and it must run before the levels load.
local LEVELS = {}
for i, z in ipairs(ZONES) do
    if z.level_num ~= 0 then
        LEVELS[i] = z.level_num
    else
        LEVELS[i] = level_register(z.level, z.course, z.name,
            string.format("z%d", i - 1), 28000, 0x28, 0x28, 0x28)
    end
end

@PANEL_CODE@
@MODEL_FIX@
local LEVEL_TO_ZONE = {}
local LEVEL_COURSE = {}
for i, z in ipairs(ZONES) do
    local lvl = LEVELS[i]
    if lvl ~= nil and lvl ~= 0 then
        LEVEL_TO_ZONE[lvl] = i
        -- main courses only: bonus courses (19..24) have no coin score slot
        if z.course >= 1 and z.course <= @COURSE_SLOTS@ then
            LEVEL_COURSE[lvl] = z.course
        end
    end
end

-- Resolve a loaded level and engine area (1-based) to its zone, section
-- table and engine area number. Unknown areas fall back to the entry area.
local function zone_at(levelNum, areaIdx)
    local zi = LEVEL_TO_ZONE[levelNum]
    if zi == nil then return nil, nil, nil end
    local z = ZONES[zi]
    local ai = areaIdx or 1
    local area = z.areas and z.areas[ai] or nil
    if area == nil then
        ai = z.entry_area or 1
        area = z.areas and z.areas[ai] or z
    end
    return zi, area, ai
end

-- Engine water boxes are 2D: a lake box also covers the dry room or the lower
-- pool under its columns. For the columns where that happens, use the water
-- segment at the local player's height (dry room: no water; pool under lake:
-- the pool level; lake above: the lake level). Other callers keep the box.
local WATER_PROFILES = {
@WATERPROFILES@
}

if #WATER_PROFILES > 0 then
hook_event(HOOK_ON_FIND_WATER_LEVEL, function(x, z, _waterLevel)
    local np = gNetworkPlayers[0]
    if np == nil then return nil end
    local zi = LEVEL_TO_ZONE[np.currLevelNum]
    if zi == nil then return nil end
    local ai = np.currAreaIndex or 1
    local m = gMarioStates[0]
    if m == nil then return nil end
    -- A shell quarter step asks for the water up to ~16 units ahead of Mario
    -- (64 units/frame divided by 4). Keep the override while riding a shell.
    if math.abs(m.pos.x - x) > 64 or math.abs(m.pos.z - z) > 64 then return nil end
    local py = m.pos.y
    for _, w in ipairs(WATER_PROFILES) do
        if w.zi == zi and (w.ai or 1) == ai and x >= w.x1 and x < w.x2 and z >= w.z1 and z < w.z2 then
            local best = nil
            for _, s in ipairs(w.segs) do
                if py >= s.b - 10 and (best == nil or s.l > best) then
                    best = s.l
                end
            end
            if best == nil then
                return gLevelValues.floorLowerLimit
            end
            return best
        end
    end
    return nil
end)
end

-- Replaced courses keep the vanilla save slots (1..15), bonus zones keep the
-- secret course slots (19..24). A full save file can already hold the six star
-- bits of that course: every new star would load transparent. Clear those
-- flags once per save file.
local STAR_INIT_FLAG = 0x00200000
local STAR_BITS = 0x7F

local function clear_course_stars(file)
    for _, z in ipairs(ZONES) do
        if z.course > 0 then
            save_file_remove_star_flags(file, z.course - 1, STAR_BITS)
        end
    end
end

local stars_initialized = false
hook_event(HOOK_UPDATE, function()
    if stars_initialized then return end
    local np = gNetworkPlayers[0]
    if np == nil or not np.currAreaSyncValid then return end
    local file = get_current_save_file_num() - 1
    if file < 0 or file > 3 then return end
    stars_initialized = true
    if (save_file_get_flags() & STAR_INIT_FLAG) ~= 0 then return end
    clear_course_stars(file)
    save_file_set_flags(STAR_INIT_FLAG)
    save_file_do_save(file, true)
    djui_chat_message_create("[@SLUG@] course stars initialized once")
end)

-- The hub replaces the castle grounds: the engine already loads that level
-- at boot and after a game over, so no entry warp is needed for it.
local ENTRY = LEVELS[@HUB@]
local START = LEVELS[@START@]
local START_AREA = @START_AREA@
local ENTRY_AREA = ZONES[@HUB@] and ZONES[@HUB@].entry_area or 1
if ENTRY == nil or ENTRY == 0 then
    print("[@SLUG@] the hub did not load: the castle grounds entry is missing")
    ENTRY = LEVEL_CASTLE_GROUNDS
end
if START == nil or START == 0 then START = ENTRY end
gLevelValues.entryLevel = ENTRY
gLevelValues.exitCastleLevel = ENTRY
gLevelValues.exitCastleArea = ENTRY_AREA
gLevelValues.exitCastleWarpNode = 0x0A
gLevelValues.fixCollisionBugs = true
gServerSettings.stayInLevelAfterStar = STAR_STAY_IN_LEVEL

-- Death and Exit level return to the hub with the health left by the death
-- animation (often a single wedge): refill Mario's health on arrival.
hook_event(HOOK_ON_WARP, function(_warpType, levelNum, _areaIdx, _nodeId, _arg)
    if levelNum ~= ENTRY then return end
    local m = gMarioStates[0]
    if m == nil then return end
    m.health = 0x880
    m.healCounter = 0
    m.hurtCounter = 0
end)

-- Bonus zones replace courses 20..22 (COTMC, TOTWC, VCUTM): the engine
-- gives Mario a Metal/Wing/Vanish Cap at spawn from the course number alone.
-- Remove that starting cap once per level load so a bonus zone starts as
-- normal Mario; a cap picked up later in the zone still works.
local BONUS_CAP_FLAGS = {
    [20] = MARIO_METAL_CAP,
    [21] = MARIO_WING_CAP,
    [22] = MARIO_VANISH_CAP,
}
local cleared_bonus_key = ""
local spawned_key = ""

hook_event(HOOK_ON_LEVEL_INIT, function(_type, levelNum, _areaIdx, nodeId, arg)
    if levelNum == 0 and gNetworkPlayers[0] ~= nil then
        levelNum = gNetworkPlayers[0].currLevelNum
    end
    -- a freshly loaded area recreates all objects: allow the extras to spawn
    spawned_key = ""
    cleared_bonus_key = ""
    -- Vanilla chill bullies (small and boss) die below ChillBullyDeathPosY
    -- (1030 units, Snowman's Land height), which kills them at spawn in a
    -- low zone. Use a limit just above this section's death plane instead, so
    -- a boss pushed off the level still dies and drops its star. This runs
    -- in HOOK_ON_LEVEL_INIT, before the first object update of the level.
    local ai = (_areaIdx ~= nil and _areaIdx > 0) and _areaIdx
        or (gNetworkPlayers[0] ~= nil and gNetworkPlayers[0].currAreaIndex) or 1
    local zi, area = zone_at(levelNum, ai)
    if zi ~= nil and area ~= nil then
        gBehaviorValues.ChillBullyDeathPosY = area.death_y + 100
    end
    dlog(string.format("level init: level %s, area sync %s, node %s, arg %s",
        tostring(levelNum),
        tostring(gNetworkPlayers[0] ~= nil and gNetworkPlayers[0].currAreaSyncValid),
        tostring(nodeId), tostring(arg)))
end)

hook_event(HOOK_MARIO_UPDATE, function(_m)
    local np = gNetworkPlayers[0]
    if np == nil or not np.currAreaSyncValid then return end
    local zi = LEVEL_TO_ZONE[np.currLevelNum]
    if zi == nil then return end
    local key = tostring(zi) .. ":" .. tostring(np.currAreaIndex or 1)
    if cleared_bonus_key == key then return end
    local flag = BONUS_CAP_FLAGS[ZONES[zi].course]
    if flag == nil then
        cleared_bonus_key = key
        return
    end
    local m = gMarioStates[0]
    if m == nil then return end
    cleared_bonus_key = key
    if (m.flags & flag) ~= 0 then
        m.flags = m.flags & ~(flag | MARIO_CAP_ON_HEAD)
        m.capTimer = 0
        stop_cap_music()
    end
end)

@START_CODE@

-- Option B: the 0xF1 death and 0xF0 star-exit nodes of every level script
-- point to the hub (the castle grounds replacement), so the engine handles
-- death, Exit level, Exit to Castle and game over by itself. No
-- HOOK_BEFORE_WARP and no previous-level state are needed here.

-- Skybox, bounds and extras follow the loaded (level, area) section.
local applied_key = nil
hook_event(HOOK_UPDATE, function()
    local np = gNetworkPlayers[0]
    if np == nil or not np.currAreaSyncValid then return end
    local zi, area, ai = zone_at(np.currLevelNum, np.currAreaIndex or 1)
    if zi ~= nil and area ~= nil then
        local key = tostring(np.currLevelNum) .. ":" .. tostring(ai)
        if key ~= applied_key then
            applied_key = key
            gServerSettings.bouncyLevelBounds = area.world_limit
                and BOUNCY_LEVEL_BOUNDS_ON or BOUNCY_LEVEL_BOUNDS_OFF
        end
        set_override_skybox(area.skybox)
        apply_boss_star_positions(zi, ai)
        -- Fallback when the level init hook could not resolve the zone.
        gBehaviorValues.ChillBullyDeathPosY = area.death_y + 100
        if spawned_key ~= key then
            spawned_key = key
            dlog(string.format("zone %d area %d loaded (level %d)", zi, ai, np.currLevelNum))
            spawn_zone_extras(zi, ai)
        end
    end
end)

-- Pause-menu coin score follows the HUD counter (never lowers a high score).
local last_sync_course = -1
local last_sync_coins = -1
hook_event(HOOK_UPDATE, function()
    local np = gNetworkPlayers[0]
    local course = np and LEVEL_COURSE[np.currLevelNum]
    if course == nil then
        last_sync_course = -1
        last_sync_coins = -1
        return
    end
    local coins = gHudDisplay.coins
    if course == last_sync_course and coins == last_sync_coins then return end
    last_sync_course = course
    last_sync_coins = coins
    local file = get_current_save_file_num() - 1
    if file < 0 then return end
    if coins > save_file_get_course_coin_score(file, course - 1) then
        save_file_set_course_coin_score(file, course - 1, coins)
        set_save_file_modified(true)
    end
end)

-- Teleporters: proximity trigger, destination stored in the high byte pair.
local TP_RADIUS = @RADIUS@
local TP_HEIGHT = @HEIGHT@
local TP_RADIUS2 = TP_RADIUS * TP_RADIUS
-- a pipe matches the vanilla pipe mouth: the engine hitbox is 50 units plus
-- Mario's radius, and the opening is 102 units wide
local PIPE_RADIUS2 = 90 * 90
local warp_cooldown = 0

-- Enter a zone. One warp with act 1, the entry every level script provides
-- (WARP_NODE 0x0A). No act-0 attempt: a level that starts in act 0 without a
-- star-select screen would leave Mario in a level that never really begins.
-- A refused warp keeps Mario where he stands, so he is never stranded.
local function enter_zone(target, area)
    if target == nil or target == 0 then return false end
    return warp_to_level(target, area or 1, 1) == true
end

local function bhv_zone_warp_init(o)
    o.oFlags = OBJ_FLAG_UPDATE_GFX_POS_AND_ANGLE
    o.oIntangibleTimer = -1
end

local function bhv_zone_warp_loop(o)
    if warp_cooldown > 0 then return end
    -- a pipe is a mouth trigger: 90 units radius, from 40 units under the base
    -- to the top of the pipe. The low beh-params bit marks it (see the warp
    -- OBJECT lines of the level script).
    local pipe = (o.oBehParams & 1) == 1
    local zi = (o.oBehParams >> 16) & 0xFFFF
    local targetArea = ((o.oBehParams >> 1) & 0x3F) + 1
    local target = LEVELS[zi + 1]
    if target == nil or target == 0 then return end
    local m = gMarioStates[0]
    if m == nil then return end
    local dx = m.pos.x - o.oPosX
    local dz = m.pos.z - o.oPosZ
    local radius2 = pipe and PIPE_RADIUS2 or TP_RADIUS2
    -- a pipe is open on top with the vanilla collision: falling in reaches the
    -- trigger, so its window runs from 40 units under the base to its top
    local inRange
    if pipe then
        inRange = dx * dx + dz * dz < radius2
            and m.pos.y > o.oPosY - 40 and m.pos.y < o.oPosY + 420
    else
        inRange = dx * dx + dz * dz < radius2
            and math.abs(m.pos.y - o.oPosY) < TP_HEIGHT
    end
    if inRange then
        -- a refused warp is retried after a short pause, never every frame
        local ok = enter_zone(target, targetArea)
        dlog(string.format("teleporter%s zone %d area %d -> level %d: warp %s, mario (%.0f, %.0f, %.0f)",
            pipe and " (pipe)" or "", zi + 1, targetArea, target, tostring(ok), m.pos.x, m.pos.y, m.pos.z))
        warp_cooldown = ok and 90 or 30
    end
end

id_bhvZoneWarp = hook_behavior(nil, OBJ_LIST_DEFAULT, false,
    bhv_zone_warp_init, bhv_zone_warp_loop, MOD .. "_zone_warp")

local debug_frames = 0
hook_event(HOOK_UPDATE, function()
    if DEV_LOG then
        debug_frames = debug_frames + 1
        if debug_frames % 120 == 0 then
            local m = gMarioStates[0]
            local np = gNetworkPlayers[0]
            dlog(string.format("frame %d: level %s sync %s action %s pos (%.0f, %.0f, %.0f) cooldown %d secret %s",
                debug_frames, tostring(np and np.currLevelNum),
                tostring(np and np.currAreaSyncValid),
                tostring(m and m.action),
                m and m.pos.x or 0, m and m.pos.y or 0, m and m.pos.z or 0,
                warp_cooldown, secret_warp ~= nil and "warp" or "idle"))
        end
    end
    if warp_cooldown > 0 then
        warp_cooldown = warp_cooldown - 1
    end
    if secret_warp ~= nil then
        local m = gMarioStates[0]
        if m == nil then
            secret_warp = nil
            return
        end
        local w = secret_warp
        w.t = w.t + 1
        local k = math.min(1, w.t / SECRET_TP_FRAMES)
        m.pos.x = w.sx + (w.tx - w.sx) * k
        m.pos.y = w.sy + (w.ty - w.sy) * k
        m.pos.z = w.sz + (w.tz - w.sz) * k
        m.vel.x = 0
        m.vel.y = 0
        m.vel.z = 0
        if m.marioObj ~= nil then
            m.marioObj.header.gfx.pos.x = m.pos.x
            m.marioObj.header.gfx.pos.y = m.pos.y
            m.marioObj.header.gfx.pos.z = m.pos.z
        end
        if k >= 1 then
            secret_warp = nil
            warp_cooldown = 90
        end
    end
end)

-- Chat command: /@SLUG@-warp <zone> [section]
local function zone_index_from_name(text)
    text = string.lower(text or "")
    for i, z in ipairs(ZONES) do
        if z.name == text then return i end
    end
    return nil
end

local function area_number_from_name(zi, text)
    local z = ZONES[zi]
    if z == nil or z.areas == nil then return nil end
    local wanted = string.lower(text or "")
    local first = nil
    for ai, area in pairs(z.areas) do
        if first == nil then first = ai end
        if string.lower(area.name or "") == wanted then return ai end
    end
    if wanted == "" then return z.entry_area or first or 1 end
    return nil
end

hook_chat_command(MOD .. "-warp", "<zone> [section] warp to one of this mod's zones", function(msg)
    local zoneName, areaName = string.match(msg or "", "^%s*(%S+)%s*(.-)%s*$")
    zoneName = string.lower(zoneName or "")
    areaName = string.match(areaName or "", "^%s*(.-)%s*$") or ""
    if zoneName == "" then
        local names = {}
        for i, z in ipairs(ZONES) do names[i] = z.name end
        djui_chat_message_create("[" .. MOD .. "] zones: " .. table.concat(names, ", "))
        djui_chat_message_create("[" .. MOD .. "] usage: /" .. MOD .. "-warp <zone> [section]")
        return true
    end
    local index = zone_index_from_name(zoneName)
    if index == nil then
        djui_chat_message_create("[" .. MOD .. "] unknown zone: " .. zoneName)
        return true
    end
    local areaNumber = area_number_from_name(index, areaName)
    if areaNumber == nil then
        djui_chat_message_create("[" .. MOD .. "] unknown section: " .. areaName)
        return true
    end
    local level = LEVELS[index]
    if level == nil or level == 0 then
        djui_chat_message_create("[" .. MOD .. "] zone " .. zoneName .. " is not loaded")
        return true
    end
    if not enter_zone(level, areaNumber) then
        djui_chat_message_create("[" .. MOD .. "] could not warp to " .. zoneName)
        return true
    end
    warp_cooldown = 90
    local target = areaName ~= "" and (zoneName .. " / " .. areaName) or zoneName
    djui_chat_message_create("[" .. MOD .. "] warping to " .. target)
    return true
end)

hook_chat_command(MOD .. "-resetstars", "reset this mod's course star flags", function()
    local file = get_current_save_file_num() - 1
    if file < 0 or file > 3 then
        djui_chat_message_create("[" .. MOD .. "] no save file selected")
        return true
    end
    clear_course_stars(file)
    save_file_set_flags(STAR_INIT_FLAG)
    save_file_do_save(file, true)
    djui_chat_message_create("[" .. MOD .. "] course star flags reset")
    return true
end)

pcall(function() gServerSettings.skipIntro = 1 end)
""";
}
