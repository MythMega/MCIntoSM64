using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using MCintoSM64.App.Rendering;
using MCintoSM64.App.Services;
using MCintoSM64.Core.Blocks;
using MCintoSM64.Core.Mesh;
using MCintoSM64.Core.Models;

namespace MCintoSM64.App.Views;

/// <summary>
/// Top-down view of one zone: the build map plus draggable object markers.
///
/// Behaviour mirrors <c>sm64editor/ui/topview.py</c>:
/// left drag on a marker moves it (0.25 block step), Shift + left drag moves
/// the whole build, middle/right drag pans, the wheel zooms around the cursor.
/// A small elevation strip on the right shows the active layer cut.
/// </summary>
public sealed class TopViewControl : Control
{
    private const double Snap = 0.25;
    private const int MarkerHitRadius = 12;

    private static readonly IBrush BackgroundBrush = new SolidColorBrush(Color.Parse("#171b22"));
    private static readonly IBrush GridBrush = new SolidColorBrush(Color.Parse("#2a3242"));
    private static readonly IBrush GridMajorBrush = new SolidColorBrush(Color.Parse("#39445a"));
    private static readonly IBrush OutlineBrush = new SolidColorBrush(Color.Parse("#4b5563"));
    private static readonly IBrush PanelBrush = new SolidColorBrush(Color.Parse("#10151d"));
    private static readonly IBrush HintBrush = new SolidColorBrush(Color.Parse("#67707f"));

    private static readonly IBrush LabelBrush = new SolidColorBrush(Color.Parse("#cbd5e1"));
    private static readonly IBrush CutLineBrush = new SolidColorBrush(Color.Parse("#d97706"));
    private static readonly IPen OutlinePen = new Pen(OutlineBrush, 1, new DashStyle(new double[] { 4, 4 }, 0));
    private static readonly IPen CutLinePen = new Pen(CutLineBrush, 2);
    private static readonly IPen MarkerPen = new Pen(new SolidColorBrush(Color.Parse("#0b0e13")), 1);
    private static readonly IPen SelectedPen = new Pen(Brushes.White, 2);
    private static readonly IPen SpotRingPen = new Pen(new SolidColorBrush(Color.Parse("#fca5a5")), 1,
        new DashStyle(new double[] { 3, 2 }, 0));
    private static readonly IPen SecretRingPen = new Pen(new SolidColorBrush(Color.Parse("#c4b5fd")), 1,
        new DashStyle(new double[] { 3, 2 }, 0));
    private static readonly IBrush FacingBrush = Brushes.White;

    /// <summary>Kind -> (colour, letter) of the marker, same palette as the Python editor.</summary>
    private static readonly Dictionary<string, (Color Colour, string Letter)> KindStyle = new(StringComparer.Ordinal)
    {
        ["spawn"] = (Color.Parse("#22c55e"), "S"),
        ["coin"] = (Color.Parse("#fbbf24"), "C"),
        ["coincircle"] = (Color.Parse("#facc15"), "o"),
        ["coinline"] = (Color.Parse("#fbbf24"), "-"),
        ["redcoin"] = (Color.Parse("#ef4444"), "R"),
        ["star"] = (Color.Parse("#fde047"), "*"),
        ["starbox"] = (Color.Parse("#f59e0b"), "B"),
        ["coinbox"] = (Color.Parse("#eab308"), "P"),
        ["shellbox"] = (Color.Parse("#22c55e"), "C"),
        ["lifebox"] = (Color.Parse("#4ade80"), "V"),
        ["redstar"] = (Color.Parse("#dc2626"), "*"),
        [ProjectNames.RedstarSpotKind] = (Color.Parse("#fca5a5"), "+"),
        ["secret"] = (Color.Parse("#8b5cf6"), "?"),
        [ProjectNames.SecretSpotKind] = (Color.Parse("#c4b5fd"), "+"),
        ["shell"] = (Color.Parse("#16a34a"), "K"),
        ["oneup"] = (Color.Parse("#86efac"), "1"),
        ["heart"] = (Color.Parse("#f472b6"), "H"),
        ["goomba"] = (Color.Parse("#b45309"), "G"),
        ["koopa"] = (Color.Parse("#15803d"), "K"),
        ["bobomb"] = (Color.Parse("#475569"), "B"),
        ["spindrift"] = (Color.Parse("#a5b4fc"), "s"),
        ["scuttlebug"] = (Color.Parse("#65a30d"), "c"),
        ["snufit"] = (Color.Parse("#94a3b8"), "n"),
        ["thwomp"] = (Color.Parse("#64748b"), "W"),
        ["heaveho"] = (Color.Parse("#0ea5e9"), "H"),
        ["flyguy"] = (Color.Parse("#f97316"), "F"),
        ["piranha"] = (Color.Parse("#dc2626"), "P"),
        ["boo"] = (Color.Parse("#e2e8f0"), "O"),
        ["amp"] = (Color.Parse("#06b6d4"), "A"),
        ["bulletbill"] = (Color.Parse("#334155"), "M"),
        ["chuckya"] = (Color.Parse("#7c3aed"), "Y"),
        ["spiny"] = (Color.Parse("#f59e0b"), "I"),
        ["montymole"] = (Color.Parse("#92400e"), "N"),
        ["flame"] = (Color.Parse("#fb923c"), "f"),
        ["blueflame"] = (Color.Parse("#60a5fa"), "f"),
        ["bluecoin"] = (Color.Parse("#38bdf8"), "b"),
        [ProjectNames.BlueCoinTrueKind] = (Color.Parse("#0ea5e9"), "5"),
        ["blueswitch"] = (Color.Parse("#0284c7"), "S"),
        [ProjectNames.SignKind] = (Color.Parse("#a16207"), "E"),
        ["teleporter"] = (Color.Parse("#a855f7"), "T"),
        [ProjectNames.WarpPipeKind] = (Color.Parse("#22c55e"), "U"),
        [ProjectNames.SecretTpKind] = (Color.Parse("#a855f7"), "t"),
        ["whomp"] = (Color.Parse("#78716c"), "W"),
        ["giantgoomba"] = (Color.Parse("#7c2d12"), "G"),
        ["snowman"] = (Color.Parse("#bae6fd"), "S"),
        ["mri"] = (Color.Parse("#f8fafc"), "i"),
        ["swoop"] = (Color.Parse("#818cf8"), "v"),
        ["bully"] = (Color.Parse("#1e40af"), "U"),
        ["pokey"] = (Color.Parse("#ca8a04"), "Y"),
        ["moneybag"] = (Color.Parse("#b45309"), "$"),
        ["skeeter"] = (Color.Parse("#0284c7"), "k"),
        ["bigbobomb"] = (Color.Parse("#1f2937"), "B"),
        ["whompking"] = (Color.Parse("#57534e"), "K"),
        ["bigboo"] = (Color.Parse("#f1f5f9"), "O"),
        ["bigmri"] = (Color.Parse("#e2e8f0"), "I"),
        ["bigbully"] = (Color.Parse("#1d4ed8"), "L"),
        ["eyerok"] = (Color.Parse("#d6bcfa"), "E"),
        ["bigchillbully"] = (Color.Parse("#7dd3fc"), "C"),
        ["blizzard"] = (Color.Parse("#93c5fd"), "M"),
        ["chillbully"] = (Color.Parse("#38bdf8"), "c"),
        ["fireball"] = (Color.Parse("#f97316"), "o"),
        ["crate"] = (Color.Parse("#a16207"), "#"),
        ["stake"] = (Color.Parse("#713f12"), "|"),
        ["tree"] = (Color.Parse("#166534"), "T"),
        ["redblock"] = (Color.Parse("#dc2626"), "R"),
        ["greenblock"] = (Color.Parse("#16a34a"), "G"),
        ["blueblock"] = (Color.Parse("#2563eb"), "B"),
    };

    /// <summary>Fallback colours for a textureless preview (block id -> approximate colour).</summary>
    private static readonly Dictionary<string, Color> KnownColours = new(StringComparer.Ordinal)
    {
        ["stone"] = Color.Parse("#7f7f7f"),
        ["smooth_stone"] = Color.Parse("#9d9d9d"),
        ["cobblestone"] = Color.Parse("#6f6f6f"),
        ["dirt"] = Color.Parse("#79553a"),
        ["grass_block"] = Color.Parse("#6a9b35"),
        ["sand"] = Color.Parse("#dbd0a0"),
        ["gravel"] = Color.Parse("#847f7c"),
        ["stone_bricks"] = Color.Parse("#797979"),
        ["bricks"] = Color.Parse("#96604a"),
        ["oak_planks"] = Color.Parse("#b08a53"),
        ["oak_log"] = Color.Parse("#6b5334"),
        ["oak_leaves"] = Color.Parse("#4a7a2b"),
        ["glass"] = Color.Parse("#a9d5d8"),
        ["sandstone"] = Color.Parse("#d6cb9c"),
        ["snow_block"] = Color.Parse("#f0f5f5"),
        ["ice"] = Color.Parse("#a3c6f2"),
        ["water"] = Color.Parse("#3b6fd4"),
        ["lava"] = Color.Parse("#d45b18"),
        ["netherrack"] = Color.Parse("#6f2b2b"),
        ["obsidian"] = Color.Parse("#1a1129"),
        ["white_wool"] = Color.Parse("#e9ecec"),
        ["black_wool"] = Color.Parse("#222527"),
        ["red_wool"] = Color.Parse("#a02722"),
        ["blue_wool"] = Color.Parse("#35399d"),
        ["yellow_wool"] = Color.Parse("#f7d443"),
        ["green_wool"] = Color.Parse("#546d18"),
    };

    private readonly List<Run> _runs = new();
    private readonly List<(int Y, Color Colour)> _profileRows = new();
    private readonly Dictionary<uint, IBrush> _brushCache = new();

    private Structure? _structure;
    private IReadOnlyList<PlacedObject> _objects = Array.Empty<PlacedObject>();
    private int _layerMin;
    private int _layerMax = -1;
    private bool _footprintDirty = true;
    private double _zoom = 6.0;
    private double _centerX;
    private double _centerZ;
    private int _selectedIndex = -1;

    // drag state
    private int _dragMarker = -1;
    private double _grabDx;
    private double _grabDz;
    private double _lastWorldX;
    private double _lastWorldZ;

    public TopViewControl()
    {
        Focusable = true;
        ClipToBounds = true;
    }

    /// <summary>Colour of one block short name, or null when the block is not rendered.</summary>
    public Func<string, (byte R, byte G, byte B)?>? ColourForBlock { get; set; }

    public bool ShowGrid { get; set; } = true;

    public bool ShowCutProfile { get; set; } = true;

    public IReadOnlyList<PlacedObject> Objects => _objects;

    public Structure? Structure => _structure;

    public int LayerMin => _layerMin;

    /// <summary>-1 = no upper cut.</summary>
    public int LayerMax => _layerMax;

    public int SelectedIndex => _selectedIndex;

    public double Zoom
    {
        get => _zoom;
        set
        {
            _zoom = Math.Clamp(value, 0.4, 60.0);
            InvalidateVisual();
        }
    }

    public double CenterX => _centerX;

    public double CenterZ => _centerZ;

    /// <summary>Raised while a marker is dragged: object index and its new local position.</summary>
    public event Action<int, double, double>? MarkerDragged;

    /// <summary>Raised on a marker click (or -1 when the click hits nothing).</summary>
    public event Action<int>? MarkerSelected;

    /// <summary>Raised once when a marker drag starts, so the caller can snapshot its objects.</summary>
    public event Action<int>? MarkerDragStarted;

    /// <summary>Raised on a left click while a placement tool is armed: kind, x, z.</summary>
    public event Action<string, double, double>? PlacementRequested;

    /// <summary>Kind armed for click-to-place, or null when the map only selects.</summary>
    public string? ToolKind { get; private set; }

    public void SetTool(string? kind)
    {
        ToolKind = string.IsNullOrEmpty(kind) ? null : kind;
        InvalidateVisual();
    }

    /// <summary>Show a zone: its structure and its objects.</summary>
    public void SetScene(
        Structure? structure,
        IReadOnlyList<PlacedObject>? objects)
    {
        _structure = structure;
        _objects = objects ?? Array.Empty<PlacedObject>();
        _selectedIndex = -1;
        _footprintDirty = true;
        Fit();
    }

    /// <summary>Re-read the objects only (after placing, deleting or undo).</summary>
    public void SetObjects(IReadOnlyList<PlacedObject>? objects)
    {
        _objects = objects ?? Array.Empty<PlacedObject>();
        InvalidateVisual();
    }

    public void SetSelected(int index)
    {
        _selectedIndex = index;
        InvalidateVisual();
    }

    /// <summary>Inclusive block layers: low..high, high = -1 shows everything above low.</summary>
    public void SetLayerRange(int low, int? high)
    {
        int sy = _structure?.Size.Y ?? 1;
        int normalizedLow = Math.Max(0, Math.Min(sy - 1, low));
        int normalizedHigh = high is null ? -1 : Math.Max(normalizedLow, Math.Min(sy - 1, high.Value));
        if (normalizedLow == _layerMin && normalizedHigh == _layerMax)
        {
            return;
        }

        _layerMin = normalizedLow;
        _layerMax = normalizedHigh;
        _footprintDirty = true;
        InvalidateVisual();
    }

    /// <summary>Frame the whole build in the control.</summary>
    public void Fit()
    {
        double width = Math.Max(120, Bounds.Width);
        double height = Math.Max(120, Bounds.Height);
        if (_structure is null)
        {
            _centerX = 0;
            _centerZ = 0;
            _zoom = 6.0;
            InvalidateVisual();
            return;
        }

        (int sx, _, int sz) = _structure.Size;
        _centerX = sx / 2.0;
        _centerZ = sz / 2.0;
        _zoom = Math.Clamp(Math.Min(width / Math.Max(1.0, sx + 3), height / Math.Max(1.0, sz + 3)), 0.6, 60.0);
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        double width = Math.Max(120, Bounds.Width);
        double height = Math.Max(120, Bounds.Height);
        context.FillRectangle(BackgroundBrush, new Rect(0, 0, width, height));

        if (ShowGrid)
        {
            DrawGrid(context, width, height);
        }

        if (_structure is null)
        {
            DrawText(context, "Aucune structure", new Point(width / 2, height / 2), 12, HintBrush, centered: true);
            DrawMarkers(context);
            return;
        }

        DrawFootprint(context);
        DrawBounds(context);
        if (ToolKind is { } active)
        {
            DrawText(context, $"Outil : {active} — clic pour placer", new Point(8, 8), 12, LabelBrush);
        }

        if (ShowCutProfile)
        {
            DrawCutProfile(context, width, height);
        }

        DrawMarkers(context);
    }

    // -- projection ------------------------------------------------------

    private (double X, double Y) WorldToScreen(double x, double z)
    {
        double width = Math.Max(120, Bounds.Width);
        double height = Math.Max(120, Bounds.Height);
        return (width / 2 + ((x - _centerX) * _zoom), height / 2 + ((z - _centerZ) * _zoom));
    }

    private (double X, double Z) ScreenToWorld(double sx, double sy)
    {
        double width = Math.Max(120, Bounds.Width);
        double height = Math.Max(120, Bounds.Height);
        return (_centerX + ((sx - width / 2) / _zoom), _centerZ + ((sy - height / 2) / _zoom));
    }

    private void DrawGrid(DrawingContext context, double width, double height)
    {
        int step = 1;
        while (step * _zoom < 7)
        {
            step *= 2;
        }

        (double wx0, double wz0) = ScreenToWorld(0, 0);
        (double wx1, double wz1) = ScreenToWorld(width, height);
        int x0 = (int)Math.Floor(wx0) - 1;
        int x1 = (int)Math.Ceiling(wx1) + 2;
        int z0 = (int)Math.Floor(wz0) - 1;
        int z1 = (int)Math.Ceiling(wz1) + 2;

        for (int gx = x0 - Mod(x0, step); gx <= x1; gx += step)
        {
            double sx = WorldToScreen(gx, 0).X;
            context.DrawLine(new Pen(gx % 8 == 0 ? GridMajorBrush : GridBrush, 1),
                new Point(sx, 0), new Point(sx, height));
        }

        for (int gz = z0 - Mod(z0, step); gz <= z1; gz += step)
        {
            double sy = WorldToScreen(0, gz).Y;
            context.DrawLine(new Pen(gz % 8 == 0 ? GridMajorBrush : GridBrush, 1),
                new Point(0, sy), new Point(width, sy));
        }
    }

    private static int Mod(int value, int divisor) => ((value % divisor) + divisor) % divisor;

    private IBrush BrushFor(Color colour)
    {
        uint key = ((uint)colour.R << 16) | ((uint)colour.G << 8) | colour.B;
        if (!_brushCache.TryGetValue(key, out IBrush? brush))
        {
            brush = new SolidColorBrush(colour);
            _brushCache[key] = brush;
        }

        return brush;
    }

    // -- footprint -------------------------------------------------------

    /// <summary>Force the map to be rebuilt on the next frame (colour lookup changed).</summary>
    public void InvalidateFootprint()
    {
        _footprintDirty = true;
        InvalidateVisual();
    }

    private void RebuildFootprint()
    {
        _runs.Clear();
        _profileRows.Clear();
        _footprintDirty = false;
        if (_structure is null)
        {
            return;
        }

        (int sx, int sy, int sz) = _structure.Size;
        int low = Math.Clamp(_layerMin, 0, Math.Max(0, sy - 1));
        int high = _layerMax < 0 ? sy - 1 : Math.Clamp(_layerMax, low, sy - 1);
        var rowColours = new Color?[sx];

        for (int z = 0; z < sz; z++)
        {
            Array.Clear(rowColours);
            for (int x = 0; x < sx; x++)
            {
                BlockState? top = null;
                for (int y = high; y >= low; y--)
                {
                    BlockState? state = _structure.At(x, y, z);
                    if (state is not null && !state.IsAir)
                    {
                        top = state;
                        break;
                    }
                }

                if (top is null)
                {
                    continue;
                }

                Color? colour = ColourOf(top.Short);
                if (colour is null)
                {
                    continue;   // mapped to "none": collision only, no footprint
                }

                // A top-down map cannot show the removed bottom layers, so a
                // column whose lower part is cut is tinted amber: raising the
                // lower handle visibly changes the map (cutaway feedback).
                if (low > 0 && HasRenderedBlockBelow(x, z, low))
                {
                    colour = Color.FromRgb(
                        (byte)((colour.Value.R * 0.55) + (217 * 0.45)),
                        (byte)((colour.Value.G * 0.55) + (119 * 0.45)),
                        (byte)((colour.Value.B * 0.55) + (6 * 0.45)));
                }

                rowColours[x] = colour;
            }

            // merge equal colours along X: one rectangle per run, not per block
            int runStart = 0;
            while (runStart < sx)
            {
                Color? colour = rowColours[runStart];
                int runEnd = runStart + 1;
                while (runEnd < sx && rowColours[runEnd].Equals(colour))
                {
                    runEnd++;
                }

                if (colour is not null)
                {
                    _runs.Add(new Run(runStart, runEnd, z, colour.Value));
                }

                runStart = runEnd;
            }
        }

        BuildProfileRows();
    }

    private bool HasRenderedBlockBelow(int x, int z, int low)
    {
        if (_structure is null)
        {
            return false;
        }

        for (int y = 0; y < low; y++)
        {
            BlockState? state = _structure.At(x, y, z);
            if (state is null || state.IsAir)
            {
                continue;
            }

            if (ColourOf(state.Short) is not null)
            {
                return true;
            }
        }

        return false;
    }

    private Color? ColourOf(string shortName)
    {
        if (ColourForBlock is not null)
        {
            (byte R, byte G, byte B)? custom = ColourForBlock(shortName);
            if (custom is not null)
            {
                return Color.FromRgb(custom.Value.R, custom.Value.G, custom.Value.B);
            }
        }

        if (KnownColours.TryGetValue(shortName, out Color known))
        {
            return known;
        }

        // Stable pseudo-colour so two different unknown blocks stay distinct.
        int hash = StringComparer.Ordinal.GetHashCode(shortName) & 0x7FFFFFFF;
        byte r = (byte)(96 + (hash % 120));
        byte g = (byte)(96 + ((hash / 7) % 120));
        byte b = (byte)(96 + ((hash / 13) % 120));
        return Color.FromRgb(r, g, b);
    }

    private void DrawFootprint(DrawingContext context)
    {
        if (_footprintDirty)
        {
            RebuildFootprint();
        }

        foreach (Run run in _runs)
        {
            double x0 = run.X0;
            double z0 = run.Z;
            double x1 = run.X1;
            double z1 = z0 + 1;
            (double sx0, double sy0) = WorldToScreen(x0, z0);
            (double sx1, double sy1) = WorldToScreen(x1, z1);
            var rect = new Rect(
                Math.Floor(sx0),
                Math.Floor(sy0),
                Math.Max(1, Math.Ceiling(sx1) - Math.Floor(sx0)),
                Math.Max(1, Math.Ceiling(sy1) - Math.Floor(sy0)));
            context.FillRectangle(BrushFor(run.Colour), rect);
        }
    }

    private void DrawBounds(DrawingContext context)
    {
        if (_structure is null)
        {
            return;
        }

        (int sx, _, int sz) = _structure.Size;
        (double left, double top) = WorldToScreen(0, 0);
        (double right, double bottom) = WorldToScreen(sx, sz);
        context.DrawRectangle(null, OutlinePen, new Rect(left, top, right - left, bottom - top));
    }

    // -- cut profile -----------------------------------------------------

    /// <summary>Busiest column: gives the elevation strip the most layers to show.</summary>
    private (int X, int Z)? ProfileColumn()
    {
        if (_structure is null)
        {
            return null;
        }

        (int sx, int sy, int sz) = _structure.Size;
        (int X, int Z) best = (0, 0);
        int bestCount = -1;
        for (int x = 0; x < sx; x++)
        {
            for (int z = 0; z < sz; z++)
            {
                int count = 0;
                for (int y = 0; y < sy; y++)
                {
                    if (BlockCatalog.IsSolidAt(_structure, x, y, z))
                    {
                        count++;
                    }
                }

                if (count > bestCount)
                {
                    best = (x, z);
                    bestCount = count;
                }
            }
        }

        return best;
    }

    private void BuildProfileRows()
    {
        if (_structure is null)
        {
            return;
        }

        (int X, int Z)? maybeColumn = ProfileColumn();
        if (maybeColumn is null)
        {
            return;
        }

        (int X, int Z) column = maybeColumn.Value;

        int sy = _structure.Size.Y;
        int low = Math.Clamp(_layerMin, 0, Math.Max(0, sy - 1));
        int high = _layerMax < 0 ? sy - 1 : Math.Clamp(_layerMax, low, sy - 1);
        for (int y = high; y >= low; y--)
        {
            BlockState? state = _structure.At(column.X, y, column.Z);
            if (state is null || state.IsAir)
            {
                continue;
            }

            Color? colour = ColourOf(state.Short);
            if (colour is null)
            {
                continue;
            }

            _profileRows.Add((y, colour.Value));
        }
    }

    private void DrawCutProfile(DrawingContext context, double width, double height)
    {
        if (_structure is null || _profileRows.Count == 0)
        {
            return;
        }

        int sy = _structure.Size.Y;
        int low = Math.Clamp(_layerMin, 0, Math.Max(0, sy - 1));
        const double panelWidth = 56;
        double panelHeight = Math.Min(Math.Max(80, height - 48), (Math.Max(1, sy) * 9) + 16);
        double x0 = Math.Max(4, width - panelWidth - 8);
        const double y0 = 28;
        context.FillRectangle(PanelBrush, new Rect(x0, y0, panelWidth, panelHeight));
        context.DrawRectangle(null, new Pen(OutlineBrush, 1), new Rect(x0, y0, panelWidth, panelHeight));
        DrawText(context, "COUPE", new Point(x0 + (panelWidth / 2), y0 + 8), 7, LabelBrush, centered: true);

        double rowHeight = Math.Max(2.0, Math.Min(8.0, (panelHeight - 22.0) / Math.Max(1, sy)));
        double stackBottom = y0 + panelHeight - 6;
        foreach ((int y, Color colour) in _profileRows)
        {
            double ry = stackBottom - ((y - low + 1) * rowHeight);
            context.FillRectangle(BrushFor(colour), new Rect(x0 + 5, ry, panelWidth - 10, rowHeight));
            context.DrawRectangle(null, new Pen(new SolidColorBrush(Color.Parse("#0b0e13")), 1),
                new Rect(x0 + 5, ry, panelWidth - 10, rowHeight));
        }

        if (low > 0)
        {
            double cutY = stackBottom - (low * rowHeight);
            context.DrawLine(CutLinePen, new Point(x0 + 2, cutY), new Point(x0 + panelWidth - 2, cutY));
        }
    }

    // -- markers ---------------------------------------------------------

    private IEnumerable<(int Index, PlacedObject Obj)> VisibleObjects()
    {
        for (int i = 0; i < _objects.Count; i++)
        {
            PlacedObject obj = _objects[i];
            if (IconVisibility.IsVisible(obj.Kind))
            {
                yield return (i, obj);
            }
        }
    }

    private void DrawMarkers(DrawingContext context)
    {
        foreach ((int index, PlacedObject obj) in VisibleObjects())
        {
            (double px, double py) = WorldToScreen(obj.X, obj.Z);
            (Color colour, string letter) = KindStyle.GetValueOrDefault(obj.Kind, (Colors.White, "?"));
            if (ProjectNames.IsWarp(obj.Kind))
            {
                // the marker shows the destination zone, 1-based
                letter = obj.Target >= 0 ? (obj.Target + 1).ToString(CultureInfo.InvariantCulture) : "T";
            }

            bool selected = index == _selectedIndex;
            double radius = selected ? 12 : 10;
            var center = new Point(px, py);
            // the same tile as the 3D overlay and the palettes
            double side = selected ? 22.0 : 18.0;
            var tile = new Rect(Math.Round(px - (side / 2)), Math.Round(py - (side / 2)), side, side);
            IconTile.Draw(context, tile, obj.Kind, letter, colour, selected ? SelectedPen : MarkerPen);

            if (obj.Kind == ProjectNames.RedstarSpotKind || obj.Kind == ProjectNames.SecretSpotKind)
            {
                context.DrawEllipse(null,
                    obj.Kind == ProjectNames.RedstarSpotKind ? SpotRingPen : SecretRingPen,
                    center, radius + 4, radius + 4);
            }

            // a small tick shows where the object looks: yaw 0 = +Z (down), 90 = +X (east)
            if (obj.Facing % 360 != 0 || ProjectNames.RotatableKinds.Contains(obj.Kind))
            {
                double angle = (obj.Facing % 360) * Math.PI / 180.0;
                var tip = new Point(px + (Math.Sin(angle) * (radius + 7)), py + (Math.Cos(angle) * (radius + 7)));
                // start at the edge, so the tick never crosses the icon
                var start = new Point(px + (Math.Sin(angle) * radius), py + (Math.Cos(angle) * radius));
                context.DrawLine(new Pen(FacingBrush, 2), start, tip);
                context.DrawEllipse(FacingBrush, null, tip, 2.2, 2.2);
            }
        }
    }

    private int HitTest(Point screen)
    {
        int best = -1;
        double bestDistance = MarkerHitRadius;
        foreach ((int index, PlacedObject obj) in VisibleObjects())
        {
            (double px, double py) = WorldToScreen(obj.X, obj.Z);
            double distance = Math.Sqrt(((px - screen.X) * (px - screen.X)) + ((py - screen.Y) * (py - screen.Y)));
            if (distance < bestDistance)
            {
                best = index;
                bestDistance = distance;
            }
        }

        return best;
    }

    // -- input -----------------------------------------------------------

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        Point point = e.GetPosition(this);
        PointerPoint properties = e.GetCurrentPoint(this);

        if (properties.Properties.IsMiddleButtonPressed || properties.Properties.IsRightButtonPressed)
        {
            _dragMarker = -2;              // -2 = panning
            _lastWorldX = point.X;
            _lastWorldZ = point.Y;
            e.Pointer.Capture(this);
            return;
        }

        // armed tool: a left click drops the picked kind on the visible floor
        if (ToolKind is { } tool)
        {
            (double toolX, double toolZ) = ScreenToWorld(point.X, point.Y);
            PlacementRequested?.Invoke(tool, SnapValue(toolX), SnapValue(toolZ));
            return;
        }

        int hit = HitTest(point);
        if (hit >= 0)
        {
            _selectedIndex = hit;
            (double wx, double wz) = ScreenToWorld(point.X, point.Y);
            _grabDx = wx - _objects[hit].X;
            _grabDz = wz - _objects[hit].Z;
            _dragMarker = hit;
            MarkerDragStarted?.Invoke(hit);
            MarkerSelected?.Invoke(hit);
            InvalidateVisual();
            e.Pointer.Capture(this);
            return;
        }

        if (_selectedIndex != -1)
        {
            _selectedIndex = -1;
            MarkerSelected?.Invoke(-1);
            InvalidateVisual();
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        Point point = e.GetPosition(this);
        if (_dragMarker == -2)
        {
            // middle/right drag: pan
            _centerX -= (point.X - _lastWorldX) / _zoom;
            _centerZ -= (point.Y - _lastWorldZ) / _zoom;
            _lastWorldX = point.X;
            _lastWorldZ = point.Y;
            InvalidateVisual();
            return;
        }

        if (_dragMarker >= 0 && _dragMarker < _objects.Count)
        {
            PlacedObject obj = _objects[_dragMarker];
            (double wx, double wz) = ScreenToWorld(point.X, point.Y);
            double newX = SnapValue(wx - _grabDx);
            double newZ = SnapValue(wz - _grabDz);
            if (ProjectNames.MarkerKinds.Contains(obj.Kind))
            {
                // keep the marker on a safe floor of the new column, and refuse
                // the move instead of leaving it inside the rock
                if (newX < 0 || newZ < 0)
                {
                    return;
                }

                double? floor = Terrain.NearestFloorAny(_structure, newX, newZ, obj.Y, 3);
                if (floor is null)
                {
                    return;
                }

                obj.Y = floor.Value;
            }

            obj.X = newX;
            obj.Z = newZ;
            MarkerDragged?.Invoke(_dragMarker, newX, newZ);
            InvalidateVisual();
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_dragMarker != -1)
        {
            e.Pointer.Capture(null);
        }

        _dragMarker = -1;
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        Point point = e.GetPosition(this);
        (double wx, double wz) = ScreenToWorld(point.X, point.Y);
        double factor = e.Delta.Y > 0 ? 1.15 : 1 / 1.15;
        _zoom = Math.Clamp(_zoom * factor, 0.4, 60.0);
        double width = Math.Max(120, Bounds.Width);
        double height = Math.Max(120, Bounds.Height);
        _centerX = wx - ((point.X - (width / 2)) / _zoom);
        _centerZ = wz - ((point.Y - (height / 2)) / _zoom);
        InvalidateVisual();
        e.Handled = true;
    }

    private static double SnapValue(double value) => Math.Round(value * 4) / 4.0;

    // -- text ------------------------------------------------------------

    private static void DrawText(
        DrawingContext context,
        string text,
        Point origin,
        double size,
        IBrush brush,
        bool centered = false,
        bool bold = false)
    {
        var typeface = new Typeface(
            new FontFamily("Inter, Segoe UI, sans-serif"),
            FontStyle.Normal,
            bold ? FontWeight.Bold : FontWeight.Normal);
        var formatted = new FormattedText(
            text,
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            typeface,
            size,
            brush);
        Point drawAt = centered
            ? new Point(origin.X - (formatted.Width / 2), origin.Y - (formatted.Height / 2))
            : origin;
        context.DrawText(formatted, drawAt);
    }

    private readonly record struct Run(int X0, int X1, int Z, Color Colour);
}
