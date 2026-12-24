using System.Text;
using System.Text.Json;
using MCintoSM64.Core.Export;
using MCintoSM64.Core.Mesh;
using MCintoSM64.Core.Structures;

namespace MCintoSM64.Core.Models;

/// <summary>One imported block type -> supported block + shape + collision surface.</summary>
public sealed class Mapping
{
    public string Target { get; set; } = "stone";

    /// <summary>auto | cube | path | slab_bottom | slab_top | stairs | stairslope | slope | torch | wall_torch | cross.</summary>
    public string Shape { get; set; } = "auto";

    /// <summary>Empty = automatic surface, otherwise a SURFACE_* name.</summary>
    public string Surface { get; set; } = "";
}

public sealed class PlacedObject
{
    public string Kind { get; set; } = "coin";

    public double X { get; set; }

    public double Y { get; set; }

    public double Z { get; set; }

    /// <summary>Legacy 0.1 A/B pair id.</summary>
    public int Pair { get; set; }

    public int Side { get; set; }

    /// <summary>Yaw in degrees (0 = +Z).</summary>
    public int Facing { get; set; }

    /// <summary>Teleporter destination zone index, -1 = unset.</summary>
    public int Target { get; set; } = -1;

    /// <summary>Teleporter destination section index in the target zone (0 = first section).</summary>
    public int TargetArea { get; set; }

    /// <summary>Secret teleporter channel: exactly two pads of a zone share one.</summary>
    public string Channel { get; set; } = "";

    /// <summary>Sparkles on a teleporter (classic or secret), set in its Paramètres tab.</summary>
    public bool Particles { get; set; }

    /// <summary>The yellow coin added with a secret trigger; it moves and goes with it.</summary>
    public bool AutoCoin { get; set; }

    /// <summary>Placed by a schematic marker; a new import replaces it (saved as <c>marker</c>).</summary>
    public bool FromMarker { get; set; }

    public List<string> Pages { get; set; } = new();

    public PlacedObject Clone() => new()
    {
        Kind = Kind, X = X, Y = Y, Z = Z, Pair = Pair, Side = Side,
        Facing = Facing, Target = Target, TargetArea = TargetArea, Channel = Channel,
        Particles = Particles, AutoCoin = AutoCoin, FromMarker = FromMarker,
        Pages = new List<string>(Pages),
    };
}

/// <summary>
/// "Level" (a course), "Hub" (the entry zone with secret stars) or "Bonus"
/// (a secret course such as the switch palaces, whose stars count as castle
/// secret stars).
/// </summary>
public static class ZoneKind
{
    public const string Level = "level";
    public const string Hub = "hub";
    public const string Bonus = "bonus";

    public static string Normalize(string kind) => kind switch
    {
        Hub => Hub,
        Bonus => Bonus,
        _ => Level,
    };
}

/// <summary>
/// The structure, mapping and objects of one section. Implemented by both
/// <see cref="ZoneArea"/> (an explicit section) and <see cref="Zone"/> (its
/// active section), so the compiler and the object helpers accept either.
/// </summary>
public interface IZoneData
{
    string DisplayName { get; }

    Structure? Structure { get; }

    (int X, int Y, int Z) Size { get; }

    Dictionary<string, Mapping> Mapping { get; }

    List<PlacedObject> Objects { get; }

    bool HasStructure { get; }
}

/// <summary>
/// One section of a level: structure + placement + block mapping + objects.
/// In the exported mod each section becomes one SM64 area of the parent level.
/// </summary>
public sealed class ZoneArea : IZoneData
{
    private Structure? _structure;
    private bool _parsed;

    public string Name { get; set; } = "Section 1";

    public string StructureName { get; set; } = "";

    public string StructureExt { get; set; } = "";

    public byte[] StructureBytes { get; set; } = Array.Empty<byte>();

    public (int X, int Y, int Z) Size { get; set; }

    public Dictionary<string, Mapping> Mapping { get; set; } = new(StringComparer.Ordinal);

    public List<PlacedObject> Objects { get; set; } = new();

    public bool WorldLimit { get; set; } = true;

    public int Skybox { get; set; } = Zone.SkyboxDefault;

    public string SkyboxName { get; set; } = "";

    public byte[] SkyboxBytes { get; set; } = Array.Empty<byte>();

    /// <summary>Colours multiplied into grey leaves, grass, grass_block and water textures.</summary>
    public Blocks.BlockTints Tints { get; set; } = Blocks.BlockTints.Default;

    /// <summary>The parent level that owns this section (not saved in the project).</summary>
    public Zone? Owner { get; internal set; }

    /// <summary>Session identity of the imported structure (mesh cache key).</summary>
    public string StructureToken { get; private set; } = Guid.NewGuid().ToString("N");

    public string DisplayName => Owner is null ? Name : $"{Owner.Name}/{Name}";

    public bool HasStructure => StructureBytes.Length > 0 || _structure is not null;

    /// <summary>The parsed structure, decoded from the embedded bytes on first use.</summary>
    public Structure? Structure
    {
        get
        {
            if (!_parsed && StructureBytes.Length > 0)
            {
                _parsed = true;
                _structure = StructureReader.ReadBytes(
                    StructureBytes,
                    string.IsNullOrEmpty(StructureExt) ? ".schem" : StructureExt,
                    StructureName);
            }

            return _structure;
        }
    }

    public void AttachStructure(Structure structure, byte[] data, string name, Project? project = null)
    {
        StructureToken = Guid.NewGuid().ToString("N");
        StructureName = name;
        StructureExt = Path.GetExtension(name).ToLowerInvariant();
        StructureBytes = data;
        Size = structure.Size;
        _structure = structure;
        _parsed = true;
        Mapping = new Dictionary<string, Mapping>(StringComparer.Ordinal);
        AutoMap(structure);
        ImportMarkers(structure, project);
    }

    /// <summary>
    /// Replace the structure grid in place (rotation or mirror) without
    /// touching the block mapping or the section objects.
    /// </summary>
    public void ReplaceStructure(Structure structure, byte[] data)
    {
        StructureToken = Guid.NewGuid().ToString("N");
        StructureBytes = data;
        Size = structure.Size;
        StructureName = string.IsNullOrWhiteSpace(StructureName)
            ? "structure.schem"
            : Path.ChangeExtension(Path.GetFileName(StructureName), ".schem");
        StructureExt = ".schem";
        _structure = structure;
        _parsed = true;
    }

    /// <summary>Snapshot of the embedded structure for the undo history.</summary>
    public StructureSnapshot CaptureStructure()
    {
        byte[] bytes = StructureBytes;
        string name = StructureName;
        string ext = StructureExt;
        if (bytes.Length == 0 && _structure is not null)
        {
            bytes = StructureWriter.WriteSchem(_structure);
            name = string.IsNullOrWhiteSpace(name)
                ? "structure.schem"
                : Path.ChangeExtension(Path.GetFileName(name), ".schem");
            ext = ".schem";
        }

        return new StructureSnapshot(bytes, name, ext, Size);
    }

    /// <summary>Restore a structure snapshot from the undo history.</summary>
    public void RestoreStructure(StructureSnapshot snapshot)
    {
        StructureBytes = snapshot.Bytes;
        StructureName = snapshot.Name;
        StructureExt = snapshot.Ext;
        Size = snapshot.Size;
        _structure = null;
        _parsed = false;
        StructureToken = Guid.NewGuid().ToString("N");
    }

    /// <summary>
    /// Adds one object per sm64 marker of the structure at the marker's own
    /// coordinates. An enemy, boss or snowman marker is dropped to the highest floor
    /// at or below its Y, so it does not float above the ground. Objects of
    /// an earlier import are replaced; the other objects of the section stay.
    /// A secret brings its yellow coin, like the editor's placement; a warp
    /// marker takes the same default destination as a placed one when the
    /// owning project has another zone.
    /// </summary>
    private void ImportMarkers(Structure structure, Project? project)
    {
        Objects.RemoveAll(o => o.FromMarker);
        foreach (StructureMarker marker in structure.Markers)
        {
            double y = marker.Y;
            if (ProjectNames.DropsToFloor(marker.Kind))
            {
                y = Terrain.FloorAtOrBelow(structure, marker.X, marker.Z, marker.Y) ?? marker.Y;
            }

            if (marker.Kind == ProjectNames.SecretKind)
            {
                Objects.Add(new PlacedObject
                {
                    Kind = "coin", X = marker.X, Y = y, Z = marker.Z,
                    AutoCoin = true, FromMarker = true,
                });
            }

            var placed = new PlacedObject
            {
                Kind = marker.Kind, X = marker.X, Y = y, Z = marker.Z,
                FromMarker = true,
            };
            if (Owner is not null)
            {
                project?.ApplyObjectDefaults(placed, Owner);
            }

            Objects.Add(placed);
        }
    }

    public void LoadStructure(string path)
    {
        Structure structure = StructureReader.Read(path);
        AttachStructure(structure, File.ReadAllBytes(path), Path.GetFileName(path));
    }

    /// <summary>Link every imported state to the closest supported block.</summary>
    public void AutoMap(Structure structure)
    {
        foreach (BlockState state in structure.Palette)
        {
            string shortName = state.Short;
            if (Mapping.ContainsKey(shortName))
            {
                continue;
            }

            string target = Blocks.BlockCatalog.GuessTarget(state.Name);
            string shape = "auto";
            Blocks.BlockDef? definition = Blocks.BlockCatalog.Get(target);
            if (definition is not null)
            {
                string defaultShape = definition.DefaultShape;
                if (defaultShape != "cube")
                {
                    shape = defaultShape;
                }
            }

            Mapping[shortName] = new Mapping { Target = target, Shape = shape };
        }
    }

    /// <summary>Keep only the last spawn, red-star spot and secret spot.</summary>
    public void NormalizeMarkers()
    {
        foreach (string kind in new[] { "spawn", ProjectNames.RedstarSpotKind, ProjectNames.SecretSpotKind })
        {
            List<int> found = Objects
                .Select((obj, index) => (obj, index))
                .Where(t => t.obj.Kind == kind)
                .Select(t => t.index)
                .ToList();
            for (int i = found.Count - 2; i >= 0; i--)
            {
                Objects.RemoveAt(found[i]);
            }
        }
    }

    public IReadOnlyList<(string Short, string Name, int Count)> BlockStats()
    {
        Structure? structure = Structure;
        if (structure is null)
        {
            return Array.Empty<(string, string, int)>();
        }

        return structure.Counts()
            .Select(kv => (Short: kv.Key.Split(':').Last(), Name: kv.Key, Count: kv.Value))
            .ToList();
    }

    public ZoneArea CloneMetadata()
    {
        var clone = new ZoneArea
        {
            Name = Name,
            StructureName = StructureName,
            StructureExt = StructureExt,
            StructureBytes = StructureBytes,
            Size = Size,
            Mapping = Mapping.ToDictionary(kv => kv.Key, kv => new Mapping
            {
                Target = kv.Value.Target, Shape = kv.Value.Shape, Surface = kv.Value.Surface,
            }, StringComparer.Ordinal),
            Objects = Objects.Select(o => o.Clone()).ToList(),
            WorldLimit = WorldLimit,
            Skybox = Skybox,
            SkyboxName = SkyboxName,
            SkyboxBytes = SkyboxBytes,
            Tints = Tints,
            _structure = Structure,
            _parsed = true,
        };
        return clone;
    }
}

/// <summary>
/// One level (zone) of the project: a course slot (Hub, Level or Bonus)
/// holding one or more sections. Every section becomes one SM64 area of the
/// same level; the six course stars and the star names belong to the level.
/// The properties that describe the structure, mapping and objects forward to
/// the active section, so single-section projects keep the old behaviour.
/// </summary>
public sealed class Zone : IZoneData
{
    /// <summary>SM64 supports 16 areas; the engine uses 1..15 (MAX_AREAS = 16).</summary>
    public const int MaxAreas = 15;

    public const int SkyboxDefault = -1;
    public const int SkyboxCustom = -2;
    public const int SkyboxNone = -3;

    public string Name { get; set; } = "zone_1";

    public string Kind { get; set; } = ZoneKind.Level;

    /// <summary>Sections of the level, in engine area order (first = area 1).</summary>
    public List<ZoneArea> Areas { get; set; } = new();

    /// <summary>Index of the section shown in the editor.</summary>
    public int ActiveArea { get; set; }

    /// <summary>Section entered when a warp does not name one (engine area EntryArea + 1).</summary>
    public int EntryArea { get; set; }

    /// <summary>Name of each of the six pause-menu star slots, empty = default.</summary>
    public List<string> StarNames { get; set; } = new();

    /// <summary>
    /// Star source keys in the wanted order: <c>o&lt;index&gt;</c> for an object,
    /// <c>-1</c> for the automatic red-coin star, <c>-2</c> for the automatic
    /// five-secret star. A key of a section other than the first starts with
    /// <c>a&lt;section&gt;:</c>; empty = natural order.
    /// </summary>
    public List<string> StarOrder { get; set; } = new();

    public Zone()
    {
        Areas.Add(new ZoneArea { Name = "Section 1", Owner = this });
    }

    public ZoneArea CurrentArea
    {
        get
        {
            if (Areas.Count == 0)
            {
                Areas.Add(new ZoneArea { Name = "Section 1", Owner = this });
            }

            ActiveArea = Math.Clamp(ActiveArea, 0, Areas.Count - 1);
            return Areas[ActiveArea];
        }
    }

    public string DisplayName => Name;

    public bool IsHub => Kind == ZoneKind.Hub;

    public bool IsBonus => Kind == ZoneKind.Bonus;

    /// <summary>True when the active section has a structure.</summary>
    public bool HasStructure => CurrentArea.HasStructure;

    /// <summary>True when at least one section of the level has a structure.</summary>
    public bool HasAnyStructure => Areas.Any(area => area.HasStructure);

    /// <summary>Number of sections that take part in the export (with a structure).</summary>
    public int FilledAreaCount => Areas.Count(area => area.HasStructure);

    public string StructureName { get => CurrentArea.StructureName; set => CurrentArea.StructureName = value; }

    public string StructureExt { get => CurrentArea.StructureExt; set => CurrentArea.StructureExt = value; }

    public byte[] StructureBytes { get => CurrentArea.StructureBytes; set => CurrentArea.StructureBytes = value; }

    public (int X, int Y, int Z) Size { get => CurrentArea.Size; set => CurrentArea.Size = value; }

    public Dictionary<string, Mapping> Mapping { get => CurrentArea.Mapping; set => CurrentArea.Mapping = value; }

    public List<PlacedObject> Objects { get => CurrentArea.Objects; set => CurrentArea.Objects = value; }

    public bool WorldLimit { get => CurrentArea.WorldLimit; set => CurrentArea.WorldLimit = value; }

    public int Skybox { get => CurrentArea.Skybox; set => CurrentArea.Skybox = value; }

    public string SkyboxName { get => CurrentArea.SkyboxName; set => CurrentArea.SkyboxName = value; }

    public byte[] SkyboxBytes { get => CurrentArea.SkyboxBytes; set => CurrentArea.SkyboxBytes = value; }

    public Blocks.BlockTints Tints { get => CurrentArea.Tints; set => CurrentArea.Tints = value; }

    public string StructureToken => CurrentArea.StructureToken;

    public Structure? Structure => CurrentArea.Structure;

    /// <summary>Adds an empty section at the end and makes it active.</summary>
    public ZoneArea AddArea(string name = "")
    {
        string candidate = string.IsNullOrWhiteSpace(name) ? $"Section {Areas.Count + 1}" : name;
        string unique = ProjectNames.UniqueZoneName(
            candidate, Areas.Select(area => area.Name).ToHashSet(StringComparer.Ordinal));
        var area = new ZoneArea { Name = unique, Owner = this };
        Areas.Add(area);
        ActiveArea = Areas.Count - 1;
        return area;
    }

    /// <summary>Removes a section when at least two remain; returns the removed section or null.</summary>
    /// <summary>Splits a star order key into its section index and base key.</summary>
    internal static (int Section, string Key) SplitStarOrderKey(string key)
    {
        if (key.Length > 2 && key[0] == 'a')
        {
            int colon = key.IndexOf(':');
            if (colon > 1 && int.TryParse(key.Substring(1, colon - 1), out int section))
            {
                return (section, key[(colon + 1)..]);
            }
        }

        return (0, key);
    }

    internal static string JoinStarOrderKey(int section, string key) =>
        section == 0 ? key : $"a{section}:{key}";

    internal static void SwapStarOrderSections(List<string> order, int first, int second)
    {
        for (int i = 0; i < order.Count; i++)
        {
            (int section, string key) = SplitStarOrderKey(order[i]);
            if (section == first)
            {
                section = second;
            }
            else if (section == second)
            {
                section = first;
            }

            order[i] = JoinStarOrderKey(section, key);
        }
    }

    public ZoneArea? RemoveArea(int index)
    {
        if (index < 0 || index >= Areas.Count || Areas.Count <= 1)
        {
            return null;
        }

        ZoneArea removed = Areas[index];
        Areas.RemoveAt(index);
        var order = new List<string>();
        foreach (string key in StarOrder)
        {
            (int section, string rest) = SplitStarOrderKey(key);
            if (section == index)
            {
                continue;
            }

            if (section > index)
            {
                section--;
            }

            order.Add(JoinStarOrderKey(section, rest));
        }

        StarOrder = order;
        if (EntryArea == index)
        {
            EntryArea = 0;
        }
        else if (EntryArea > index)
        {
            EntryArea--;
        }

        if (ActiveArea == index)
        {
            ActiveArea = Math.Min(index, Areas.Count - 1);
        }
        else if (ActiveArea > index)
        {
            ActiveArea--;
        }

        EntryArea = Math.Clamp(EntryArea, 0, Areas.Count - 1);
        ActiveArea = Math.Clamp(ActiveArea, 0, Areas.Count - 1);
        return removed;
    }

    public void DedupeAreaNames()
    {
        var taken = new HashSet<string>(StringComparer.Ordinal);
        foreach (ZoneArea area in Areas)
        {
            string unique = ProjectNames.UniqueZoneName(area.Name, taken);
            area.Name = unique;
            area.Owner = this;
            taken.Add(unique);
        }
    }

    public void AttachStructure(Structure structure, byte[] data, string name, Project? project = null)
    {
        CurrentArea.AttachStructure(structure, data, name, project);
        if (Name == "zone")
        {
            Name = ProjectNames.SanitizeZoneName(Path.GetFileNameWithoutExtension(name));
        }
    }

    public void ReplaceStructure(Structure structure, byte[] data) => CurrentArea.ReplaceStructure(structure, data);

    public StructureSnapshot CaptureStructure() => CurrentArea.CaptureStructure();

    public void RestoreStructure(StructureSnapshot snapshot) => CurrentArea.RestoreStructure(snapshot);

    public void LoadStructure(string path) => CurrentArea.LoadStructure(path);

    public void NormalizeMarkers() => CurrentArea.NormalizeMarkers();

    public IReadOnlyList<(string Short, string Name, int Count)> BlockStats() => CurrentArea.BlockStats();

    public Zone CloneMetadata()
    {
        var clone = new Zone
        {
            Name = Name,
            Kind = Kind,
            ActiveArea = ActiveArea,
            EntryArea = EntryArea,
            StarNames = new List<string>(StarNames),
            StarOrder = new List<string>(StarOrder),
            Areas = new List<ZoneArea>(),
        };
        clone.Areas.Clear();
        foreach (ZoneArea area in Areas)
        {
            ZoneArea copy = area.CloneMetadata();
            copy.Owner = clone;
            clone.Areas.Add(copy);
        }

        return clone;
    }
}

/// <summary>
/// The editor project. The on-disk format is the Python 0.2 file
/// (<c>.sm64proj</c>, version 7) and stays byte-for-byte readable there.
/// </summary>
public sealed class Project
{
    public const int Version = 8;
    public const string Extension = ".sm64proj";
    public const int ScaleMin = 60;
    public const int ScaleMax = 1500;

    /// <summary>Scale of a new project; existing projects keep their value.</summary>
    public const int ScaleDefault = 150;

    public string Name { get; set; } = "My Build";

    public string Uid { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>SM64 units per block, 60..1500.</summary>
    public int Scale { get; set; } = ScaleDefault;

    public bool Alpha { get; set; }

    public bool Collision { get; set; } = true;

    public bool Optimize { get; set; } = true;

    public bool Cull { get; set; } = true;

    public bool Textures { get; set; }

    public string Surface { get; set; } = "SURFACE_DEFAULT";

    public bool TpMarker { get; set; } = true;

    /// <summary>Print a lot of debug lines in the mod console.</summary>
    public bool DevLog { get; set; }

    public string AssetsDir { get; set; } = "";

    public List<Zone> Zones { get; set; } = new();

    public int ActiveZone { get; set; }

    public int StartZone { get; set; } = -1;

    public Project()
    {
        Zones.Add(new Zone { Name = "zone_1", Kind = ZoneKind.Hub });
    }

    public static Project CreateEmpty() => new();

    /// <summary>The active zone (<c>project.zone</c> in the Python app).</summary>
    public Zone CurrentZone
    {
        get
        {
            if (Zones.Count == 0)
            {
                Zones.Add(new Zone { Name = "zone_1", Kind = ZoneKind.Hub });
            }

            ActiveZone = Math.Clamp(ActiveZone, 0, Zones.Count - 1);
            return Zones[ActiveZone];
        }
    }

    public Structure? Structure => CurrentZone.Structure;

    public (int X, int Y, int Z) Size => CurrentZone.Size;

    public Dictionary<string, Mapping> Mapping => CurrentZone.Mapping;

    public List<PlacedObject> Objects => CurrentZone.Objects;

    public void DedupeZoneNames()
    {
        var taken = new HashSet<string>(StringComparer.Ordinal);
        foreach (Zone zone in Zones)
        {
            string unique = ProjectNames.UniqueZoneName(zone.Name, taken);
            zone.Name = unique;
            zone.DedupeAreaNames();
            taken.Add(unique);
        }
    }

    /// <summary>Clamps section indices and drops teleport targets that point at a missing zone or section.</summary>
    public void ResolveAreaTargets()
    {
        foreach (Zone zone in Zones)
        {
            zone.EntryArea = Math.Clamp(zone.EntryArea, 0, Math.Max(0, zone.Areas.Count - 1));
            zone.ActiveArea = Math.Clamp(zone.ActiveArea, 0, Math.Max(0, zone.Areas.Count - 1));
            foreach (ZoneArea area in zone.Areas)
            {
                foreach (PlacedObject obj in area.Objects)
                {
                    if (!ProjectNames.IsWarp(obj.Kind) || obj.Target < 0)
                    {
                        continue;
                    }

                    if (obj.Target >= Zones.Count)
                    {
                        obj.Target = -1;
                        obj.TargetArea = 0;
                        continue;
                    }

                    Zone target = Zones[obj.Target];
                    if (obj.TargetArea < 0 || obj.TargetArea >= target.Areas.Count)
                    {
                        // an old project has one section per zone: 0 stays valid;
                        // a removed section falls back to the entry section
                        obj.TargetArea = Math.Clamp(obj.TargetArea, 0, Math.Max(0, target.Areas.Count - 1));
                    }
                }
            }
        }
    }

    public int ResolveStartZone()
    {
        if (StartZone < 0 || StartZone >= Zones.Count)
        {
            int hub = Zones.FindIndex(z => z.IsHub);
            StartZone = hub >= 0 ? hub : 0;
        }

        return StartZone;
    }

    /// <summary>The zone the game can actually start in (empty zones are skipped).</summary>
    public int StartZoneIndex()
    {
        if (StartZone >= 0 && StartZone < Zones.Count && Zones[StartZone].HasAnyStructure)
        {
            return StartZone;
        }

        List<int> usable = Zones
            .Select((zone, index) => (zone, index))
            .Where(t => t.zone.HasAnyStructure)
            .Select(t => t.index)
            .ToList();
        if (usable.Count > 0)
        {
            int hub = usable.FirstOrDefault(i => Zones[i].IsHub, -1);
            return hub >= 0 ? hub : usable[0];
        }

        return ResolveStartZone();
    }

    public Zone AddZone(string name = "")
    {
        string candidate = string.IsNullOrWhiteSpace(name) ? $"Zone {Zones.Count + 1}" : name;
        var zoneNew = new Zone
        {
            Name = candidate,
            Kind = ZoneKind.Level,
        };
        zoneNew.Name = ProjectNames.UniqueZoneName(
            candidate, Zones.Select(z => z.Name).ToHashSet(StringComparer.Ordinal));
        Zones.Add(zoneNew);
        ActiveZone = Zones.Count - 1;
        return zoneNew;
    }

    /// <summary>Adds a section to the active zone and makes it active.</summary>
    public ZoneArea AddArea(string name = "")
    {
        ZoneArea area = CurrentZone.AddArea(name);
        return area;
    }

    /// <summary>Removes the active section of the active zone (when another one remains).</summary>
    public bool RemoveArea()
    {
        Zone zone = CurrentZone;
        int index = zone.ActiveArea;
        if (index < 0 || index >= zone.Areas.Count || zone.Areas.Count <= 1)
        {
            return false;
        }

        RemoveArea(ActiveZone, index);
        return true;
    }

    public bool RemoveArea(int zoneIndex, int areaIndex)
    {
        if (zoneIndex < 0 || zoneIndex >= Zones.Count)
        {
            return false;
        }

        Zone zone = Zones[zoneIndex];
        if (zone.RemoveArea(areaIndex) is null)
        {
            return false;
        }

        foreach (Zone other in Zones)
        {
            foreach (ZoneArea area in other.Areas)
            {
                foreach (PlacedObject obj in area.Objects)
                {
                    if (!ProjectNames.IsWarp(obj.Kind) || obj.Target != zoneIndex || obj.Target < 0)
                    {
                        continue;
                    }

                    if (obj.TargetArea == areaIndex)
                    {
                        obj.Target = -1;
                        obj.TargetArea = 0;
                    }
                    else if (obj.TargetArea > areaIndex)
                    {
                        obj.TargetArea--;
                    }
                }
            }
        }

        ResolveAreaTargets();
        return true;
    }

    /// <summary>
    /// Moves a section one step up or down inside its level and follows the
    /// teleporter targets that point at it. Engine area numbers follow this order.
    /// </summary>
    public bool MoveArea(int zoneIndex, int areaIndex, int delta)
    {
        if (zoneIndex < 0 || zoneIndex >= Zones.Count)
        {
            return false;
        }

        Zone zone = Zones[zoneIndex];
        int target = areaIndex + delta;
        if (areaIndex < 0 || areaIndex >= zone.Areas.Count || target < 0 || target >= zone.Areas.Count)
        {
            return false;
        }

        (zone.Areas[areaIndex], zone.Areas[target]) = (zone.Areas[target], zone.Areas[areaIndex]);
        int Map(int index) => index == areaIndex ? target : index == target ? areaIndex : index;
        zone.EntryArea = Map(zone.EntryArea);
        zone.ActiveArea = target;
        Zone.SwapStarOrderSections(zone.StarOrder, areaIndex, target);
        foreach (Zone other in Zones)
        {
            foreach (ZoneArea area in other.Areas)
            {
                foreach (PlacedObject obj in area.Objects)
                {
                    if (ProjectNames.IsWarp(obj.Kind) && obj.Target == zoneIndex)
                    {
                        obj.TargetArea = Map(obj.TargetArea);
                    }
                }
            }
        }

        return true;
    }

    /// <summary>
    /// Moves a section (structure, mapping, objects and settings) to the end
    /// of another level. Teleporters that pointed at the section follow it,
    /// the old level keeps an empty section when it had only this one, and
    /// the moved section becomes the active section of the target level.
    /// Returns the moved section, or null when the move is not possible.
    /// </summary>
    public ZoneArea? MoveAreaToZone(int fromZoneIndex, int areaIndex, int toZoneIndex)
    {
        if (fromZoneIndex < 0 || fromZoneIndex >= Zones.Count
            || toZoneIndex < 0 || toZoneIndex >= Zones.Count
            || fromZoneIndex == toZoneIndex)
        {
            return null;
        }

        Zone source = Zones[fromZoneIndex];
        Zone target = Zones[toZoneIndex];
        if (areaIndex < 0 || areaIndex >= source.Areas.Count || target.Areas.Count >= Zone.MaxAreas)
        {
            return null;
        }

        ZoneArea moved = source.Areas[areaIndex];
        source.Areas.RemoveAt(areaIndex);
        // keep the star order keys of the remaining sections aligned
        var order = new List<string>();
        foreach (string key in source.StarOrder)
        {
            (int section, string rest) = Zone.SplitStarOrderKey(key);
            if (section == areaIndex)
            {
                continue;
            }

            if (section > areaIndex)
            {
                section--;
            }

            order.Add(Zone.JoinStarOrderKey(section, rest));
        }

        source.StarOrder = order;
        if (source.EntryArea == areaIndex)
        {
            source.EntryArea = 0;
        }
        else if (source.EntryArea > areaIndex)
        {
            source.EntryArea--;
        }

        if (source.ActiveArea == areaIndex)
        {
            source.ActiveArea = Math.Min(areaIndex, source.Areas.Count - 1);
        }
        else if (source.ActiveArea > areaIndex)
        {
            source.ActiveArea--;
        }

        if (source.Areas.Count == 0)
        {
            source.Areas.Add(new ZoneArea { Name = "Section 1", Owner = source });
            source.EntryArea = 0;
            source.ActiveArea = 0;
        }

        source.EntryArea = Math.Clamp(source.EntryArea, 0, source.Areas.Count - 1);
        source.ActiveArea = Math.Clamp(source.ActiveArea, 0, source.Areas.Count - 1);

        moved.Owner = target;
        moved.Name = ProjectNames.UniqueZoneName(
            moved.Name, target.Areas.Select(area => area.Name).ToHashSet(StringComparer.Ordinal));
        target.Areas.Add(moved);
        int newIndex = target.Areas.Count - 1;
        target.ActiveArea = newIndex;
        ActiveZone = toZoneIndex;

        foreach (Zone zone in Zones)
        {
            foreach (ZoneArea area in zone.Areas)
            {
                foreach (PlacedObject obj in area.Objects)
                {
                    if (!ProjectNames.IsWarp(obj.Kind) || obj.Target != fromZoneIndex)
                    {
                        continue;
                    }

                    if (obj.TargetArea == areaIndex)
                    {
                        obj.Target = toZoneIndex;
                        obj.TargetArea = newIndex;
                    }
                    else if (obj.TargetArea > areaIndex)
                    {
                        obj.TargetArea--;
                    }
                }
            }
        }

        ResolveAreaTargets();
        return moved;
    }

    public void SetEntryArea(int areaIndex)
    {
        Zone zone = CurrentZone;
        if (areaIndex >= 0 && areaIndex < zone.Areas.Count)
        {
            zone.EntryArea = areaIndex;
        }
    }

    public void RemoveZone(int index)
    {
        if (index < 0 || index >= Zones.Count || Zones.Count <= 1)
        {
            return;
        }

        bool removedHub = Zones[index].IsHub;
        Zones.RemoveAt(index);
        if (removedHub)
        {
            Zone target = Zones.FirstOrDefault(z => !z.IsBonus) ?? Zones[0];
            target.Kind = ZoneKind.Hub;
        }

        if (StartZone == index)
        {
            StartZone = -1;
        }
        else if (StartZone > index)
        {
            StartZone--;
        }

        ResolveStartZone();
        ActiveZone = Math.Clamp(ActiveZone, 0, Zones.Count - 1);
        foreach (Zone zone in Zones)
        {
            foreach (ZoneArea area in zone.Areas)
            {
                foreach (PlacedObject obj in area.Objects)
                {
                    if (!ProjectNames.IsWarp(obj.Kind) || obj.Target < 0)
                    {
                        continue;
                    }

                    if (obj.Target == index)
                    {
                        obj.Target = -1;
                        obj.TargetArea = 0;
                    }
                    else if (obj.Target > index)
                    {
                        obj.Target--;
                    }
                }
            }
        }

        ResolveAreaTargets();
    }

    public PlacedObject AddObject(PlacedObject obj, Zone? zone = null)
    {
        zone ??= CurrentZone;
        if (obj.Kind is "spawn" or ProjectNames.RedstarSpotKind or ProjectNames.SecretSpotKind)
        {
            zone.Objects.RemoveAll(o => o.Kind == obj.Kind);
        }

        // a secret (one of the five that open the star) carries a yellow coin
        // at the same place, added here so every placement path gets it
        if (obj.Kind == ProjectNames.SecretKind)
        {
            zone.Objects.Add(new PlacedObject
            {
                Kind = "coin", X = obj.X, Y = obj.Y, Z = obj.Z, Facing = obj.Facing,
                AutoCoin = true,
            });
        }

        ApplyObjectDefaults(obj, zone);
        zone.Objects.Add(obj);
        return obj;
    }

    /// <summary>
    /// Defaults shared by a placed object and an imported marker object: a
    /// teleporter or warp pipe without a destination points at the next zone
    /// when the project has more than one zone.
    /// </summary>
    public void ApplyObjectDefaults(PlacedObject obj, Zone zone)
    {
        if (ProjectNames.IsWarp(obj.Kind) && obj.Target < 0 && Zones.Count > 1)
        {
            int index = Zones.IndexOf(zone);
            if (index >= 0)
            {
                obj.Target = (Math.Max(0, index) + 1) % Zones.Count;
                obj.TargetArea = Zones[obj.Target].EntryArea;
            }
        }
    }

    public void Save(string path)
    {
        DedupeZoneNames();
        ResolveStartZone();
        string json = Serialize();
        File.WriteAllText(path, json, new UTF8Encoding(false));
    }

    public string Serialize()
    {
        using var stream = new MemoryStream();
        var options = new JsonWriterOptions { Indented = true, IndentSize = 1 };
        using (var writer = new Utf8JsonWriter(stream, options))
        {
            writer.WriteStartObject();
            writer.WriteNumber("version", Version);
            writer.WriteString("name", Name);
            writer.WriteString("uid", Uid);
            writer.WriteStartObject("build");
            writer.WriteNumber("scale", Scale);
            writer.WriteBoolean("alpha", Alpha);
            writer.WriteBoolean("collision", Collision);
            writer.WriteBoolean("optimize", Optimize);
            writer.WriteBoolean("cull", Cull);
            writer.WriteBoolean("textures", Textures);
            writer.WriteString("surface", Surface);
            writer.WriteBoolean("tp_marker", TpMarker);
            writer.WriteBoolean("dev_log", DevLog);
            writer.WriteEndObject();
            writer.WriteString("assets_dir", AssetsDir);
            writer.WriteNumber("active_zone", ActiveZone);
            writer.WriteNumber("start_zone", StartZone);
            writer.WriteStartArray("zones");
            foreach (Zone zone in Zones)
            {
                WriteZone(writer, zone);
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray()) + "\n";
    }

    private static void WriteZone(Utf8JsonWriter writer, Zone zone)
    {
        writer.WriteStartObject();
        writer.WriteString("name", zone.Name);
        writer.WriteString("kind", ZoneKind.Normalize(zone.Kind));
        writer.WriteNumber("active_area", Math.Max(0, zone.ActiveArea));
        writer.WriteNumber("entry_area", Math.Max(0, zone.EntryArea));
        writer.WriteStartArray("star_names");
        foreach (string name in zone.StarNames.Take(LevelObjects.MaxStarSlots))
        {
            writer.WriteStringValue(name ?? string.Empty);
        }

        writer.WriteEndArray();
        writer.WriteStartArray("star_order");
        foreach (string key in zone.StarOrder)
        {
            writer.WriteStringValue(key);
        }

        writer.WriteEndArray();
        writer.WriteStartArray("areas");
        foreach (ZoneArea area in zone.Areas)
        {
            WriteArea(writer, area);
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    private static void WriteArea(Utf8JsonWriter writer, ZoneArea area)
    {
        writer.WriteStartObject();
        writer.WriteString("name", area.Name);
        writer.WriteStartObject("structure");
        writer.WriteString("name", area.StructureName);
        writer.WriteString("ext", area.StructureExt);
        writer.WriteStartArray("size");
        writer.WriteNumberValue(area.Size.X);
        writer.WriteNumberValue(area.Size.Y);
        writer.WriteNumberValue(area.Size.Z);
        writer.WriteEndArray();
        writer.WriteString("data", Convert.ToBase64String(area.StructureBytes));
        writer.WriteEndObject();
        writer.WriteStartObject("mapping");
        foreach (var entry in area.Mapping.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            writer.WriteStartObject(entry.Key);
            writer.WriteString("target", entry.Value.Target);
            writer.WriteString("shape", entry.Value.Shape);
            if (!string.IsNullOrEmpty(entry.Value.Surface))
            {
                writer.WriteString("surface", entry.Value.Surface);
            }

            writer.WriteEndObject();
        }

        writer.WriteEndObject();
        writer.WriteStartArray("objects");
        foreach (PlacedObject obj in area.Objects)
        {
            writer.WriteStartObject();
            writer.WriteString("kind", obj.Kind);
            writer.WriteNumber("x", Math.Round(obj.X, 3));
            writer.WriteNumber("y", Math.Round(obj.Y, 3));
            writer.WriteNumber("z", Math.Round(obj.Z, 3));
            if (ProjectNames.IsWarp(obj.Kind))
            {
                writer.WriteNumber("target", obj.Target);
                if (obj.TargetArea != 0)
                {
                    writer.WriteNumber("target_area", obj.TargetArea);
                }

                if (obj.Pair != 0)
                {
                    writer.WriteNumber("pair", obj.Pair);
                    writer.WriteNumber("side", obj.Side);
                }
            }

            if (obj.Kind == ProjectNames.SecretTpKind && obj.Channel.Length > 0)
            {
                writer.WriteString("channel", obj.Channel);
            }

            if (obj.Particles)
            {
                writer.WriteBoolean("particles", true);
            }

            if (obj.AutoCoin)
            {
                writer.WriteBoolean("auto_coin", true);
            }

            if (obj.FromMarker)
            {
                writer.WriteBoolean("marker", true);
            }

            if (obj.Kind == ProjectNames.SignKind)
            {
                writer.WriteStartArray("pages");
                foreach (string page in obj.Pages)
                {
                    writer.WriteStringValue(page);
                }

                writer.WriteEndArray();
            }

            if (obj.Facing != 0)
            {
                writer.WriteNumber("facing", ((obj.Facing % 360) + 360) % 360);
            }

            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        if (area.Tints != Blocks.BlockTints.Default)
        {
            writer.WriteStartObject("tints");
            writer.WriteString("leaves", area.Tints.Leaves.Hex);
            writer.WriteString("grass", area.Tints.Grass.Hex);
            writer.WriteString("grass_block", area.Tints.GrassBlock.Hex);
            writer.WriteString("water", area.Tints.Water.Hex);
            writer.WriteEndObject();
        }

        writer.WriteBoolean("world_limit", area.WorldLimit);
        writer.WriteNumber("skybox", area.Skybox);
        writer.WriteStartObject("skybox_image");
        if (area.SkyboxBytes.Length > 0)
        {
            writer.WriteString("name", area.SkyboxName);
            writer.WriteString("data", Convert.ToBase64String(area.SkyboxBytes));
        }

        writer.WriteEndObject();
        writer.WriteEndObject();
    }

    public static Project Load(string path)
    {
        using FileStream stream = File.OpenRead(path);
        using JsonDocument document = JsonDocument.Parse(stream);
        Project project = FromJson(document.RootElement);
        if (string.IsNullOrEmpty(document.RootElement.TryGetProperty("uid", out JsonElement uidElement)
                ? uidElement.GetString()
                : null))
        {
            project.Uid = "legacy-" + Sha1Hex(Path.GetFullPath(path));
        }

        return project;
    }

    public static Project FromJson(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return FromJson(document.RootElement);
    }

    public static Project FromJson(JsonElement root)
    {
        int version = GetInt(root, "version", 1);
        if (version > Version)
        {
            throw new InvalidDataException("project was written by a newer version of the app");
        }

        JsonElement build = GetObject(root, "build");
        int scale = Math.Clamp(GetInt(build, "scale", GetInt(root, "scale", ScaleDefault)), ScaleMin, ScaleMax);
        var project = new Project
        {
            Name = GetString(root, "name", "My Build"),
            Uid = GetString(root, "uid", Guid.NewGuid().ToString("N")),
            Scale = scale,
            Alpha = GetBool(build, "alpha", false),
            Collision = GetBool(build, "collision", true),
            Optimize = GetBool(build, "optimize", true),
            Cull = GetBool(build, "cull", true),
            Textures = GetBool(build, "textures", false),
            Surface = GetString(build, "surface", "SURFACE_DEFAULT"),
            TpMarker = GetBool(build, "tp_marker", true),
            DevLog = GetBool(build, "dev_log", false),
            AssetsDir = GetString(root, "assets_dir", ""),
            ActiveZone = Math.Max(0, GetInt(root, "active_zone", 0)),
            StartZone = root.TryGetProperty("start_zone", out JsonElement startElement)
                ? (startElement.ValueKind == JsonValueKind.Number ? startElement.GetInt32() : -1)
                : -1,
            Zones = new List<Zone>(),
        };

        if (root.TryGetProperty("zones", out JsonElement zones) && zones.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement zoneElement in zones.EnumerateArray())
            {
                project.Zones.Add(ReadZone(zoneElement));
            }
        }
        else
        {
            // v1: one structure, mapping and object list at the top level;
            // it becomes the first section of a single-section level
            var zone = new Zone { Name = "Zone 1" };
            ReadZoneArea(zone.CurrentArea, root);
            project.Zones.Add(zone);
        }

        if (project.Zones.Count == 0)
        {
            project.Zones.Add(new Zone());
        }

        if (version < 3)
        {
            MigrateV2Pairs(project);
        }

        List<Zone> hubs = project.Zones.Where(z => z.IsHub).ToList();
        if (hubs.Count == 0)
        {
            // a bonus zone stays a bonus zone: the hub goes to a normal zone
            Zone target = project.Zones.FirstOrDefault(z => !z.IsBonus) ?? project.Zones[0];
            target.Kind = ZoneKind.Hub;
        }

        foreach (Zone extra in hubs.Skip(1))
        {
            extra.Kind = ZoneKind.Level;
        }

        // an old project kept the particle switch in build.secret_particles:
        // apply it to every secret pad so those projects keep their sparkles
        if (GetBool(build, "secret_particles", false))
        {
            foreach (Zone zone in project.Zones)
            {
                foreach (ZoneArea area in zone.Areas)
                {
                    foreach (PlacedObject obj in area.Objects)
                    {
                        if (obj.Kind == ProjectNames.SecretTpKind)
                        {
                            obj.Particles = true;
                        }
                    }
                }
            }
        }

        // old automatic mappings pointed every wood at oak_log and every
        // sandstone at sandstone: point them at the exact block now that the
        // catalogue knows it (a target chosen by hand is kept)
        foreach (Zone zone in project.Zones)
        {
            foreach (ZoneArea area in zone.Areas)
            {
                foreach (KeyValuePair<string, Mapping> entry in area.Mapping)
                {
                    entry.Value.Target = Blocks.BlockCatalog.MigrateTarget(entry.Key, entry.Value.Target);
                    // old automatic mappings stored the catalogue's default `stairs`
                    // shape; every stair block now defaults to `stairslope`
                    if (entry.Value.Shape == "stairs"
                        && entry.Key.EndsWith("_stairs", StringComparison.Ordinal)
                        && entry.Value.Target == entry.Key)
                    {
                        entry.Value.Shape = "stairslope";
                    }
                }
            }
        }

        project.DedupeZoneNames();
        project.ResolveStartZone();
        project.ResolveAreaTargets();
        return project;
    }

    private static Zone ReadZone(JsonElement element)
    {
        var zone = new Zone
        {
            Name = GetString(element, "name", "Zone"),
            Kind = ZoneKind.Normalize(GetString(element, "kind", ZoneKind.Level)),
        };

        if (element.TryGetProperty("star_names", out JsonElement starNames) && starNames.ValueKind == JsonValueKind.Array)
        {
            zone.StarNames = starNames.EnumerateArray()
                .Select(v => v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "")
                .Take(LevelObjects.MaxStarSlots)
                .ToList();
        }

        if (element.TryGetProperty("star_order", out JsonElement starOrder) && starOrder.ValueKind == JsonValueKind.Array)
        {
            zone.StarOrder = starOrder.EnumerateArray()
                .Where(v => v.ValueKind == JsonValueKind.String)
                .Select(v => v.GetString() ?? "")
                .Where(v => v.Length > 0)
                .ToList();
        }

        if (element.TryGetProperty("areas", out JsonElement areas) && areas.ValueKind == JsonValueKind.Array)
        {
            zone.Areas.Clear();
            foreach (JsonElement areaElement in areas.EnumerateArray())
            {
                var area = new ZoneArea { Owner = zone };
                ReadZoneArea(area, areaElement);
                zone.Areas.Add(area);
            }

            if (zone.Areas.Count == 0)
            {
                zone.Areas.Add(new ZoneArea { Name = "Section 1", Owner = zone });
            }
        }
        else
        {
            // versions 7 and older stored one section directly on the zone;
            // the zone "name" is the level name, so the migrated section gets
            // the default section name
            ReadZoneArea(zone.CurrentArea, element);
            zone.CurrentArea.Name = "Section 1";
        }

        zone.ActiveArea = Math.Clamp(GetInt(element, "active_area", 0), 0, zone.Areas.Count - 1);
        zone.EntryArea = Math.Clamp(GetInt(element, "entry_area", 0), 0, zone.Areas.Count - 1);
        zone.DedupeAreaNames();
        return zone;
    }

    private static void ReadZoneArea(ZoneArea area, JsonElement element)
    {
        area.Name = GetString(element, "name", "Section 1");
        area.WorldLimit = GetBool(element, "world_limit", true);
        area.Skybox = GetInt(element, "skybox", Zone.SkyboxDefault);
        if (area.Skybox < Zone.SkyboxNone || area.Skybox > 9)
        {
            area.Skybox = Zone.SkyboxDefault;
        }

        if (element.TryGetProperty("structure", out JsonElement structure))
        {
            ReadStructure(area, structure);
        }

        if (element.TryGetProperty("mapping", out JsonElement mapping))
        {
            area.Mapping = ReadMapping(mapping);
        }

        if (element.TryGetProperty("objects", out JsonElement objects))
        {
            area.Objects = ReadObjects(objects);
        }

        if (element.TryGetProperty("tints", out JsonElement tints) && tints.ValueKind == JsonValueKind.Object)
        {
            area.Tints = Blocks.BlockTints.Parse(
                GetString(tints, "leaves", ""),
                GetString(tints, "grass", ""),
                GetString(tints, "grass_block", ""),
                GetString(tints, "water", ""));
        }

        if (element.TryGetProperty("skybox_image", out JsonElement skyboxImage) && skyboxImage.ValueKind == JsonValueKind.Object)
        {
            area.SkyboxName = GetString(skyboxImage, "name", "");
            string data = GetString(skyboxImage, "data", "");
            if (!string.IsNullOrEmpty(data))
            {
                area.SkyboxBytes = Convert.FromBase64String(data);
            }
        }

        area.NormalizeMarkers();
    }

    private static void ReadStructure(ZoneArea area, JsonElement element)
    {
        area.StructureName = GetString(element, "name", "");
        area.StructureExt = GetString(element, "ext", "");
        string data = GetString(element, "data", "");
        area.StructureBytes = string.IsNullOrEmpty(data) ? Array.Empty<byte>() : Convert.FromBase64String(data);
        if (element.TryGetProperty("size", out JsonElement size) && size.ValueKind == JsonValueKind.Array)
        {
            int[] values = size.EnumerateArray().Select(v => v.GetInt32()).ToArray();
            if (values.Length >= 3)
            {
                area.Size = (values[0], values[1], values[2]);
            }
        }
    }

    private static Dictionary<string, Mapping> ReadMapping(JsonElement mapping)
    {
        var result = new Dictionary<string, Mapping>(StringComparer.Ordinal);
        if (mapping.ValueKind != JsonValueKind.Object)
        {
            return result;
        }

        foreach (JsonProperty property in mapping.EnumerateObject())
        {
            JsonElement value = property.Value;
            string surface = GetString(value, "surface", "");
            if (!string.IsNullOrEmpty(surface) && !Blocks.BlockCatalog.Surfaces.Contains(surface))
            {
                surface = "";
            }

            result[property.Name] = new Mapping
            {
                Target = GetString(value, "target", "stone"),
                Shape = GetString(value, "shape", "auto"),
                Surface = surface,
            };
        }

        return result;
    }

    private static List<PlacedObject> ReadObjects(JsonElement objects)
    {
        var result = new List<PlacedObject>();
        if (objects.ValueKind != JsonValueKind.Array)
        {
            return result;
        }

        foreach (JsonElement element in objects.EnumerateArray())
        {
            var obj = new PlacedObject
            {
                Kind = GetString(element, "kind", "coin"),
                X = GetDouble(element, "x", 0),
                Y = GetDouble(element, "y", 0),
                Z = GetDouble(element, "z", 0),
                Pair = GetInt(element, "pair", 0),
                Side = GetInt(element, "side", 0),
                Facing = GetInt(element, "facing", 0),
                Target = GetInt(element, "target", -1),
                TargetArea = GetInt(element, "target_area", 0),
                Channel = GetString(element, "channel", ""),
                Particles = GetBool(element, "particles", false),
                AutoCoin = GetBool(element, "auto_coin", false),
                FromMarker = GetBool(element, "marker", false),
            };
            if (element.TryGetProperty("pages", out JsonElement pages) && pages.ValueKind == JsonValueKind.Array)
            {
                obj.Pages = pages.EnumerateArray().Select(p => p.GetString() ?? "").ToList();
            }

            result.Add(obj);
        }

        return result;
    }

    private static void MigrateV2Pairs(Project project)
    {
        var groups = new Dictionary<int, List<(Zone Zone, ZoneArea Area, PlacedObject Obj)>>();
        foreach (Zone zone in project.Zones)
        {
            foreach (ZoneArea area in zone.Areas)
            {
                foreach (PlacedObject obj in area.Objects)
                {
                    if (obj.Kind != "teleporter")
                    {
                        continue;
                    }

                    if (!groups.TryGetValue(obj.Pair, out var list))
                    {
                        list = new List<(Zone, ZoneArea, PlacedObject)>();
                        groups[obj.Pair] = list;
                    }

                    list.Add((zone, area, obj));
                }
            }
        }

        foreach (var members in groups.Values)
        {
            if (members.Count != 2 || ReferenceEquals(members[0].Zone, members[1].Zone))
            {
                continue;
            }

            members[0].Obj.Target = project.Zones.IndexOf(members[1].Zone);
            members[0].Obj.TargetArea = members[1].Zone.Areas.IndexOf(members[1].Area);
            members[1].Obj.Target = project.Zones.IndexOf(members[0].Zone);
            members[1].Obj.TargetArea = members[0].Zone.Areas.IndexOf(members[0].Area);
        }

        if (project.Zones.Count > 0 && !project.Zones.Any(z => z.IsHub))
        {
            project.Zones[0].Kind = ZoneKind.Hub;
        }
    }

    internal static string Sha1Hex(string text)
    {
        byte[] hash = System.Security.Cryptography.SHA1.HashData(Encoding.UTF8.GetBytes(text));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    internal static JsonElement GetObject(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out JsonElement value)
            && value.ValueKind == JsonValueKind.Object
            ? value
            : default;

    internal static string GetString(JsonElement element, string name, string fallback) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out JsonElement value)
            && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? fallback
            : fallback;

    internal static int GetInt(JsonElement element, string name, int fallback) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out JsonElement value)
            && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int parsed)
            ? parsed
            : fallback;

    internal static double GetDouble(JsonElement element, string name, double fallback) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out JsonElement value)
            && value.ValueKind == JsonValueKind.Number
            ? value.GetDouble()
            : fallback;

    internal static bool GetBool(JsonElement element, string name, bool fallback) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out JsonElement value)
            && (value.ValueKind == JsonValueKind.True || value.ValueKind == JsonValueKind.False)
            ? value.GetBoolean()
            : fallback;

    private static double[] ReadDoubles(JsonElement array, int count)
    {
        var values = new double[count];
        int i = 0;
        foreach (JsonElement item in array.EnumerateArray())
        {
            if (i >= count)
            {
                break;
            }

            values[i++] = item.GetDouble();
        }

        return values;
    }
}
