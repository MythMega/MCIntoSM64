using System.Text.Json;
using System.Text.Json.Nodes;
using MCintoSM64.Core.App;

namespace MCintoSM64.Core.Models;

/// <summary>Embedded structure state saved with a history entry.</summary>
public sealed record StructureSnapshot(
    byte[] Bytes, string Name, string Ext, (int X, int Y, int Z) Size);

/// <summary>Zone state returned by an undo or a redo.</summary>
public sealed record HistoryState(
    string Zone, List<PlacedObject> Objects, StructureSnapshot? Structure,
    List<string>? StarNames = null, List<string>? StarOrder = null, int Area = 0)
{
    public void Restore(Zone zone)
    {
        if (Area >= 0 && Area < zone.Areas.Count)
        {
            zone.ActiveArea = Area;
        }

        if (Structure is not null)
        {
            zone.RestoreStructure(Structure);
        }

        zone.Objects = Objects.Select(obj => obj.Clone()).ToList();
        if (StarNames is not null)
        {
            zone.StarNames = new List<string>(StarNames);
        }

        if (StarOrder is not null)
        {
            zone.StarOrder = new List<string>(StarOrder);
        }
    }
}

/// <summary>
/// Undo / redo of the objects of a zone (and of a structure, for a rotation
/// or a mirror, and of the star names and order), ported from
/// <c>sm64editor/history.py</c>.
///
/// Every edit stores a snapshot of the zone object list taken *before* the
/// change. A structure edit also stores the embedded structure bytes; that
/// optional field is ignored by the Python reader, which keeps its v3 format
/// (a Python save writes the entry back without it, so it becomes object-only
/// there). The star names and star order are stored as optional arrays too.
/// Stacks are kept per project uid and mirrored to <c>clipboard.data</c>
/// in the shared appdata folder, so a later restart sees the same entries.
/// </summary>
public sealed class ObjectHistory
{
    public const string FileName = "clipboard.data";
    public const int MaxSteps = 60;

    private sealed record Snapshot(
        string Zone, int Area, string Label, List<PlacedObject> Objects, StructureSnapshot? Structure,
        List<string>? StarNames = null, List<string>? StarOrder = null);

    private sealed class Stacks
    {
        public List<Snapshot> Undo { get; } = new();

        public List<Snapshot> Redo { get; } = new();
    }

    private readonly Dictionary<string, Stacks> _stacks = new(StringComparer.Ordinal);
    private readonly string _path;
    private string? _projectKey;

    public ObjectHistory(string? path = null)
    {
        _path = path ?? Path.Combine(AppPaths.ConfigDir(), FileName);
        Load();
    }

    public void SetProject(string key)
    {
        _projectKey = string.IsNullOrEmpty(key) ? "default" : key;
        _stacks.TryAdd(_projectKey, new Stacks());
    }

    public bool CanUndo => _projectKey is not null
                           && _stacks.TryGetValue(_projectKey, out Stacks? stack)
                           && stack.Undo.Count > 0;

    public bool CanRedo => _projectKey is not null
                           && _stacks.TryGetValue(_projectKey, out Stacks? stack)
                           && stack.Redo.Count > 0;

    /// <summary>Record the zone objects before an object edit starts.</summary>
    public void Push(Zone zone, string label = "") => PushCore(zone, label, includeStructure: false);

    /// <summary>Record the zone objects and its embedded structure before a
    /// structure edit (rotation, mirror) starts.</summary>
    public void PushStructure(Zone zone, string label = "") => PushCore(zone, label, includeStructure: true);

    private void PushCore(Zone zone, string label, bool includeStructure)
    {
        if (_projectKey is null)
        {
            return;
        }

        Stacks stack = Current();
        ZoneArea section = zone.CurrentArea;
        int areaIndex = zone.ActiveArea;
        List<PlacedObject> snapshot = section.Objects.Select(obj => obj.Clone()).ToList();
        List<string> starNames = new(zone.StarNames);
        List<string> starOrder = new(zone.StarOrder);
        StructureSnapshot? structure = includeStructure && section.HasStructure
            ? zone.CaptureStructure()
            : null;
        if (stack.Undo.Count > 0)
        {
            Snapshot last = stack.Undo[^1];
            if (last.Zone == zone.Name && last.Area == areaIndex && Same(last.Objects, snapshot)
                && SameStructure(last.Structure, structure)
                && SameStrings(last.StarNames, starNames)
                && SameStrings(last.StarOrder, starOrder))
            {
                return;   // nothing changed since the last push
            }
        }

        stack.Undo.Add(new Snapshot(
            zone.Name, areaIndex, label, snapshot, structure, starNames, starOrder));
        if (stack.Undo.Count > MaxSteps)
        {
            stack.Undo.RemoveRange(0, stack.Undo.Count - MaxSteps);
        }

        stack.Redo.Clear();
        Write();
    }

    /// <summary>
    /// Drop the entries that a section list change made stale: every entry of
    /// <paramref name="zoneName"/> and, when <paramref name="warpTargetZone"/> is
    /// given, the entries of other levels that hold a warp pointing at that
    /// zone (its area numbers changed when the section left or moved).
    /// </summary>
    public void DropForSectionChange(string zoneName, int warpTargetZone = -1)
    {
        if (_projectKey is null || !_stacks.TryGetValue(_projectKey, out Stacks? stack))
        {
            return;
        }

        static bool Affected(Snapshot entry, string zone, int warpZone) =>
            entry.Zone == zone
            || (warpZone >= 0 && entry.Objects.Any(obj =>
                ProjectNames.IsWarp(obj.Kind) && obj.Target == warpZone));
        int removed = stack.Undo.RemoveAll(entry => Affected(entry, zoneName, warpTargetZone))
            + stack.Redo.RemoveAll(entry => Affected(entry, zoneName, warpTargetZone));
        if (removed > 0)
        {
            Write();
        }
    }

    public HistoryState? Undo(Project project) => Step(project, undo: true);

    public HistoryState? Redo(Project project) => Step(project, undo: false);

    private HistoryState? Step(Project project, bool undo)
    {
        if (_projectKey is null)
        {
            return null;
        }

        Stacks stack = Current();
        List<Snapshot> from = undo ? stack.Undo : stack.Redo;
        List<Snapshot> to = undo ? stack.Redo : stack.Undo;
        if (from.Count == 0)
        {
            return null;
        }

        Snapshot entry = from[^1];
        from.RemoveAt(from.Count - 1);
        Zone? zone = project.Zones.FirstOrDefault(z => z.Name == entry.Zone);
        if (zone is null)
        {
            Write();
            return null;
        }

        if (entry.Area >= 0 && entry.Area < zone.Areas.Count)
        {
            zone.ActiveArea = entry.Area;
        }

        StructureSnapshot? inverseStructure = entry.Structure is not null
            ? zone.CaptureStructure()
            : null;
        to.Add(new Snapshot(
            zone.Name, zone.ActiveArea, entry.Label,
            zone.Objects.Select(obj => obj.Clone()).ToList(), inverseStructure,
            new List<string>(zone.StarNames), new List<string>(zone.StarOrder)));
        Write();
        return new HistoryState(
            zone.Name,
            entry.Objects.Select(obj => obj.Clone()).ToList(),
            entry.Structure,
            entry.StarNames is null ? null : new List<string>(entry.StarNames),
            entry.StarOrder is null ? null : new List<string>(entry.StarOrder),
            zone.ActiveArea);
    }

    private static bool SameStrings(IReadOnlyList<string>? left, IReadOnlyList<string>? right)
    {
        left ??= Array.Empty<string>();
        right ??= Array.Empty<string>();
        if (left.Count != right.Count)
        {
            return false;
        }

        for (int i = 0; i < left.Count; i++)
        {
            if (left[i] != right[i])
            {
                return false;
            }
        }

        return true;
    }

    private static bool SameStructure(StructureSnapshot? left, StructureSnapshot? right)
    {
        if (ReferenceEquals(left, right))
        {
            return true;
        }

        if (left is null || right is null)
        {
            return false;
        }

        return left.Name == right.Name && left.Ext == right.Ext && left.Size == right.Size
            && (ReferenceEquals(left.Bytes, right.Bytes) || left.Bytes.AsSpan().SequenceEqual(right.Bytes));
    }

    private Stacks Current()
    {
        if (_projectKey is null)
        {
            _projectKey = "default";
        }

        if (!_stacks.TryGetValue(_projectKey, out Stacks? stack))
        {
            stack = new Stacks();
            _stacks[_projectKey] = stack;
        }

        return stack;
    }

    private static bool Same(IReadOnlyList<PlacedObject> left, IReadOnlyList<PlacedObject> right)
    {
        if (left.Count != right.Count)
        {
            return false;
        }

        for (int i = 0; i < left.Count; i++)
        {
            PlacedObject a = left[i], b = right[i];
            if (a.Kind != b.Kind || a.X != b.X || a.Y != b.Y || a.Z != b.Z
                || a.Facing != b.Facing || a.Target != b.Target || a.TargetArea != b.TargetArea
                || a.Pair != b.Pair || a.Side != b.Side
                || a.AutoCoin != b.AutoCoin || a.FromMarker != b.FromMarker
                || a.Channel != b.Channel || a.Particles != b.Particles
                || a.Pages.Count != b.Pages.Count)
            {
                return false;
            }

            for (int page = 0; page < a.Pages.Count; page++)
            {
                if (a.Pages[page] != b.Pages[page])
                {
                    return false;
                }
            }
        }

        return true;
    }

    // -- clipboard.data ---------------------------------------------------

    private void Load()
    {
        try
        {
            if (!File.Exists(_path))
            {
                return;
            }

            JsonNode? root = JsonNode.Parse(File.ReadAllText(_path));
            if (root is not JsonObject obj)
            {
                return;
            }

            if (obj["projects"] is JsonObject projects)
            {
                foreach ((string key, JsonNode? pair) in projects)
                {
                    if (pair is not JsonObject pairObject)
                    {
                        continue;
                    }

                    Stacks stack = _stacks.TryGetValue(key, out Stacks? existing)
                        ? existing
                        : _stacks[key] = new Stacks();
                    ReadStack(pairObject["undo"], stack.Undo);
                    ReadStack(pairObject["redo"], stack.Redo);
                }
            }
        }
        catch (Exception)
        {
            // an unreadable file only costs the restored history
        }
    }

    private static void ReadStack(JsonNode? node, List<Snapshot> target)
    {
        if (node is not JsonArray array)
        {
            return;
        }

        int start = Math.Max(0, array.Count - MaxSteps);
        for (int i = start; i < array.Count; i++)
        {
            if (array[i] is not JsonObject entry)
            {
                continue;
            }

            List<PlacedObject>? objects = Deserialize(entry["objects"]);
            if (objects is null)
            {
                continue;
            }

            target.Add(new Snapshot(
                entry["zone"]?.GetValue<string>() ?? "",
                entry["area"]?.GetValue<int>() ?? 0,
                entry["label"]?.GetValue<string>() ?? "",
                objects,
                ReadStructure(entry["structure"]),
                ReadStrings(entry["star_names"]),
                ReadStrings(entry["star_order"])));
        }
    }

    private static List<string>? ReadStrings(JsonNode? node)
    {
        if (node is not JsonArray array)
        {
            return null;
        }

        var values = new List<string>(array.Count);
        foreach (JsonNode? item in array)
        {
            values.Add(item is JsonValue value && value.TryGetValue<string>(out string? text) ? text : "");
        }

        return values;
    }

    private static StructureSnapshot? ReadStructure(JsonNode? node)
    {
        if (node is not JsonObject entry
            || entry["bytes"]?.GetValue<string>() is not string data)
        {
            return null;
        }

        byte[] bytes = Convert.FromBase64String(data);
        string name = entry["name"]?.GetValue<string>() ?? "";
        string ext = entry["ext"]?.GetValue<string>() ?? ".schem";
        (int X, int Y, int Z) size = (0, 0, 0);
        if (entry["size"] is JsonArray values && values.Count >= 3)
        {
            size = (values[0]?.GetValue<int>() ?? 0,
                    values[1]?.GetValue<int>() ?? 0,
                    values[2]?.GetValue<int>() ?? 0);
        }

        return new StructureSnapshot(bytes, name, ext, size);
    }

    private static List<PlacedObject>? Deserialize(JsonNode? node)
    {
        if (node is not JsonArray array)
        {
            return null;
        }

        var objects = new List<PlacedObject>(array.Count);
        foreach (JsonNode? item in array)
        {
            if (item is not JsonObject entry)
            {
                continue;
            }

            var obj = new PlacedObject
            {
                Kind = entry["kind"]?.GetValue<string>() ?? "coin",
                X = entry["x"]?.GetValue<double>() ?? 0,
                Y = entry["y"]?.GetValue<double>() ?? 0,
                Z = entry["z"]?.GetValue<double>() ?? 0,
                Pair = entry["pair"]?.GetValue<int>() ?? 0,
                Side = entry["side"]?.GetValue<int>() ?? 0,
                Facing = entry["facing"]?.GetValue<int>() ?? 0,
                Target = entry["target"]?.GetValue<int>() ?? -1,
                TargetArea = entry["target_area"]?.GetValue<int>() ?? 0,
                Channel = entry["channel"]?.GetValue<string>() ?? "",
                Particles = entry["particles"]?.GetValue<bool>() ?? false,
                AutoCoin = entry["auto_coin"]?.GetValue<bool>() ?? false,
                FromMarker = entry["marker"]?.GetValue<bool>() ?? false,
            };
            if (entry["pages"] is JsonArray pages)
            {
                foreach (JsonNode? page in pages)
                {
                    if (page is not null)
                    {
                        obj.Pages.Add(page.GetValue<string>());
                    }
                }
            }

            objects.Add(obj);
        }

        return objects;
    }

    private void Write()
    {
        try
        {
            var projects = new JsonObject();
            foreach ((string key, Stacks stack) in _stacks)
            {
                projects[key] = new JsonObject
                {
                    ["undo"] = SerializeStack(stack.Undo),
                    ["redo"] = SerializeStack(stack.Redo),
                };
            }

            var root = new JsonObject { ["version"] = 3, ["projects"] = projects };
            string folder = Path.GetDirectoryName(_path) ?? ".";
            Directory.CreateDirectory(folder);
            string temp = _path + ".tmp";
            File.WriteAllText(temp, root.ToJsonString(new JsonSerializerOptions { WriteIndented = false }));
            File.Move(temp, _path, true);
        }
        catch (Exception)
        {
            // read-only profile, OneDrive lock, ...: history stays in memory
        }
    }

    private static JsonArray SerializeStack(List<Snapshot> snapshots)
    {
        var array = new JsonArray();
        foreach (Snapshot snapshot in snapshots)
        {
            var objects = new JsonArray();
            foreach (PlacedObject obj in snapshot.Objects)
            {
                var entry = new JsonObject
                {
                    ["kind"] = obj.Kind,
                    ["x"] = Math.Round(obj.X, 3),
                    ["y"] = Math.Round(obj.Y, 3),
                    ["z"] = Math.Round(obj.Z, 3),
                };
                if (ProjectNames.IsWarp(obj.Kind))
                {
                    entry["target"] = obj.Target;
                    if (obj.TargetArea != 0)
                    {
                        entry["target_area"] = obj.TargetArea;
                    }

                    if (obj.Pair != 0)
                    {
                        entry["pair"] = obj.Pair;
                        entry["side"] = obj.Side;
                    }
                }

                if (obj.Kind == ProjectNames.SignKind)
                {
                    var pages = new JsonArray();
                    foreach (string page in obj.Pages)
                    {
                        pages.Add(page);
                    }

                    entry["pages"] = pages;
                }

                if (obj.Facing != 0)
                {
                    entry["facing"] = ((obj.Facing % 360) + 360) % 360;
                }

                if (obj.Channel.Length > 0)
                {
                    entry["channel"] = obj.Channel;
                }

                if (obj.Particles)
                {
                    entry["particles"] = true;
                }

                if (obj.AutoCoin)
                {
                    entry["auto_coin"] = true;
                }

                if (obj.FromMarker)
                {
                    entry["marker"] = true;
                }

                objects.Add(entry);
            }

            var entryObject = new JsonObject
            {
                ["zone"] = snapshot.Zone,
                ["area"] = snapshot.Area,
                ["label"] = snapshot.Label,
                ["objects"] = objects,
            };
            if (snapshot.Structure is { } structure)
            {
                var size = new JsonArray();
                size.Add(structure.Size.X);
                size.Add(structure.Size.Y);
                size.Add(structure.Size.Z);
                entryObject["structure"] = new JsonObject
                {
                    ["name"] = structure.Name,
                    ["ext"] = structure.Ext,
                    ["size"] = size,
                    ["bytes"] = Convert.ToBase64String(structure.Bytes),
                };
            }

            if (snapshot.StarNames is not null)
            {
                var names = new JsonArray();
                foreach (string name in snapshot.StarNames)
                {
                    names.Add(name);
                }

                entryObject["star_names"] = names;
            }

            if (snapshot.StarOrder is not null)
            {
                var order = new JsonArray();
                foreach (string key in snapshot.StarOrder)
                {
                    order.Add(key);
                }

                entryObject["star_order"] = order;
            }

            array.Add(entryObject);
        }

        return array;
    }
}
