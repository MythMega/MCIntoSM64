using System.Globalization;
using MCintoSM64.Core.Structures;

namespace MCintoSM64.Core.Models;

/// <summary>One whole-build transform: a 90 degree turn or a mirror.</summary>
public enum StructureTurn
{
    /// <summary>90 degrees clockwise seen from above.</summary>
    RotateClockwise,

    /// <summary>90 degrees counterclockwise seen from above.</summary>
    RotateCounterClockwise,

    /// <summary>Mirror left/right: X -> width - X, Z unchanged.</summary>
    FlipX,

    /// <summary>Mirror front/back: Z -> length - Z, X unchanged.</summary>
    FlipZ,
}

/// <summary>
/// Whole-build transform: the voxel grid, the block states that carry a
/// direction (stairs, torches, doors, logs, signs, fences...) and every object
/// of the zone move together. Coordinates and degrees use the editor contract:
/// X right, Z down (south) on the top view, Facing 0 = +Z, 90 = +X.
/// </summary>
public static class StructureTransform
{
    public static Structure Apply(Structure structure, StructureTurn turn)
    {
        (int sx, int sy, int sz) = structure.Size;
        bool quarterTurn = turn is StructureTurn.RotateClockwise or StructureTurn.RotateCounterClockwise;
        int nx = quarterTurn ? sz : sx;
        int nz = quarterTurn ? sx : sz;
        var palette = new BlockState[structure.Palette.Count];
        for (int i = 0; i < palette.Length; i++)
        {
            palette[i] = TransformState(structure.Palette[i], turn);
        }

        var grid = new int[structure.Grid.Length];
        Array.Fill(grid, -1);
        for (int y = 0; y < sy; y++)
        {
            for (int z = 0; z < sz; z++)
            {
                for (int x = 0; x < sx; x++)
                {
                    int value = structure.Grid[(y * sz + z) * sx + x];
                    if (value < 0)
                    {
                        continue;
                    }

                    MapCell(x, z, sx, sz, turn, out int tx, out int tz);
                    grid[(y * nz + tz) * nx + tx] = value;
                }
            }
        }

        var markers = new List<StructureMarker>(structure.Markers.Count);
        foreach (StructureMarker marker in structure.Markers)
        {
            MapPoint(marker.X, marker.Z, sx, sz, turn, out double mx, out double mz);
            markers.Add(new StructureMarker(marker.Kind, mx, marker.Y, mz));
        }

        return new Structure((nx, sy, nz), palette, grid, (0, 0, 0), "schem", structure.Path, markers);
    }

    /// <summary>
    /// Transform the active zone in place: all its objects move with the
    /// structure, the mapping stays valid because short block names do not
    /// change, and the new grid is written back into the embedded project data.
    /// <paramref name="beforeApply"/> runs after the new data is ready and
    /// before anything changes, so the editor can record its undo snapshot.
    /// </summary>
    public static bool Apply(Zone zone, StructureTurn turn, Action? beforeApply = null)
    {
        Structure? structure = zone.Structure;
        if (structure is null || !zone.HasStructure)
        {
            return false;
        }

        Structure transformed = Apply(structure, turn);
        byte[] bytes = StructureWriter.WriteSchem(transformed);
        beforeApply?.Invoke();
        TransformObjects(zone.Objects, turn, structure.Size);
        zone.ReplaceStructure(transformed, bytes);
        return true;
    }

    public static void TransformObjects(
        IEnumerable<PlacedObject> objects, StructureTurn turn, (int X, int Y, int Z) oldSize)
    {
        foreach (PlacedObject obj in objects)
        {
            MapPoint(obj.X, obj.Z, oldSize.X, oldSize.Z, turn, out double x, out double z);
            obj.X = x;
            obj.Z = z;
            obj.Facing = TransformFacing(obj.Facing, turn);
        }
    }

    public static int TransformFacing(int facing, StructureTurn turn)
    {
        int normalized = ((facing % 360) + 360) % 360;
        int result = turn switch
        {
            StructureTurn.RotateClockwise => normalized - 90,
            StructureTurn.RotateCounterClockwise => normalized + 90,
            StructureTurn.FlipX => -normalized,
            _ => 180 - normalized,
        };
        return ((result % 360) + 360) % 360;
    }

    public static BlockState TransformState(BlockState state, StructureTurn turn)
    {
        if (state.Props.Count == 0)
        {
            return state;
        }

        bool mirror = turn is StructureTurn.FlipX or StructureTurn.FlipZ;
        var props = new List<KeyValuePair<string, string>>(state.Props.Count);
        foreach (KeyValuePair<string, string> pair in state.Props)
        {
            string key = pair.Key;
            string value = pair.Value;
            switch (key)
            {
                case "facing":
                    value = MapDirection(value, turn);
                    break;
                case "axis":
                    if (turn is StructureTurn.RotateClockwise or StructureTurn.RotateCounterClockwise)
                    {
                        value = value switch { "x" => "z", "z" => "x", _ => value };
                    }

                    break;
                case "rotation":
                    value = MapRotation(value, turn);
                    break;
                case "shape":
                    if (mirror)
                    {
                        value = SwapLeftRightSuffix(value);
                    }

                    break;
                case "hinge":
                case "type":
                    if (mirror)
                    {
                        value = SwapLeftRight(value);
                    }

                    break;
                case "north":
                case "east":
                case "south":
                case "west":
                    key = MapDirection(key, turn);
                    break;
            }

            props.Add(new KeyValuePair<string, string>(key, value));
        }

        return new BlockState(state.Name, props);
    }

    private static void MapCell(
        int x, int z, int sx, int sz, StructureTurn turn, out int nx, out int nz)
    {
        switch (turn)
        {
            case StructureTurn.RotateClockwise:
                nx = sz - 1 - z;
                nz = x;
                break;
            case StructureTurn.RotateCounterClockwise:
                nx = z;
                nz = sx - 1 - x;
                break;
            case StructureTurn.FlipX:
                nx = sx - 1 - x;
                nz = z;
                break;
            default:
                nx = x;
                nz = sz - 1 - z;
                break;
        }
    }

    private static void MapPoint(
        double x, double z, int sx, int sz, StructureTurn turn, out double nx, out double nz)
    {
        switch (turn)
        {
            case StructureTurn.RotateClockwise:
                nx = sz - z;
                nz = x;
                break;
            case StructureTurn.RotateCounterClockwise:
                nx = z;
                nz = sx - x;
                break;
            case StructureTurn.FlipX:
                nx = sx - x;
                nz = z;
                break;
            default:
                nx = x;
                nz = sz - z;
                break;
        }
    }

    private static string MapDirection(string value, StructureTurn turn)
    {
        return turn switch
        {
            StructureTurn.RotateClockwise => value switch
            {
                "north" => "east",
                "east" => "south",
                "south" => "west",
                "west" => "north",
                _ => value,
            },
            StructureTurn.RotateCounterClockwise => value switch
            {
                "north" => "west",
                "west" => "south",
                "south" => "east",
                "east" => "north",
                _ => value,
            },
            StructureTurn.FlipX => value switch
            {
                "east" => "west",
                "west" => "east",
                _ => value,
            },
            _ => value switch
            {
                "north" => "south",
                "south" => "north",
                _ => value,
            },
        };
    }

    private static string MapRotation(string value, StructureTurn turn)
    {
        if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int rotation)
            || rotation < 0 || rotation > 15)
        {
            return value;
        }

        int mapped = turn switch
        {
            StructureTurn.RotateClockwise => rotation + 4,
            StructureTurn.RotateCounterClockwise => rotation + 12,
            StructureTurn.FlipX => 16 - rotation,
            _ => 8 - rotation,
        };
        return (((mapped % 16) + 16) % 16).ToString(CultureInfo.InvariantCulture);
    }

    private static string SwapLeftRight(string value) => value switch
    {
        "left" => "right",
        "right" => "left",
        _ => value,
    };

    private static string SwapLeftRightSuffix(string value)
    {
        if (value.EndsWith("_left", StringComparison.Ordinal))
        {
            return value[..^"_left".Length] + "_right";
        }

        if (value.EndsWith("_right", StringComparison.Ordinal))
        {
            return value[..^"_right".Length] + "_left";
        }

        return SwapLeftRight(value);
    }
}
