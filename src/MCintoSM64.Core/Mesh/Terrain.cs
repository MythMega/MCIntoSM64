using MCintoSM64.Core.Blocks;
using MCintoSM64.Core.Models;

namespace MCintoSM64.Core.Mesh;

/// <summary>
/// Column floor queries used by the editor, ported from
/// <c>sm64editor.terrain</c>.  A "floor" is the exposed top of a solid block
/// in block units (<c>y + 1</c>, the exporter's convention).  A column can
/// hold several floors: the ground, a platform, the roof of a cave.
/// </summary>
public static class Terrain
{
    public const double Eps = 1e-4;

    /// <summary>A spawn/teleporter needs three air cells above its floor.</summary>
    public const int MinHeadroom = 3;

    /// <summary>Top height of one solid cell: dirt_path is 15/16 high, others are full blocks.</summary>
    public static double SolidTop(Structure structure, int x, int y, int z) =>
        structure.At(x, y, z)?.Short == "dirt_path" ? BlockCatalog.PathHeight : 1.0;

    /// <summary>Every exposed solid top in that column, lowest first.</summary>
    public static List<double> FloorLevels(Structure? structure, double x, double z)
    {
        var levels = new List<double>();
        if (structure is null)
        {
            return levels;
        }

        (int sx, int sy, int sz) = structure.Size;
        int ix = (int)x;
        int iz = (int)z;
        if (ix < 0 || iz < 0 || ix >= sx || iz >= sz)
        {
            return levels;
        }

        for (int y = 0; y < sy; y++)
        {
            if (!BlockCatalog.IsSolidAt(structure, ix, y, iz))
            {
                continue;
            }

            if (y + 1 >= sy || !BlockCatalog.IsSolidAt(structure, ix, y + 1, iz))
            {
                levels.Add(y + SolidTop(structure, ix, y, iz));
            }
        }

        return levels;
    }

    /// <summary>Floor closest to <paramref name="y"/> in that column, or null.</summary>
    public static double? FloorNear(Structure? structure, double x, double z, double y)
    {
        List<double> levels = FloorLevels(structure, x, z);
        if (levels.Count == 0)
        {
            return null;
        }

        return levels.OrderBy(level => Math.Abs(level - y)).First();
    }

    /// <summary>
    /// Highest floor at or below <paramref name="y"/> in that column, or null.
    /// Used to drop an imported enemy marker onto the ground below it.
    /// </summary>
    public static double? FloorAtOrBelow(Structure? structure, double x, double z, double y)
    {
        if (structure is null)
        {
            return null;
        }

        (int sx, int sy, int sz) = structure.Size;
        int ix = (int)x;
        int iz = (int)z;
        if (ix < 0 || iz < 0 || ix >= sx || iz >= sz)
        {
            return null;
        }

        double? best = null;
        for (int cell = 0; cell < sy; cell++)
        {
            if (!BlockCatalog.IsWalkableGroundAt(structure, ix, cell, iz))
            {
                continue;
            }

            if (cell + 1 < sy && BlockCatalog.IsWalkableGroundAt(structure, ix, cell + 1, iz))
            {
                continue;
            }

            double level = cell + SolidTop(structure, ix, cell, iz);
            if (level <= y + Eps && (best is null || level > best))
            {
                best = level;
            }
        }

        return best;
    }

    /// <summary>Vertical headroom above a floor (open sky counts as unlimited).</summary>
    public static int Clearance(Structure? structure, double x, double z, double level)
    {
        if (structure is null)
        {
            return 0;
        }

        (int sx, int sy, int sz) = structure.Size;
        int ix = (int)x;
        int iz = (int)z;
        if (ix < 0 || iz < 0 || ix >= sx || iz >= sz)
        {
            return 0;
        }

        if (!HasCeiling(structure, ix, iz, level))
        {
            // above the roof/top block there is only open sky: a marker there
            // is not trapped under a low ceiling
            return 1_000_000;
        }

        int count = 0;
        // Start at the first cell strictly above the floor: a 15/16 dirt_path
        // floor must not count its own block as a ceiling.
        for (int y = Math.Max(0, (int)Math.Ceiling(level - Eps)); y < sy; y++)
        {
            if (BlockCatalog.IsSolidAt(structure, ix, y, iz))
            {
                break;
            }

            count++;
        }

        return count;
    }

    /// <summary>True when solid blocks remain above that floor (a roofed space).</summary>
    public static bool HasCeiling(Structure structure, int ix, int iz, double level)
    {
        (int _sx, int sy, int _sz) = structure.Size;
        for (int y = Math.Max(0, (int)Math.Ceiling(level - Eps)); y < sy; y++)
        {
            if (BlockCatalog.IsSolidAt(structure, ix, y, iz))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Lowest floor that has a solid ceiling above it, or null.</summary>
    public static double? CaveFloor(Structure? structure, double x, double z, int minClearance = 0)
    {
        if (structure is null)
        {
            return null;
        }

        int ix = (int)x;
        int iz = (int)z;
        (int sx, int _sy, int sz) = structure.Size;
        if (ix < 0 || iz < 0 || ix >= sx || iz >= sz)
        {
            return null;
        }

        foreach (double level in FloorLevels(structure, x, z))
        {
            if (Clearance(structure, x, z, level) < minClearance)
            {
                continue;
            }

            if (HasCeiling(structure, ix, iz, level))
            {
                return level;
            }
        }

        return null;
    }

    /// <summary>Default height for a new spawn/teleporter (cavity floor first).</summary>
    public static double? PlacementFloor(Structure? structure, double x, double z, int minClearance = MinHeadroom)
    {
        List<double> levels = FloorLevels(structure, x, z);
        if (levels.Count == 0)
        {
            return null;
        }

        foreach (double level in levels)
        {
            if (Clearance(structure, x, z, level) >= minClearance
                && HasCeiling(structure!, (int)x, (int)z, level))
            {
                return level;
            }
        }

        foreach (double level in levels)
        {
            if (Clearance(structure, x, z, level) >= minClearance)
            {
                return level;
            }
        }

        return null;
    }

    /// <summary>Height for an object placed by a click in the top view.</summary>
    public static double? ClickFloor(Structure? structure, double x, double z, int minClearance = MinHeadroom)
    {
        List<double> levels = FloorLevels(structure, x, z);
        if (levels.Count == 0)
        {
            return null;
        }

        for (int i = levels.Count - 1; i >= 0; i--)
        {
            double level = levels[i];
            if (Clearance(structure, x, z, level) >= minClearance
                && HasCeiling(structure!, (int)x, (int)z, level))
            {
                return level;
            }
        }

        for (int i = levels.Count - 1; i >= 0; i--)
        {
            double level = levels[i];
            if (Clearance(structure, x, z, level) >= minClearance)
            {
                return level;
            }
        }

        return levels[^1];
    }

    /// <summary>
    /// Nearest floor strictly above (<paramref name="direction"/> &gt; 0) or
    /// below the object.  The current floor is excluded, so the arrows always
    /// move to *another* height.
    /// </summary>
    public static double? NearestFloor(
        Structure? structure,
        double x,
        double z,
        double currentY,
        int direction,
        int minClearance = 0)
    {
        List<double> levels = FloorLevels(structure, x, z);
        if (direction > 0)
        {
            double? best = null;
            foreach (double level in levels)
            {
                if (level > currentY + Eps && Clearance(structure, x, z, level) >= minClearance
                    && (best is null || level < best))
                {
                    best = level;
                }
            }

            return best;
        }

        double? below = null;
        foreach (double level in levels)
        {
            if (level < currentY - Eps && Clearance(structure, x, z, level) >= minClearance
                && (below is null || level > below))
            {
                below = level;
            }
        }

        return below;
    }

    /// <summary>Closest floor to <paramref name="currentY"/> in either direction.</summary>
    public static double? NearestFloorAny(
        Structure? structure,
        double x,
        double z,
        double currentY,
        int minClearance = 0)
    {
        var levels = FloorLevels(structure, x, z)
            .Where(level => Clearance(structure, x, z, level) >= minClearance)
            .ToList();
        if (levels.Count == 0)
        {
            return null;
        }

        return levels.OrderBy(level => Math.Abs(level - currentY)).ThenBy(level => level).First();
    }

    /// <summary>
    /// Highest solid top inside a layer range (inclusive, <paramref name="high"/> = -1
    /// means "up to the roof").  This is the surface the top view draws, so a click
    /// in the map lands on the block the user sees, not on a floor under a roof.
    /// </summary>
    public static double? TopFloor(Structure? structure, double x, double z, int low, int high)
    {
        if (structure is null)
        {
            return null;
        }

        (int sx, int sy, int sz) = structure.Size;
        int ix = (int)Math.Floor(x);
        int iz = (int)Math.Floor(z);
        if (ix < 0 || iz < 0 || ix >= sx || iz >= sz)
        {
            return null;
        }

        int min = Math.Clamp(low, 0, Math.Max(0, sy - 1));
        int max = high < 0 ? sy - 1 : Math.Clamp(high, min, sy - 1);
        for (int y = max; y >= min; y--)
        {
            if (BlockCatalog.IsSolidAt(structure, ix, y, iz))
            {
                return y + SolidTop(structure, ix, y, iz);
            }
        }

        return null;
    }

    /// <summary>Top exposed floor of a column, used as the non-spawn fallback.</summary>
    public static double? HighestFloor(Structure? structure, double x, double z)
    {
        List<double> levels = FloorLevels(structure, x, z);
        return levels.Count > 0 ? levels[^1] : null;
    }

    /// <summary>
    /// Keep <paramref name="currentY"/> if it has headroom, otherwise find a
    /// safe floor.  Null means the column has no floor at all; callers may
    /// keep their old value in that case.
    /// </summary>
    public static double? SafeFloor(
        Structure? structure,
        double x,
        double z,
        double currentY,
        int minClearance = MinHeadroom)
    {
        if (structure is null)
        {
            return currentY;
        }

        List<double> levels = FloorLevels(structure, x, z);
        if (levels.Count == 0)
        {
            return null;
        }

        if (Clearance(structure, x, z, currentY) >= minClearance)
        {
            return currentY;
        }

        return PlacementFloor(structure, x, z, minClearance);
    }
}
