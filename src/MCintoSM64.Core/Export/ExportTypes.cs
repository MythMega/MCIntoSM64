using MCintoSM64.Core.Models;

namespace MCintoSM64.Core.Export;

/// <summary>One water volume: a merged top plane, in blocks.</summary>
public readonly record struct WaterBox(int X1, int Z1, int X2, int Z2, int Y);

/// <summary>
/// One vertical water segment of an override column, in blocks: the bottom
/// water cell (inclusive) and the water level (top, exclusive).
/// </summary>
public readonly record struct WaterSegment(int Bottom, int Level);

/// <summary>
/// Merged block columns where the 2D engine water box gives the wrong level
/// at some height: a lake column above a dry room or above a lower pool. The
/// Lua hook picks the segment at the local player's height.
/// </summary>
public sealed record WaterOverride(int X1, int Z1, int X2, int Z2, IReadOnlyList<WaterSegment> Segments);

/// <summary>One mesh chunk and its placement in the level (blocks).</summary>
public readonly record struct ChunkInfo(
    string Name, int X, int Y, int Z, bool Opaque, bool Cutout, bool Blend);

/// <summary>A real level object written as an <c>OBJECT(...)</c> command.</summary>
public sealed record LevelObject(
    string Model,
    string Bhv,
    int X,
    int Y,
    int Z,
    int Yaw = 0,
    uint Beh = 0);

/// <summary>
/// A teleporter trigger and the index of its destination zone. A vanilla
/// target (a replaced course or the hub) becomes an engine warp object and a
/// WARP_NODE; a new level keeps the Lua trigger because its number is only
/// known at runtime.
/// </summary>
public readonly record struct WarpInfo(
    int X, int Y, int Z, int Target, string Model = "MODEL_NONE", bool Pipe = false,
    bool Vanilla = false, string TargetLevel = "0", int Yaw = 0, int Node = 0,
    PlacedObject? Source = null, int TargetArea = 1);

/// <summary>A hub spawn point and the node a replaced course returns to.</summary>
/// <param name="Yaw">Spawn yaw in SM64 angle units (0x10000 = 360 degrees).</param>
/// <param name="Area">Engine area number of the hub section that holds the marker (1 = first).</param>
public readonly record struct HubEntry(int Node, int X, int Y, int Z, int Yaw, int Area = 1);

/// <summary>
/// One area of a level script: its engine area number (1..15), spawn, warps,
/// objects, hub-return node and the hub-entry markers this area holds.
/// </summary>
public sealed record AreaScriptData(
    int AreaNumber,
    (int X, int Y, int Z, int Yaw) Spawn,
    IReadOnlyList<WarpInfo> Warps,
    IReadOnlyList<LevelObject> Objects,
    int HubEntryNode = 0x0A,
    int ExitHubArea = 1,
    IReadOnlyList<HubEntry>? HubEntries = null);

/// <summary>How the level paints its background.</summary>
public sealed record SkyboxBackground(string? EnumName = null, ushort? Color = null, string? PtrList = null);

/// <summary>
/// Fast64-style C sources for custom SM64 levels. Pure text emitters: the
/// engine compiles them at load time (<c>dynos_generate_mod_pack</c>), so the
/// editor never writes DynOS binaries.
/// </summary>
public static partial class LevelCExporter
{
    public const int S16Min = -32768;
    public const int S16Max = 32767;

    /// <summary>Quads per triangle display list.</summary>
    public const int ChunkQuads = 256;

    /// <summary>gsSPVertex uploads at most 32 vertices.</summary>
    public const int VertexBatch = 32;

    /// <summary>N64 UV fixed point: 32 units per texel.</summary>
    public const int Texel = 32;

    /// <summary>
    /// A face's UVs do not fit in the signed 16-bit vertex range for its
    /// texture. The exporter catches it, halves that texture and retries.
    /// </summary>
    public sealed class TextureUvOverflowException : InvalidOperationException
    {
        public TextureUvOverflowException(string texture, string chunk, char axis, int value)
            : base($"texture '{texture}' {axis} {value} is outside the signed 16-bit vertex range: " +
                   "lower the scale or split the build (SM64 vertices are s16)")
        {
            Texture = texture;
            Chunk = chunk;
            Axis = axis;
            Value = value;
        }

        public string Texture { get; }

        public string Chunk { get; }

        public char Axis { get; }

        public int Value { get; }
    }
}
