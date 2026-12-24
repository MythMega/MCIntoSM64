using MCintoSM64.Core.App;
using MCintoSM64.Core.Blocks;
using MCintoSM64.Core.Mesh;
using MCintoSM64.Core.Models;

namespace MCintoSM64.Core.Export;

/// <summary>
/// Export settings of the Paramètre window: which coin kinds are dropped to
/// the floor below them when the mod is written.
/// </summary>
public readonly record struct CoinGroundSettings(bool Blue, bool Red, bool Yellow)
{
    public bool Any => Blue || Red || Yellow;

    /// <summary>Reads the three switches saved in the shared folders.ini.</summary>
    public static CoinGroundSettings FromFolders(Folders folders) =>
        new(folders.GroundBlueCoins, folders.GroundRedCoins, folders.GroundYellowCoins);

    /// <summary>True when a placed object of this kind follows the matching switch.</summary>
    public bool Applies(string kind) => kind switch
    {
        ProjectNames.BlueCoinTrueKind or "bluecoin" => Blue,
        "redcoin" => Red,
        "coin" or "coinline" or "coincircle" => Yellow,
        _ => false,
    };
}

/// <summary>
/// Moves a coin onto the nearest floor below it at export time. A coin in the
/// air above water goes to the lowered water surface (cell top - 1/16); a coin
/// already inside a water cell is not moved. The project keeps its original
/// object positions: the exporter only adjusts the coordinates it writes.
/// Floors are read from the compiled cells, so the target mapping and the
/// shape (bottom slab 1/2, top slab/cube/stairs 1, dirt path 15/16) are the
/// same as the exported collision.
/// </summary>
public sealed class CoinGrounder
{
    private const double Epsilon = 1e-4;

    private readonly IZoneData _zone;
    private readonly IReadOnlyDictionary<(int X, int Y, int Z), Cell> _cells;
    private readonly CoinGroundSettings _settings;

    private CoinGrounder(
        IZoneData zone,
        IReadOnlyDictionary<(int X, int Y, int Z), Cell> cells,
        CoinGroundSettings settings)
    {
        _zone = zone;
        _cells = cells;
        _settings = settings;
    }

    /// <summary>Builds the cells; null when no coin kind is grounded or the zone is empty.</summary>
    public static CoinGrounder? Create(IZoneData zone, string surface, CoinGroundSettings settings) =>
        settings.Any && zone.Structure is not null
            ? new CoinGrounder(zone, ZoneCompiler.BuildCells(zone, surface), settings)
            : null;

    /// <summary>Uses cells the caller already compiled; null when no coin kind is grounded.</summary>
    public static CoinGrounder? Create(
        IZoneData zone,
        IReadOnlyDictionary<(int X, int Y, int Z), Cell> cells,
        CoinGroundSettings settings) =>
        settings.Any && zone.Structure is not null
            ? new CoinGrounder(zone, cells, settings)
            : null;

    /// <summary>True when the object kind follows one of the enabled switches.</summary>
    public bool Applies(string kind) => _settings.Applies(kind);

    /// <summary>True when the point is inside a water cell (waterlogged blocks included).</summary>
    public bool InWater(double x, double y, double z)
    {
        Structure? structure = _zone.Structure;
        if (structure is null)
        {
            return false;
        }

        int ix = (int)Math.Floor(x);
        int iz = (int)Math.Floor(z);
        for (int cy = 0; cy < structure.Size.Y; cy++)
        {
            if (!_cells.TryGetValue((ix, cy, iz), out Cell? cell) || !ZoneCompiler.IsWater(cell))
            {
                continue;
            }

            double top = cy + 1.0 - ZoneCompiler.WaterSurfaceDrop;
            if (y >= cy - Epsilon && y <= top + Epsilon)
            {
                return true;
            }
        }

        return false;
    }

    public double GroundY(string kind, double x, double y, double z)
    {
        Structure? structure = _zone.Structure;
        if (structure is null || !_settings.Applies(kind) || InWater(x, y, z))
        {
            // the coin is already in the water: leave it where it is
            return y;
        }

        int ix = (int)Math.Floor(x);
        int iz = (int)Math.Floor(z);
        double? waterSurface = null;
        double? ground = null;
        for (int cy = 0; cy < structure.Size.Y; cy++)
        {
            if (!_cells.TryGetValue((ix, cy, iz), out Cell? cell))
            {
                continue;
            }

            if (ZoneCompiler.IsWater(cell))
            {
                double top = cy + 1.0 - ZoneCompiler.WaterSurfaceDrop;
                if (top <= y + Epsilon && (waterSurface is null || top > waterSurface))
                {
                    waterSurface = top;
                }
            }

            if (TryGroundTop(cell, cy, out double solidTop)
                && solidTop <= y + Epsilon
                && (ground is null || solidTop > ground))
            {
                ground = solidTop;
            }
        }

        double? best = ground;
        if (waterSurface is double surface && (best is null || surface > best))
        {
            best = surface;
        }

        return best ?? y;
    }

    /// <summary>Top of a cell the coin can rest on, in block units, or false when it has no floor.</summary>
    private static bool TryGroundTop(Cell cell, int y, out double top)
    {
        top = 0;
        if (BlockCatalog.WaterBlocks.Contains(cell.Block)
            || BlockCatalog.WaterPlantBlocks.Contains(cell.Block))
        {
            return false;
        }

        switch (cell.Shape)
        {
            case "cross":
            case "torch":
            case "wall_torch":
                // no collision: not a floor
                return false;
            case "slab_bottom":
                top = y + 0.5;
                return true;
            case "path":
                top = y + BlockCatalog.PathHeight;
                return true;
            case "cube":
                top = y + (cell.Block == "dirt_path" ? BlockCatalog.PathHeight : 1.0);
                return true;
            default:
                // slab_top is flush with the cell top; stairs, stairslope and
                // slope reach the cell top at their highest point
                top = y + 1.0;
                return true;
        }
    }
}
