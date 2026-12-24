using System.Globalization;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MCintoSM64.App.Rendering;
using MCintoSM64.App.Services;
using MCintoSM64.Core.App;
using MCintoSM64.Core.Blocks;
using MCintoSM64.Core.Export;
using MCintoSM64.Core.Mesh;
using MCintoSM64.Core.Models;
using MCintoSM64.Core.Render;

namespace MCintoSM64.App.Views;

public partial class MainWindow : Window
{
    private static readonly (string Label, int Value)[] SkyboxChoices =
    {
        ("Aucune (ciel noir)", Zone.SkyboxNone),
        ("Défaut du moteur (bleu)", Zone.SkyboxDefault),
        ("Océan", 0), ("Ciel enflammé", 1), ("Ville sous-marine", 2),
        ("Sous les nuages", 3), ("Montagnes enneigées", 4), ("Désert", 5),
        ("Maison hantée", 6), ("Ciel vert", 7), ("Au-dessus des nuages", 8),
        ("Ciel violet", 9),
    };

    // 0 = red, 1 = yellow, 2 = green: a coin value is green from 100 coins,
    // yellow when the level reaches 100 with it
    private static readonly IBrush[] CoinRankBrushes =
    {
        new SolidColorBrush(Color.Parse("#E5484D")),
        new SolidColorBrush(Color.Parse("#FFC83D")),
        new SolidColorBrush(Color.Parse("#4CAF50")),
    };

    private readonly EditorSession _session = new();
    private static readonly (string Key, string Label)[] BlockShapeFilters =
    {
        ("all", "tous"), ("cube", "plein bloc"), ("stairs", "escaliers"),
        ("slab", "dalles"), ("slope", "pentes"), ("cross", "2D"), ("torch", "torches"),
    };

    private readonly List<BlockRow> _blockRows = new();
    private readonly Dictionary<string, Bitmap?> _blockThumbs = new(StringComparer.Ordinal);
    private string _blockFilter = "";
    private bool _blockSortByName;
    private string _blockShapeFilter = "all";
    private string? _toolKind;
    private string _objectFilter = "";
    private string _topSceneKey = "";
    private bool _updating;
    private bool _gpuFailed;
    private bool _vulkanFailed;
    private VulkanPreviewRenderer? _vulkan;
    // bumped by every full render: an orbit frame that started before the last
    // one is abandoned, so a slow drag frame cannot land on the full picture
    private int _renderRevision;
    private bool _quickBusy;
    private PreviewScene? _quickPending;
    private double _quickQueuedAt;
    private double _dragReportStart;
    private int _dragMoves;
    private double _dragMoveMs;
    private int _dragShown;
    private readonly FrameRate _frames = new();
    private string _backendLabel = "rendu";
    private double _orbitReportStart;
    private int _orbitReportFrames;
    private double _orbitReportMs;
    private readonly bool _logFrames = Environment.GetEnvironmentVariable("MCINTOSM64_LOG_FRAMES") == "1";
    private double _lastFrameAt;
    private readonly DispatcherTimer _zoomSettle = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private double _dragX;
    private double _dragY;
    private bool _dragging;
    private readonly List<ObjectRow> _objectRows = new();
    private TextBox? _scrubBox;
    private PlacedObject? _scrubObject;
    private IPointer? _scrubPointer;
    private string _scrubAxis = "";
    private double _scrubStartY;
    private double _scrubLastY;
    private double _scrubStart;
    private double _scrubValue;
    private bool _scrubbing;
    private int _layerMin;
    private int _layerMax = -1;
    private bool _shiftDown;
    private bool _nameEdited;
    private bool _dragModificationCounted;
    private string _zoneComboKey = "";
    private string _startZoneComboKey = "";
    private string _teleportTargetKey = "";
    private List<(int Zone, int Area)> _teleportTargets = new() { (-1, 0) };
    private string _areaTreeKey = "";
    private readonly List<(TreeViewItem Item, int Zone, int Area)> _areaTreeItems = new();
    private string _sectionComboKey = "";
    private string _parentZoneComboKey = "";
    private string _colourKey = "";
    private bool _uiReady;
    private int _starNameSlot = -1;

    private void OnLayerModifierDown(object? sender, KeyEventArgs e)
    {
        if (e.Key is Key.LeftShift or Key.RightShift)
        {
            _shiftDown = true;
        }
    }

    private void OnLayerModifierUp(object? sender, KeyEventArgs e)
    {
        if (e.Key is Key.LeftShift or Key.RightShift)
        {
            _shiftDown = false;
        }
    }

    public MainWindow()
    {
        InitializeComponent();
        Icon = AppIcon.Load();
        Log.Setup(AppPaths.LogDir());
        Log.Info("MCintoSM64 started");

        RendererCombo.ItemsSource = new[]
        {
            "Auto (GPU si possible)", "GPU (OpenGL)", "GPU (Vulkan)", "Logiciel",
        };
        RendererCombo.SelectedIndex = _session.RenderChoice switch
        {
            "software" => 3,
            "vulkan" => 2,
            "gpu" => 1,
            _ => 0,
        };
        FpsLimitCombo.ItemsSource = new[] { "60 i/s", "30 i/s", "Illimité" };
        AutoRenderBox.IsChecked = _session.AutoRender;
        _frames.Limit = _session.FpsLimit;

        ZoneKindCombo.ItemsSource = new[] { "Hub", "Niveau", "Bonus" };
        ShapeCombo.ItemsSource = new[] { "auto" }.Concat(ZoneCompiler.Shapes).ToList();
        SurfaceCombo.ItemsSource = new[] { "auto" }.Concat(BlockCatalog.Surfaces).ToList();
        ProjectSurfaceCombo.ItemsSource = BlockCatalog.Surfaces;
        SkyboxCombo.ItemsSource = SkyboxChoices.Select(choice => choice.Label).ToList();
        BuildIconsMenu();

        TopView.ColourForBlock = name => _session.ColourForBlock(name);
        TopView.MarkerDragged += OnMarkerDragged;
        TopView.MarkerSelected += OnMarkerSelected;
        TopView.PlacementRequested += OnPlacementRequested;
        TopView.MarkerDragStarted += OnMarkerDragStarted;

        PreviewArea.DoubleTapped += (_, _) => ResetView();
        AddHandler(DragDrop.DropEvent, OnDrop);
        DragDrop.SetAllowDrop(this, true);
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        // the tunnel phase runs before the cell handles the press or the drag
        ObjectList.AddHandler(PointerPressedEvent, OnCellPointerPressed, RoutingStrategies.Tunnel);
        ObjectList.AddHandler(PointerMovedEvent, OnCellPointerMoved, RoutingStrategies.Tunnel);
        ObjectList.AddHandler(PointerReleasedEvent, OnCellPointerReleased, RoutingStrategies.Tunnel);
        // Click does not carry a modifier: track Shift on the window, so a
        // click steps one layer and a Shift + click ten. A Deactivated clears it.
        AddHandler(KeyDownEvent, OnLayerModifierDown, RoutingStrategies.Tunnel);
        AddHandler(KeyUpEvent, OnLayerModifierUp, RoutingStrategies.Tunnel);
        // leaving the window ends a drag: the mouse can come back pressed and
        // far away, and that must not jump the value
        Deactivated += (_, _) =>
        {
            FinishScrub();
            _shiftDown = false;
        };
        _session.Changed += RefreshUi;
        // a driver that fails after start must reach the fallback too
        GpuPreview.FrameFailed += OnGpuFrameFailed;
        // a zoom shows the cheap frame first, then the full one when it settles
        _zoomSettle.Tick += (_, _) =>
        {
            _zoomSettle.Stop();
            RenderPreview();
        };

        RealIconsToggle.IsChecked = _session.RealIcons3D;
        Overlay.UseRealIcons = _session.RealIcons3D;
        ApplyPreviewVisibility();
        RefreshUi();
        _uiReady = true;

        string[] args = Environment.GetCommandLineArgs().Skip(1).ToArray();
        if (args.Length > 0 && File.Exists(args[0]))
        {
            try
            {
                if (args[0].EndsWith(Project.Extension, StringComparison.OrdinalIgnoreCase))
                {
                    _session.OpenProject(args[0]);
                }
                else
                {
                    _session.ImportStructure(args[0], false);
                }

            }
            catch (Exception exception)
            {
                ShowStatus("ouverture impossible : " + exception.Message);
            }
        }

        Opened += async (_, _) =>
        {
            Dispatcher.UIThread.Post(() =>
            {
                // the panes have their final size only now: frame the build once
                TopView.Fit();
                RenderPreview();
            }, DispatcherPriority.Background);
            await OfferBackupAsync();
        };
    }

    private void OnScaleChanged(object? sender, NumericUpDownValueChangedEventArgs e) =>
        OnSettingChanged(sender, e);

    private void OnSettingClick(object? sender, RoutedEventArgs e) =>
        OnSettingChanged(sender, e);

    private void OnProjectSurfaceChanged(object? sender, SelectionChangedEventArgs e) =>
        OnSettingChanged(sender, e);

    // ------------------------------------------------------------------
    // UI refresh
    // ------------------------------------------------------------------

    private void RefreshUi()
    {
        // a nested refresh (an event raised while a control updates) must not
        // clear the guard: the outer refresh still owns it
        bool previous = _updating;
        _updating = true;
        try
        {
            Project project = _session.Project;
            if (ProjectNameBox.Text != project.Name)
            {
                ProjectNameBox.Text = project.Name;
            }

            _nameEdited = false;

            // rebuilding a combo's source from inside its own SelectionChanged
            // throws in Avalonia ("Cannot change source while update is in
            // progress"): a source is replaced only when its labels change
            List<string> zoneLabels = project.Zones
                .Select((zone, index) => $"{index + 1}. {zone.Name} ({ZoneKindLabel(zone)})")
                .ToList();
            string zoneKey = string.Join("\n", zoneLabels);
            if (zoneKey != _zoneComboKey)
            {
                _zoneComboKey = zoneKey;
                ZoneCombo.ItemsSource = zoneLabels;
            }

            ZoneCombo.SelectedIndex = project.ActiveZone;
            List<string> startLabels = project.Zones
                .Select((zone, index) => $"{index + 1}. {zone.Name}")
                .ToList();
            string startKey = string.Join("\n", startLabels);
            if (startKey != _startZoneComboKey)
            {
                _startZoneComboKey = startKey;
                StartZoneCombo.ItemsSource = startLabels;
            }

            StartZoneCombo.SelectedIndex = project.StartZoneIndex();
            Zone currentZone = project.CurrentZone;
            ZoneKindCombo.SelectedIndex = currentZone.IsHub ? 0
                : currentZone.IsBonus ? 2
                : 1;
            List<string> sectionLabels = currentZone.Areas
                .Select((area, index) => $"{index + 1}. {area.Name}{(area.HasStructure ? "" : " (vide)")}")
                .ToList();
            string sectionKey = string.Join("\n", sectionLabels);
            if (sectionKey != _sectionComboKey)
            {
                _sectionComboKey = sectionKey;
                EntryAreaCombo.ItemsSource = sectionLabels;
                AreaCombo.ItemsSource = sectionLabels;
            }

            EntryAreaCombo.SelectedIndex = Math.Clamp(currentZone.EntryArea, 0, currentZone.Areas.Count - 1);
            AreaCombo.SelectedIndex = Math.Clamp(currentZone.ActiveArea, 0, currentZone.Areas.Count - 1);
            if (zoneKey != _parentZoneComboKey)
            {
                _parentZoneComboKey = zoneKey;
                ParentZoneCombo.ItemsSource = zoneLabels;
            }

            ParentZoneCombo.SelectedIndex = project.ActiveZone;
            var teleportTargets = new List<(int Zone, int Area)> { (-1, 0) };
            var targetLabels = new List<string> { "aucune" };
            for (int zi = 0; zi < project.Zones.Count; zi++)
            {
                Zone targetZone = project.Zones[zi];
                for (int ai = 0; ai < targetZone.Areas.Count; ai++)
                {
                    teleportTargets.Add((zi, ai));
                    string label = $"{zi + 1}. {targetZone.Name}";
                    if (targetZone.Areas.Count > 1)
                    {
                        label += $" › {targetZone.Areas[ai].Name}";
                    }

                    targetLabels.Add(label);
                }
            }

            _teleportTargets = teleportTargets;
            string targetKey = string.Join("\n", targetLabels);
            if (targetKey != _teleportTargetKey)
            {
                _teleportTargetKey = targetKey;
                TeleportTargetCombo.ItemsSource = targetLabels;
            }

            List<string> treeLabels = project.Zones
                .Select((zone, zoneIndex) =>
                    $"{zoneIndex}|{zone.Name}|{zone.Kind}|{zone.EntryArea}|" +
                    string.Join(",", zone.Areas.Select(area => $"{area.Name}:{area.HasStructure}")))
                .ToList();
            string areaKey = string.Join("\n", treeLabels);
            if (areaKey != _areaTreeKey)
            {
                _areaTreeKey = areaKey;
                RebuildAreaTree(project);
            }
            else
            {
                SyncAreaTreeSelection(project);
            }

            string colourKey = _session.AssetsDir + "|" + project.CurrentZone.Tints.Key;
            if (colourKey != _colourKey)
            {
                _colourKey = colourKey;
                _blockThumbs.Clear();
                TopView.InvalidateFootprint();
            }

            FillBlockList();
            FillObjectList();
            SyncSettings();
            UpdateObjectPanels();
            UpdateStats();
            StatusText.Text = _session.Status;
            LogBox.Text = string.Join(Environment.NewLine, Log.Recent(120));

            TopView.ColourForBlock = name => _session.ColourForBlock(name);

            Zone active = project.CurrentZone;
            SectionHeaderText.Text = $"Section {active.ActiveArea + 1} / {active.Areas.Count} : " +
                $"{active.Name} / {active.CurrentArea.Name}";
            AreaInfoText.Text = active.Areas.Count > 1
                ? $"Section active : {active.CurrentArea.Name} (aire {active.ActiveArea + 1} / {active.Areas.Count}) — " +
                  $"entrée : {active.Areas[Math.Clamp(active.EntryArea, 0, active.Areas.Count - 1)].Name}"
                : $"Aire 1 — entrée : {active.CurrentArea.Name}";
            string sceneKey = string.Join("|", project.ActiveZone, active.Name, active.ActiveArea,
                active.StructureToken, project.Zones.Count);
            if (sceneKey != _topSceneKey)
            {
                // a new zone or structure: refit the map, otherwise keep the
                // current zoom while objects are added or edited
                _topSceneKey = sceneKey;
                TopView.SetScene(project.Structure, active.Objects);
            }
            else
            {
                TopView.SetObjects(active.Objects);
            }

            TopView.SetSelected(_session.SelectedObject);

            _session.Project.AssetsDir = _session.AssetsDir;
            AssetsBox.Text = _session.AssetsDir;
        }
        finally
        {
            _updating = previous;
        }
    }

    private void SyncSettings()
    {
        Project project = _session.Project;
        ScaleBox.Value = project.Scale;
        MarioHint.Text = $"Mario mesure 160 unités = {160.0 / project.Scale:0.00} bloc";
        AlphaBox.IsChecked = project.Alpha;
        CollisionBox.IsChecked = project.Collision;
        OptimizeBox.IsChecked = project.Optimize;
        CullBox.IsChecked = project.Cull;
        TexturesBox.IsChecked = project.Textures;
        TpMarkerBox.IsChecked = project.TpMarker;
        DevLogBox.IsChecked = project.DevLog;
        WorldLimitBox.IsChecked = project.CurrentZone.WorldLimit;
        FpsLimitCombo.SelectedIndex = _session.FpsLimit switch { 30 => 1, 0 => 2, _ => 0 };
        ProjectSurfaceCombo.SelectedItem = project.Surface;
        // the layer fields follow the height of the zone: a value above the
        // top layer is clamped instead of showing an empty cut
        ApplyLayerRange();
        Zone zone = project.CurrentZone;
        TransformButtons.IsEnabled = zone.HasStructure;
        int skyIndex = Array.FindIndex(SkyboxChoices, choice => choice.Value == zone.Skybox);
        SkyboxCombo.SelectedIndex = skyIndex;
        SkyboxImageText.Text = zone.SkyboxBytes.Length > 0
            ? $"{zone.SkyboxName} ({zone.SkyboxBytes.Length / 1024} Ko)"
            : "aucune image personnalisée";
        LeavesTintPicker.Color = ToAvaloniaColor(zone.Tints.Leaves);
        GrassTintPicker.Color = ToAvaloniaColor(zone.Tints.Grass);
        GrassBlockTintPicker.Color = ToAvaloniaColor(zone.Tints.GrassBlock);
        WaterTintPicker.Color = ToAvaloniaColor(zone.Tints.Water);
    }

    private static Color ToAvaloniaColor(BlockTint tint) => Color.FromRgb(tint.R, tint.G, tint.B);

    private static BlockTint ToBlockTint(Color colour) => new(colour.R, colour.G, colour.B);

    private void OnTintColorChanged(object? sender, ColorChangedEventArgs e)
    {
        if (!_uiReady || _updating || sender is not ColorPicker picker || picker.Tag is not string group)
        {
            return;
        }

        Zone zone = _session.Project.CurrentZone;
        BlockTint tint = ToBlockTint(picker.Color);
        BlockTints current = zone.Tints;
        BlockTints next = group switch
        {
            "leaves" => current with { Leaves = tint },
            "grass" => current with { Grass = tint },
            "grass_block" => current with { GrassBlock = tint },
            "water" => current with { Water = tint },
            _ => current,
        };
        if (next == current)
        {
            return;
        }

        zone.Tints = next;
        Log.Info($"zone {zone.Name}: tints leaves={next.Leaves.Hex} grass={next.Grass.Hex} " +
            $"grass_block={next.GrassBlock.Hex} water={next.Water.Hex}");
        _session.NotifyChanged();
        RefreshPreviewIfAuto();
    }

    private async void OnTintPresets(object? sender, RoutedEventArgs e)
    {
        Zone zone = _session.Project.CurrentZone;
        BlockTintPreset? preset = await TintPresetWindow.PickAsync(this, zone.Tints);
        if (preset is null)
        {
            return;
        }

        if (preset.Tints == zone.Tints)
        {
            ShowStatus($"preset « {preset.Name} » déjà appliqué");
            return;
        }

        // a preset changes only the four colours of the section
        zone.Tints = preset.Tints;
        Log.Info($"zone {zone.Name}: preset {preset.Name} tints leaves={preset.Tints.Leaves.Hex} " +
            $"grass={preset.Tints.Grass.Hex} grass_block={preset.Tints.GrassBlock.Hex} " +
            $"water={preset.Tints.Water.Hex}");
        _session.NotifyChanged();
        ShowStatus("preset de couleurs : " + preset.Name);
        RefreshPreviewIfAuto();
    }

    private void FillBlockList()
    {
        int selectedIndex = BlockList.SelectedIndex;
        string? selectedShort = selectedIndex >= 0 && selectedIndex < _blockRows.Count
            ? _blockRows[selectedIndex].Short
            : null;
        _blockRows.Clear();
        Zone zone = _session.Project.CurrentZone;
        string filter = _blockFilter.Trim();
        foreach ((string shortName, string name, int count) in zone.BlockStats())
        {
            Mapping? mapping = zone.Mapping.GetValueOrDefault(shortName);
            string target = mapping?.Target ?? BlockCatalog.GuessTarget(name);
            string shape = mapping?.Shape ?? "auto";
            string surface = mapping?.Surface is { Length: > 0 } value ? value : "auto";
            if (filter.Length > 0
                && !shortName.Contains(filter, StringComparison.OrdinalIgnoreCase)
                && !name.Contains(filter, StringComparison.OrdinalIgnoreCase)
                && !target.Contains(filter, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (_blockShapeFilter != "all"
                && BlockCatalog.ShapeGroup(shortName, target, shape) != _blockShapeFilter)
            {
                continue;
            }

            _blockRows.Add(new BlockRow(shortName, name, count, target, shape, surface, ThumbFor(target)));
        }

        if (_blockSortByName)
        {
            _blockRows.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Short, b.Short));
        }

        BlockList.ItemsSource = _blockRows.ToList();
        int restore = selectedShort is null
            ? -1
            : _blockRows.FindIndex(row => row.Short == selectedShort);
        if (restore >= 0)
        {
            BlockList.SelectedIndex = restore;
        }
        else
        {
            ClearBlockDetails();
        }
    }

    private void ClearBlockDetails()
    {
        bool previous = _updating;
        _updating = true;
        try
        {
            ShapeCombo.SelectedIndex = -1;
            SurfaceCombo.SelectedIndex = -1;
            ShapeCombo.IsEnabled = false;
            SurfaceCombo.IsEnabled = false;
            PickBlockButton.IsEnabled = false;
            BlockTargetText.Text = "Sélectionnez un bloc dans la liste.";
        }
        finally
        {
            _updating = previous;
        }
    }

    private void OnBlockFilterChanged(object? sender, TextChangedEventArgs e)
    {
        _blockFilter = BlockFilterBox.Text ?? string.Empty;
        FillBlockList();
    }

    private void OnBlockNameSort(object? sender, RoutedEventArgs e)
    {
        _blockSortByName = !_blockSortByName;
        BlockNameSortButton.Content = _blockSortByName ? "Nom A→Z" : "Nom";
        FillBlockList();
    }

    private void OnBlockShapeFilter(object? sender, RoutedEventArgs e)
    {
        int index = Array.FindIndex(BlockShapeFilters, entry => entry.Key == _blockShapeFilter);
        index = (index + 1) % BlockShapeFilters.Length;
        _blockShapeFilter = BlockShapeFilters[index].Key;
        BlockShapeFilterButton.Content = "Forme : " + BlockShapeFilters[index].Label;
        FillBlockList();
    }

    private Bitmap? ThumbFor(string target)
    {
        if (_blockThumbs.TryGetValue(target, out Bitmap? cached))
        {
            return cached;
        }

        TextureImage? image = _session.BlockThumbnail(target);
        Bitmap? bitmap = image is null ? null : TextureBitmap.From(image);
        _blockThumbs[target] = bitmap;
        return bitmap;
    }

    private void FillObjectList()
    {
        Zone zone = _session.Project.CurrentZone;
        string filter = _objectFilter.Trim();
        _objectRows.Clear();
        Dictionary<int, string> starNames = LevelObjects.StarCustomNames(zone);
        for (int index = 0; index < zone.Objects.Count; index++)
        {
            PlacedObject obj = zone.Objects[index];
            if (filter.Length > 0 && !obj.Kind.Contains(filter, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string extra = "";
            if (ProjectNames.IsWarp(obj.Kind) && obj.Target >= 0)
            {
                IReadOnlyList<Zone> zones = _session.Project.Zones;
                extra = obj.Target < zones.Count
                    ? $" → {zones[obj.Target].Name}"
                    : $" → zone {obj.Target + 1}";
            }
            string facing = obj.Facing != 0 ? FacingName(obj.Facing) : "";
            starNames.TryGetValue(index, out string? starName);
            string label = !string.IsNullOrEmpty(starName)
                ? $"{obj.Kind}{extra} — {starName}"
                : obj.Kind + extra;
            _objectRows.Add(new ObjectRow(
                obj,
                index,
                label,
                Number(obj.X),
                Number(obj.Y),
                Number(obj.Z),
                facing));
        }

        // rebuilding the list must not fire a coordinate commit from the cell
        // that is losing focus; the flag stays up afterwards because the
        // settings refreshed after this also fire handlers
        bool previous = _updating;
        _updating = true;
        try
        {
            ObjectList.ItemsSource = _objectRows.ToList();
            ObjectList.SelectedIndex = RowPosition(_session.SelectedObject);
        }
        finally
        {
            _updating = previous;
        }

        SyncTeleportTarget();
    }

    private static string Number(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private static double AxisValue(PlacedObject obj, string axis) =>
        axis switch { "x" => obj.X, "y" => obj.Y, _ => obj.Z };

    private static void SetAxis(PlacedObject obj, string axis, double value)
    {
        switch (axis)
        {
            case "x": obj.X = value; break;
            case "y": obj.Y = value; break;
            default: obj.Z = value; break;
        }
    }

    /// <summary>Position of the row that shows a model object, -1 when the filter hides it.</summary>
    private int RowPosition(int modelIndex) => _objectRows.FindIndex(row => row.Index == modelIndex);

    /// <summary>
    /// Select one object in the list, on the map and in the teleport picker.
    /// The list is updated by hand: its SelectionChanged must not answer, or
    /// it would set the model selection a second time.
    /// </summary>
    private void SelectObject(int modelIndex)
    {
        _session.SelectedObject = modelIndex;
        bool previous = _updating;
        _updating = true;
        try
        {
            ObjectList.SelectedIndex = RowPosition(modelIndex);
        }
        finally
        {
            _updating = previous;
        }

        TopView.SetSelected(modelIndex);
        SyncTeleportTarget();
        UpdateObjectPanels();
    }

    private static bool SamePlace(PlacedObject obj, double x, double y, double z) =>
        Math.Abs(obj.X - x) < 1e-6 && Math.Abs(obj.Y - y) < 1e-6 && Math.Abs(obj.Z - z) < 1e-6;

    /// <summary>The yellow coin of a secret follows it when the secret moves.</summary>
    private static void MoveAutoCoins(Zone zone, PlacedObject moved, double ox, double oy, double oz)
    {
        if (moved.Kind != ProjectNames.SecretKind)
        {
            return;
        }

        foreach (PlacedObject coin in zone.Objects)
        {
            if (coin.AutoCoin && coin.Kind == "coin" && SamePlace(coin, ox, oy, oz))
            {
                coin.X = moved.X;
                coin.Y = moved.Y;
                coin.Z = moved.Z;
            }
        }
    }

    private static string FacingName(int facing) => (facing % 360) switch
    {
        90 => "E",
        180 => "N",
        270 => "O",
        _ => "S",
    };

    private void UpdateStats()
    {
        (_, MeshStats stats) = _session.EnsureMesh();
        CompileStats.Text = $"{stats.Cells} cellules\n{stats.Faces} faces, {stats.Tris} triangles\n{stats.Verts} sommets, {stats.Textures} textures\n≈ {stats.BytesEstimate / 1024} Ko";
        CoinReport coins = CoinReport.Of(_session.Project.CurrentZone);
        CoinYellow.Text = coins.Yellow.ToString(CultureInfo.InvariantCulture);
        CoinRed.Text = coins.Red.ToString(CultureInfo.InvariantCulture);
        CoinBlue.Text = coins.Blue.ToString(CultureInfo.InvariantCulture);
        // no switch coin, no count: the bracket would only say "0 IP"
        CoinSwitch.Text = coins.BlueSwitch > 0 ? $" ({coins.BlueSwitch} IP)" : "";
        CoinFree.Text = $"Valeur pièces libres : {coins.FreeValue}";
        CoinEnemies.Text = $"Pièces d'ennemis : {coins.Enemy}";
        CoinTotal.Text = $"Total du niveau : {coins.Total}";
        CoinFree.Foreground = CoinRankBrushes[coins.FreeRank];
        CoinEnemies.Foreground = CoinRankBrushes[coins.EnemyRank];
        CoinTotal.Foreground = CoinRankBrushes[coins.TotalRank];
        PreviewStats.Text = $"{stats.Faces} faces · {stats.Tris} triangles · {stats.Textures} textures";
    }

    private void ShowStatus(string message)
    {
        _session.Status = message;
        StatusText.Text = message;
        Log.Info(message);
        LogBox.Text = string.Join(Environment.NewLine, Log.Recent(120));
    }

    // ------------------------------------------------------------------
    // Menus and files
    // ------------------------------------------------------------------

    private void OnNewProject(object? sender, RoutedEventArgs e)
    {
        _session.NewProject();
        ShowStatus("nouveau projet");
        RenderPreview();
    }

    private async void OnImport(object? sender, RoutedEventArgs e)
    {
        IReadOnlyList<IStorageFile> files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Importer une structure Minecraft",
            AllowMultiple = true,
            SuggestedStartLocation = await TryFolder("structure"),
            FileTypeFilter = new[]
            {
                new FilePickerFileType("Structures Minecraft")
                {
                    Patterns = new[] { "*.schem", "*.schematic", "*.litematic", "*.nbt" },
                },
            },
        });

        await ImportFiles(files.Select(f => f.Path.LocalPath).ToList());
    }

    private async Task ImportFiles(IReadOnlyList<string> paths)
    {
        foreach (string path in paths)
        {
            try
            {
                ImportChoice choice = ImportChoice.ReplaceArea;
                Zone current = _session.Project.CurrentZone;
                if (current.HasStructure)
                {
                    choice = await ImportChoiceWindow.AskAsync(this, current.Name);
                    if (choice == ImportChoice.Cancel)
                    {
                        ShowStatus("import abandonné");
                        continue;
                    }
                }

                _session.ImportStructure(path, choice);
            }
            catch (Exception exception)
            {
                ShowStatus($"import impossible ({Path.GetFileName(path)}) : {exception.Message}");
            }
        }

        RenderPreview();
    }

    private async void OnOpenProject(object? sender, RoutedEventArgs e)
    {
        IReadOnlyList<IStorageFile> files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Ouvrir un projet",
            AllowMultiple = false,
            SuggestedStartLocation = await TryFolder("project"),
            FileTypeFilter = new[]
            {
                new FilePickerFileType("Projet SM64CoopDX") { Patterns = new[] { "*.sm64proj" } },
            },
        });

        if (files.Count == 0)
        {
            return;
        }

        try
        {
            _session.OpenProject(files[0].Path.LocalPath);
            RenderPreview();
        }
        catch (Exception exception)
        {
            await ShowMessage("Ouverture impossible", exception.Message);
        }
    }

    private async void OnSaveProject(object? sender, RoutedEventArgs e)
    {
        await SaveProjectDialog();
    }

    private async Task SaveProjectDialog()
    {
        IStorageFile? file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Enregistrer le projet",
            SuggestedFileName = Slug(_session.Project.Name) + Project.Extension,
            FileTypeChoices = new[]
            {
                new FilePickerFileType("Projet SM64CoopDX") { Patterns = new[] { "*.sm64proj" } },
            },
            SuggestedStartLocation = await TryFolder("project"),
        });

        if (file is null)
        {
            return;
        }

        try
        {
            _nameEdited = false;   // the name is already in the project
            _session.SaveProject(file.Path.LocalPath);
            ShowStatus("projet enregistré");
        }
        catch (Exception exception)
        {
            await ShowMessage("Enregistrement impossible", exception.Message);
        }
    }

    private void OnCompile(object? sender, RoutedEventArgs e)
    {
        _session.InvalidateMesh();
        UpdateStats();
        ShowStatus("compilation terminée");
        RefreshUi();
    }

    private async void OnExport(object? sender, RoutedEventArgs e)
    {
        IReadOnlyList<string> warnings = MCintoSM64.Core.Export.ModExporter.Preflight(_session.Project);
        if (warnings.Count > 0)
        {
            bool go = await Confirm("Exporter quand même ?", string.Join("\n", warnings));
            if (!go)
            {
                return;
            }
        }

        IReadOnlyList<IStorageFolder> folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Dossier du mod (contiendra <nom>/main.lua)",
            AllowMultiple = false,
            SuggestedStartLocation = await TryFolder("export"),
        });
        IStorageFolder? folder = folders.FirstOrDefault();

        if (folder is null)
        {
            return;
        }

        string target = folder.Path.LocalPath;
        try
        {
            var report = await Task.Run(() => _session.ExportMod(target));
            string text = $"{report.Files.Count} fichiers écrits dans\n{report.ModDir}";
            if (report.Warnings.Count > 0)
            {
                text += "\n\nAvertissements :\n" + string.Join("\n", report.Warnings.Take(12));
            }

            ShowStatus("export terminé");
            LogBox.Text = string.Join(Environment.NewLine, Log.Recent(120));
            await ShowMessage("Export terminé", text);
        }
        catch (Exception exception)
        {
            Log.Error("export: " + exception.Message);
            await ShowMessage("Export impossible", exception.Message);
        }
    }

    private void OnQuit(object? sender, RoutedEventArgs e) => Close();

    /// <summary>
    /// Closing with unsaved work keeps a backup even below the three-modification
    /// threshold, so the next start can offer it back.
    /// </summary>
    protected override void OnClosing(Avalonia.Controls.WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (!e.Cancel && (_nameEdited || _session.Dirty || _session.ModificationsSinceBackup > 0))
        {
            // the project name is already in the model (typed per keystroke)
            _nameEdited = false;
            _session.SaveBackup();
        }
    }

    private void OnOpenSettings(object? sender, RoutedEventArgs e)
    {
        var window = new SettingsWindow(_session.Folders);
        _ = window.ShowDialog(this);
    }

    private async void OnAbout(object? sender, RoutedEventArgs e)
    {
        await ShowMessage(
            "MCintoSM64",
            "Éditeur de mods SM64CoopDX depuis une structure Minecraft.\n\n"
            + "Port C#/Avalonia de POCPython-GPU. Projets .sm64proj v7 et v8 pris en charge, "
            + "dossiers partagés dans %APPDATA%/JMD/SM64xMinecraft.\n\n"
            + "Rendu : OpenGL, Vulkan ou logiciel, au choix.");
    }

    private async Task<IStorageFolder?> TryFolder(string key)
    {
        string path = _session.Folders.Get(key);
        if (string.IsNullOrEmpty(path))
        {
            return null;
        }

        try
        {
            return await StorageProvider.TryGetFolderFromPathAsync(path);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static string Slug(string name)
    {
        var builder = new System.Text.StringBuilder();
        foreach (char c in name.ToLowerInvariant())
        {
            builder.Append(char.IsLetterOrDigit(c) ? c : '_');
        }

        string value = builder.ToString().Trim('_');
        return value.Length == 0 ? "build" : value[..Math.Min(20, value.Length)];
    }

    // ------------------------------------------------------------------
    // Project / zones / mapping / objects
    // ------------------------------------------------------------------

    private void OnProjectNameChanged(object? sender, TextChangedEventArgs e)
    {
        if (_updating)
        {
            return;
        }

        // typing a name is not one modification per character: the model is
        // updated now and the whole rename counts once when the field is left
        _session.Project.Name = ProjectNameBox.Text ?? "My Build";
        _nameEdited = true;
    }

    private void OnProjectNameLostFocus(object? sender, RoutedEventArgs e)
    {
        if (!_nameEdited || _updating)
        {
            return;
        }

        _nameEdited = false;
        _session.NotifyChanged();
    }

    private void OnZoneSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (_updating || ZoneCombo.SelectedIndex < 0)
        {
            return;
        }

        _session.SelectZone(ZoneCombo.SelectedIndex);
        RenderPreview();
    }

    private void OnAddZone(object? sender, RoutedEventArgs e)
    {
        _session.AddZone();
    }

    private async void OnRenameZone(object? sender, RoutedEventArgs e)
    {
        string? name = await Prompt("Nom de la zone", _session.Project.CurrentZone.Name);
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        Zone zone = _session.Project.CurrentZone;
        string before = zone.Name;
        zone.Name = ProjectNames.UniqueZoneName(
            name, _session.Project.Zones.Where(z => z != zone).Select(z => z.Name).ToHashSet());
        if (zone.Name != name.Trim() && zone.Name != ProjectNames.SanitizeZoneName(name))
        {
            await ShowMessage("Nom corrigé", $"« {name} » a été normalisé en « {zone.Name} ».");
        }

        _ = before;
        _session.NotifyChanged();
    }

    private void OnRemoveZone(object? sender, RoutedEventArgs e)
    {
        _session.RemoveZone();
        RenderPreview();
    }

    private void RebuildAreaTree(Project project)
    {
        _areaTreeItems.Clear();
        var roots = new List<TreeViewItem>();
        bool previous = _updating;
        _updating = true;
        try
        {
            for (int zi = 0; zi < project.Zones.Count; zi++)
            {
                Zone zone = project.Zones[zi];
                var children = new List<TreeViewItem>();
                for (int ai = 0; ai < zone.Areas.Count; ai++)
                {
                    ZoneArea area = zone.Areas[ai];
                    string suffix = (area.HasStructure ? "" : " (vide)") +
                        (ai == zone.EntryArea ? " ★ entrée" : "");
                    var child = new TreeViewItem
                    {
                        Header = $"{ai + 1}. {area.Name}{suffix}",
                        Tag = (zi, ai),
                    };
                    children.Add(child);
                    _areaTreeItems.Add((child, zi, ai));
                }

                var root = new TreeViewItem
                {
                    Header = $"{zi + 1}. {zone.Name} ({ZoneKindLabel(zone)}) — {zone.Areas.Count} section(s)",
                    Tag = (zi, -1),
                    ItemsSource = children,
                    IsExpanded = true,
                };
                roots.Add(root);
                _areaTreeItems.Add((root, zi, -1));
            }

            AreaTree.ItemsSource = roots;
        }
        finally
        {
            _updating = previous;
        }

        SyncAreaTreeSelection(project);
    }

    private void SyncAreaTreeSelection(Project project)
    {
        Zone active = project.CurrentZone;
        bool previous = _updating;
        _updating = true;
        try
        {
            foreach ((TreeViewItem item, int zi, int ai) in _areaTreeItems)
            {
                bool selected = zi == project.ActiveZone && ai == active.ActiveArea;
                item.IsSelected = selected;
            }
        }
        finally
        {
            _updating = previous;
        }
    }

    private void OnAreaTreeSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (_updating || AreaTree.SelectedItem is not TreeViewItem item
            || item.Tag is not ValueTuple<int, int> tag)
        {
            return;
        }

        (int zoneIndex, int areaIndex) = tag;
        if (zoneIndex < 0 || zoneIndex >= _session.Project.Zones.Count)
        {
            return;
        }

        Zone zone = _session.Project.Zones[zoneIndex];
        int targetArea = areaIndex < 0 ? Math.Clamp(zone.ActiveArea, 0, zone.Areas.Count - 1) : areaIndex;
        _session.SelectArea(zoneIndex, targetArea);
        RenderPreview();
    }

    private void OnAddArea(object? sender, RoutedEventArgs e)
    {
        Zone zone = _session.Project.CurrentZone;
        if (zone.Areas.Count >= Zone.MaxAreas)
        {
            ShowStatus($"ce niveau a déjà {Zone.MaxAreas} sections (maximum SM64)");
            return;
        }

        _session.AddArea();
        RefreshPreviewIfAuto();
    }

    private async void OnRenameArea(object? sender, RoutedEventArgs e)
    {
        Zone zone = _session.Project.CurrentZone;
        ZoneArea area = zone.CurrentArea;
        string? name = await Prompt("Nom de la section", area.Name);
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        area.Name = ProjectNames.UniqueZoneName(
            name, zone.Areas.Where(a => a != area).Select(a => a.Name).ToHashSet());
        _session.NotifyChanged();
    }

    private void OnRemoveArea(object? sender, RoutedEventArgs e)
    {
        if (!_session.RemoveArea())
        {
            ShowStatus("un niveau doit garder au moins une section");
            return;
        }

        RefreshPreviewIfAuto();
    }

    private void OnMoveAreaUp(object? sender, RoutedEventArgs e)
    {
        if (_session.MoveArea(-1))
        {
            RefreshPreviewIfAuto();
        }
    }

    private void OnMoveAreaDown(object? sender, RoutedEventArgs e)
    {
        if (_session.MoveArea(1))
        {
            RefreshPreviewIfAuto();
        }
    }

    private void OnEntryAreaChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_updating || EntryAreaCombo.SelectedIndex < 0)
        {
            return;
        }

        Zone zone = _session.Project.CurrentZone;
        int index = EntryAreaCombo.SelectedIndex;
        if (index >= zone.Areas.Count || zone.EntryArea == index)
        {
            return;
        }

        _session.SetEntryArea(index);
        ShowStatus($"section d'arrivée : {zone.Areas[index].Name}");
    }

    private void OnActiveAreaChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_updating || AreaCombo.SelectedIndex < 0)
        {
            return;
        }

        Zone zone = _session.Project.CurrentZone;
        int index = AreaCombo.SelectedIndex;
        if (index >= zone.Areas.Count || zone.ActiveArea == index)
        {
            return;
        }

        _session.SelectArea(_session.Project.ActiveZone, index);
        RenderPreview();
    }

    private void OnParentZoneChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_updating || ParentZoneCombo.SelectedIndex < 0)
        {
            return;
        }

        int target = ParentZoneCombo.SelectedIndex;
        if (target == _session.Project.ActiveZone)
        {
            return;
        }

        if (_session.ChangeAreaParent(target))
        {
            RefreshPreviewIfAuto();
            return;
        }

        ShowStatus(_session.Status);
        RefreshUi();
    }

    /// <summary>Switch to the Objets tab with the section selected in the tree.</summary>
    private void OnEditSelectedArea(object? sender, RoutedEventArgs e)
    {
        Project project = _session.Project;
        int zoneIndex = project.ActiveZone;
        int areaIndex = project.CurrentZone.ActiveArea;
        if (AreaTree.SelectedItem is TreeViewItem item
            && item.Tag is ValueTuple<int, int> tag
            && tag.Item1 >= 0 && tag.Item1 < project.Zones.Count)
        {
            zoneIndex = tag.Item1;
            Zone tagged = project.Zones[zoneIndex];
            areaIndex = tag.Item2 >= 0 && tag.Item2 < tagged.Areas.Count
                ? tag.Item2
                : Math.Clamp(tagged.ActiveArea, 0, tagged.Areas.Count - 1);
        }

        _session.SelectArea(zoneIndex, areaIndex);
        Zone zone = project.Zones[zoneIndex];
        MainTabs.SelectedItem = ObjectsTab;
        ShowStatus($"édition de {zone.Name}/{zone.CurrentArea.Name} dans l'onglet Objets");
        RenderPreview();
    }

    private async void OnCheckExport(object? sender, RoutedEventArgs e)
    {
        IReadOnlyList<string> issues = ModExporter.Preflight(_session.Project);
        await ShowMessage("Contrôles avant export", issues.Count == 0
            ? "Aucun problème détecté."
            : string.Join("\n", issues));
    }

    private static string ZoneKindLabel(Zone zone) =>
        zone.IsHub ? "hub" : zone.IsBonus ? "bonus" : "niveau";

    private void OnZoneKindChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_updating)
        {
            return;
        }

        Zone zone = _session.Project.CurrentZone;
        zone.Kind = ZoneKindCombo.SelectedIndex == 0
            ? ZoneKind.Hub
            : ZoneKindCombo.SelectedIndex == 2 ? ZoneKind.Bonus : ZoneKind.Level;
        if (zone.IsHub)
        {
            foreach (Zone other in _session.Project.Zones.Where(z => z != zone && z.IsHub))
            {
                other.Kind = ZoneKind.Level;
            }
        }

        _session.NotifyChanged();
    }

    private void OnRotateStructureLeft(object? sender, RoutedEventArgs e) =>
        TransformStructure(StructureTurn.RotateCounterClockwise);

    private void OnRotateStructureRight(object? sender, RoutedEventArgs e) =>
        TransformStructure(StructureTurn.RotateClockwise);

    private void OnFlipStructureX(object? sender, RoutedEventArgs e) =>
        TransformStructure(StructureTurn.FlipX);

    private void OnFlipStructureZ(object? sender, RoutedEventArgs e) =>
        TransformStructure(StructureTurn.FlipZ);

    private void TransformStructure(StructureTurn turn)
    {
        try
        {
            if (_session.TransformStructure(turn))
            {
                RefreshPreviewIfAuto();
            }
            else
            {
                ShowStatus(_session.Status);
            }
        }
        catch (Exception exception)
        {
            ShowStatus("retournement impossible : " + exception.Message);
            Log.Warn("structure transform: " + exception.Message);
        }
    }

    private void OnStartZoneChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_updating || StartZoneCombo.SelectedIndex < 0)
        {
            return;
        }

        _session.Project.StartZone = StartZoneCombo.SelectedIndex;
        _session.NotifyChanged();
    }

    private void OnBlockSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (_updating || BlockList.SelectedIndex < 0 || BlockList.SelectedIndex >= _blockRows.Count)
        {
            return;
        }

        bool previous = _updating;
        _updating = true;
        try
        {
            BlockRow row = _blockRows[BlockList.SelectedIndex];
            Mapping mapping = _session.Project.CurrentZone.Mapping.TryGetValue(row.Short, out Mapping? existing)
                ? existing
                : new Mapping { Target = BlockCatalog.GuessTarget(row.Name) };
            ShapeCombo.IsEnabled = true;
            SurfaceCombo.IsEnabled = true;
            PickBlockButton.IsEnabled = true;
            ShapeCombo.SelectedItem = mapping.Shape;
            SurfaceCombo.SelectedItem = string.IsNullOrEmpty(mapping.Surface) ? "auto" : mapping.Surface;
            BlockTargetText.Text = $"{row.Name}  →  {mapping.Target}\nForme {mapping.Shape} · surface {ShapeSurface(mapping)}";
        }
        finally
        {
            _updating = previous;
        }
    }

    private static string ShapeSurface(Mapping mapping) =>
        string.IsNullOrEmpty(mapping.Surface) ? "auto" : mapping.Surface;

    private void OnMappingChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_updating || BlockList.SelectedIndex < 0 || BlockList.SelectedIndex >= _blockRows.Count)
        {
            return;
        }

        BlockRow row = _blockRows[BlockList.SelectedIndex];
        Mapping mapping = _session.Project.CurrentZone.Mapping.TryGetValue(row.Short, out Mapping? existing)
            ? existing
            : new Mapping { Target = BlockCatalog.GuessTarget(row.Name) };
        if (ShapeCombo.SelectedItem is string shape)
        {
            mapping.Shape = shape;
        }

        if (SurfaceCombo.SelectedItem is string surface)
        {
            mapping.Surface = surface == "auto" ? "" : surface;
        }

        _session.Project.CurrentZone.Mapping[row.Short] = mapping;
        _session.InvalidateMesh();
        _session.NotifyChanged();
        FillBlockList();
        if (BlockList.SelectedIndex >= 0)
        {
            BlockTargetText.Text = $"{row.Name}  →  {mapping.Target}\nForme {mapping.Shape} · surface {ShapeSurface(mapping)}";
        }
        RefreshPreviewIfAuto();
    }

    private async void OnPickBlock(object? sender, RoutedEventArgs e)
    {
        if (BlockList.SelectedIndex < 0 || BlockList.SelectedIndex >= _blockRows.Count)
        {
            ShowStatus("sélectionnez d'abord un bloc dans la liste");
            return;
        }

        BlockRow row = _blockRows[BlockList.SelectedIndex];
        string? target = await BlockPickerWindow.PickAsync(this, "Bloc de remplacement", _session.BlockThumbnail);
        if (string.IsNullOrEmpty(target))
        {
            return;
        }

        Zone zone = _session.Project.CurrentZone;
        Mapping mapping = zone.Mapping.TryGetValue(row.Short, out Mapping? existing)
            ? existing
            : new Mapping();
        mapping.Target = target;
        if (string.IsNullOrEmpty(mapping.Shape) || mapping.Shape == "auto")
        {
            mapping.Shape = BlockCatalog.DefaultShape(target);
        }

        zone.Mapping[row.Short] = mapping;
        _session.InvalidateMesh();
        _session.NotifyChanged();
        FillBlockList();
        if (BlockList.SelectedIndex >= 0)
        {
            BlockTargetText.Text = $"{row.Name}  →  {mapping.Target}\nForme {mapping.Shape} · surface {ShapeSurface(mapping)}";
        }
        ShowStatus($"{row.Short} remplacé par {target}");
        RefreshPreviewIfAuto();
    }

    // -- object palettes -------------------------------------------------

    private async void OnPaletteMobs(object? sender, RoutedEventArgs e) =>
        await PickTool("Mobs", ProjectNames.EnemyKinds);

    private async void OnPaletteItems(object? sender, RoutedEventArgs e) =>
        await PickTool("Objets", ProjectNames.ItemKinds);

    private async void OnPaletteBosses(object? sender, RoutedEventArgs e) =>
        await PickTool("Boss", ProjectNames.BossKinds);

    private async void OnPaletteDecor(object? sender, RoutedEventArgs e) =>
        await PickTool("Décor", ProjectNames.DecorKinds);

    private async void OnPaletteGoals(object? sender, RoutedEventArgs e) =>
        await PickTool("Objectifs", ProjectNames.GoalKinds);

    private void OnToolNone(object? sender, RoutedEventArgs e) => SetTool(null);

    private async Task PickTool(string title, IEnumerable<string> kinds)
    {
        string? kind = await PaletteWindow.PickAsync(this, title, kinds);
        if (kind is not null)
        {
            SetTool(kind);
        }
    }

    private void SetTool(string? kind)
    {
        _toolKind = kind;
        TopView.SetTool(kind);
        ToolText.Text = kind is null
            ? "Outil : aucun — la carte sélectionne les objets."
            : $"Outil : {kind} — clic sur la surface pour placer. « Aucun » désarme.";
        ShowStatus(kind is null ? "outil désarmé" : "outil : " + kind);
    }

    private void OnPlacementRequested(string kind, double x, double z)
    {
        Zone zone = _session.Project.CurrentZone;
        if (zone.Structure is null)
        {
            ShowStatus("importez d'abord une structure");
            return;
        }

        // place on the surface the map shows: the highest solid top inside the
        // visible layer range, not a floor hidden under a roof
        double? floor = Terrain.TopFloor(zone.Structure, x, z, TopView.LayerMin, TopView.LayerMax)
            ?? Terrain.HighestFloor(zone.Structure, x, z);
        _session.PushHistory("place");
        var obj = new PlacedObject { Kind = kind, X = x, Y = floor ?? 1.0, Z = z };
        _session.Project.AddObject(obj, zone);
        _session.SelectedObject = zone.Objects.Count - 1;
        _session.NotifyChanged();
        ShowStatus($"{kind} placé en {x:0.##} / {obj.Y:0.##} / {z:0.##}");
        RefreshPreviewIfAuto();
    }

    // -- object coordinates ----------------------------------------------

    private void OnObjectCoordinateKey(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || sender is not TextBox box)
        {
            return;
        }

        CommitObjectCoordinate(box);
        TopView.Focus();
        e.Handled = true;
    }

    private void OnObjectCoordinateCommit(object? sender, RoutedEventArgs e)
    {
        if (sender is TextBox box)
        {
            CommitObjectCoordinate(box);
        }
    }

    private void CommitObjectCoordinate(TextBox box)
    {
        if (_updating || box.Tag is not string axis || box.DataContext is not ObjectRow row)
        {
            return;
        }

        // a drag that lost its release is saved first, then the text is read
        FinishScrub();

        // after an undo, a redo or a delete this row can point at a gone object
        if (!_session.Project.CurrentZone.Objects.Contains(row.Object))
        {
            RefreshUi();
            return;
        }

        string text = (box.Text ?? string.Empty).Trim().Replace(',', '.');
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value))
        {
            RefreshUi();
            return;
        }

        if (Math.Abs(AxisValue(row.Object, axis) - value) < 1e-9)
        {
            return;
        }

        PlacedObject obj = row.Object;
        double ox = obj.X, oy = obj.Y, oz = obj.Z;
        _session.PushHistory("edit");
        SetAxis(obj, axis, value);
        MoveAutoCoins(_session.Project.CurrentZone, obj, ox, oy, oz);
        _session.NotifyChanged();
        ShowStatus($"{obj.Kind} : {axis} = {value:0.##}");
        RefreshPreviewIfAuto();
    }

    // -- coordinate scrubbing --------------------------------------------

    /// <summary>
    /// Hold a coordinate cell and move the mouse up or down to change it by
    /// steps of 0.5. The map and the preview follow every step; the history
    /// entry is written once, on release.
    /// </summary>
    private void OnCellPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        FinishScrub();   // a drag whose release was lost ends here
        if (!e.GetCurrentPoint(null).Properties.IsLeftButtonPressed)
        {
            return;
        }

        if (CellFrom(e.Source) is not { } box || box.Tag is not string axis
            || box.DataContext is not ObjectRow row
            || !_session.Project.CurrentZone.Objects.Contains(row.Object))
        {
            return;
        }

        _scrubBox = box;
        _scrubObject = row.Object;
        _scrubAxis = axis;
        _scrubStartY = e.GetPosition(box).Y;
        _scrubLastY = _scrubStartY;
        _scrubStart = AxisValue(row.Object, axis);
        _scrubValue = _scrubStart;
        _scrubbing = false;
        _scrubPointer = e.Pointer;
    }

    private void OnCellPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_scrubBox is null || _scrubObject is null)
        {
            return;
        }

        if (!e.GetCurrentPoint(null).Properties.IsLeftButtonPressed)
        {
            // the release never came back (lost capture, minimised window)
            FinishScrub();
            return;
        }

        Point position = e.GetPosition(_scrubBox);
        if (!_scrubbing)
        {
            if (Math.Abs(_scrubStartY - position.Y) < 3)
            {
                return;   // still a plain click: the caret and the typing work
            }

            _scrubbing = true;
            e.Pointer.Capture(_scrubBox);   // keep the moves even outside the row
        }

        e.Handled = true;   // do not select the text of the cell
        double jump = position.Y - _scrubLastY;
        _scrubLastY = position.Y;
        if (Math.Abs(jump) > 120)
        {
            // the pointer teleported (window minimised, focus lost): move the
            // origin with it so the value does not follow the jump
            _scrubStartY += jump;
            return;
        }

        double value = _scrubStart + (Math.Round((_scrubStartY - position.Y) / 6.0) * 0.5);   // 6 px per half block
        if (Math.Abs(value - _scrubValue) < 1e-9)
        {
            return;
        }

        _scrubValue = value;
        SetAxis(_scrubObject, _scrubAxis, value);
        _scrubBox.Text = Number(value);

        // the rows are not rebuilt here or the dragged cell would be destroyed
        Zone zone = _session.Project.CurrentZone;
        TopView.SetObjects(zone.Objects);
        TopView.SetSelected(zone.Objects.IndexOf(_scrubObject));
        StatusText.Text = $"{_scrubObject.Kind} : {_scrubAxis} = {Number(value)}";
        RefreshPreviewIfAuto();
    }

    private void OnCellPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_scrubBox is null)
        {
            return;
        }

        if (_scrubbing)
        {
            e.Handled = true;
        }

        FinishScrub();   // a plain click only closes the state, it writes nothing
    }

    /// <summary>
    /// End a drag and write its single history entry. Safe to call at any
    /// time: with no drag in progress it does nothing, and a drag that never
    /// got its release is saved here as well.
    /// </summary>
    private void FinishScrub()
    {
        IPointer? pointer = _scrubPointer;
        PlacedObject? obj = _scrubObject;
        string axis = _scrubAxis;
        double start = _scrubStart;
        double value = _scrubValue;
        bool moved = _scrubbing;
        _scrubBox = null;
        _scrubObject = null;
        _scrubPointer = null;
        _scrubbing = false;
        pointer?.Capture(null);

        if (obj is null || !moved || Math.Abs(value - start) < 1e-9)
        {
            return;
        }

        if (!_session.Project.CurrentZone.Objects.Contains(obj))
        {
            RefreshUi();   // an undo ran during the drag
            return;
        }

        // one history entry for the whole drag: snapshot the position it started at
        SetAxis(obj, axis, start);
        _session.PushHistory("drag coordinate");
        SetAxis(obj, axis, value);
        _session.NotifyChanged();   // rebuilds the rows from the model
        ShowStatus($"{obj.Kind} : {axis} = {Number(value)}");
        RefreshPreviewIfAuto();
    }

    /// <summary>The cell under the pointer: the box itself or a part inside it.</summary>
    private static TextBox? CellFrom(object? source) =>
        source as TextBox ?? (source as Visual)?.FindAncestorOfType<TextBox>();

    private void OnTogglePreview(object? sender, RoutedEventArgs e)
    {
        if (sender != PreviewToggle)
        {
            PreviewToggle.IsChecked = false;   // "vue surface plein écran"
        }

        ApplyPreviewVisibility();
    }

    private void OnToggleRealIcons(object? sender, RoutedEventArgs e)
    {
        bool on = RealIconsToggle.IsChecked == true;
        _session.SetRealIcons3D(on);
        Overlay.UseRealIcons = on;
        Overlay.InvalidateVisual();
    }

    private void ApplyPreviewVisibility()
    {
        bool show = PreviewToggle.IsChecked == true;
        PreviewColumn.IsVisible = show;
        Grid.SetColumnSpan(TopViewHost, show ? 1 : 2);
        if (show)
        {
            Dispatcher.UIThread.Post(RenderPreview, DispatcherPriority.Background);
        }
        else
        {
            // the map only gets its new size after the layout pass
            Dispatcher.UIThread.Post(() => TopView.Fit(), DispatcherPriority.Background);
        }
    }

    private void OnUndoClick(object? sender, RoutedEventArgs e) => UndoObjects();

    private void OnRedoClick(object? sender, RoutedEventArgs e) => RedoObjects();

    private void UndoObjects()
    {
        if (!_session.Undo())
        {
            ShowStatus("rien à annuler");
            return;
        }

        TopView.SetSelected(-1);
        RefreshPreviewIfAuto();
    }

    private void RedoObjects()
    {
        if (!_session.Redo())
        {
            ShowStatus("rien à rétablir");
            return;
        }

        TopView.SetSelected(-1);
        RefreshPreviewIfAuto();
    }

    private void OnMarkerDragStarted(int index)
    {
        _session.PushHistory("drag");
        _dragModificationCounted = false;
    }

    private void OnObjectCellFocused(object? sender, GotFocusEventArgs e)
    {
        if (_updating)
        {
            return;
        }

        if (sender is not TextBox box || box.DataContext is not ObjectRow row)
        {
            return;
        }

        int index = _session.Project.CurrentZone.Objects.IndexOf(row.Object);
        if (index >= 0)
        {
            SelectObject(index);
        }
    }

    private async void OnEditSign(object? sender, RoutedEventArgs e)
    {
        Zone zone = _session.Project.CurrentZone;
        if (_session.SelectedObject < 0 || _session.SelectedObject >= zone.Objects.Count)
        {
            ShowStatus("sélectionnez d'abord un panneau dans la liste");
            return;
        }

        PlacedObject obj = zone.Objects[_session.SelectedObject];
        if (obj.Kind != ProjectNames.SignKind)
        {
            ShowStatus("l'objet sélectionné n'est pas un panneau");
            return;
        }

        List<string>? pages = await SignTextWindow.EditAsync(this, obj.Pages);
        if (pages is null)
        {
            return;
        }

        _session.PushHistory("sign");
        obj.Pages = pages;
        _session.NotifyChanged();
        ShowStatus($"panneau : {pages.Count} page(s)");
        RefreshPreviewIfAuto();
    }

    private void OnPlaceObject(object? sender, RoutedEventArgs e)
    {
        string kind = _toolKind ?? "coin";
        Zone zone = _session.Project.CurrentZone;
        Structure? structure = zone.Structure;
        double x = Math.Max(0.5, zone.Size.X / 2.0 + 0.5);
        double z = Math.Max(0.5, zone.Size.Z / 2.0 + 0.5);
        double? floor = Terrain.TopFloor(structure, x, z, TopView.LayerMin, TopView.LayerMax)
            ?? Terrain.HighestFloor(structure, x, z);
        _session.PushHistory("add");
        var obj = new PlacedObject { Kind = kind, X = x, Y = floor ?? 1.0, Z = z };
        _session.Project.AddObject(obj, zone);
        _session.SelectedObject = zone.Objects.Count - 1;
        _session.NotifyChanged();
        RefreshPreviewIfAuto();
    }

    private void OnRotateObject(object? sender, RoutedEventArgs e)
    {
        Zone zone = _session.Project.CurrentZone;
        if (_session.SelectedObject < 0 || _session.SelectedObject >= zone.Objects.Count)
        {
            return;
        }

        PlacedObject obj = zone.Objects[_session.SelectedObject];
        _session.PushHistory("rotate");
        obj.Facing = (obj.Facing + 90) % 360;
        _session.NotifyChanged();
    }

    private void OnDeleteObject(object? sender, RoutedEventArgs e)
    {
        Zone zone = _session.Project.CurrentZone;
        if (_session.SelectedObject < 0 || _session.SelectedObject >= zone.Objects.Count)
        {
            return;
        }

        PlacedObject removed = zone.Objects[_session.SelectedObject];
        _session.PushHistory("delete");
        if (removed.Kind == ProjectNames.SecretKind)
        {
            // the yellow coin of a secret leaves with it
            zone.Objects.RemoveAll(o => o.AutoCoin && o.Kind == "coin"
                                        && SamePlace(o, removed.X, removed.Y, removed.Z));
        }

        zone.Objects.Remove(removed);
        _session.SelectedObject = -1;
        _session.NotifyChanged();
        RefreshPreviewIfAuto();
    }

    private void OnObjectSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (_updating)
        {
            return;
        }

        ObjectRow? row = ObjectList.SelectedItem as ObjectRow;
        _session.SelectedObject = row?.Index ?? -1;
        TopView.SetSelected(_session.SelectedObject);
        SyncTeleportTarget();
        UpdateObjectPanels();
    }

    /// <summary>
    /// The configuration controls of the selected object only: the sign text
    /// button, the teleport destination and the secret channel box.
    /// </summary>
    private void UpdateObjectPanels()
    {
        Zone zone = _session.Project.CurrentZone;
        PlacedObject? obj = _session.SelectedObject >= 0 && _session.SelectedObject < zone.Objects.Count
            ? zone.Objects[_session.SelectedObject]
            : null;
        bool sign = obj?.Kind == ProjectNames.SignKind;
        bool warp = obj is not null && ProjectNames.IsWarp(obj.Kind);
        bool secret = obj?.Kind == ProjectNames.SecretTpKind;
        bool teleporter = warp || secret;
        SignButton.IsVisible = sign;
        ObjectOptionsTabs.IsVisible = teleporter;
        // a pipe warps, but it has no particle option
        ParticlesTab.IsVisible = obj?.Kind != ProjectNames.WarpPipeKind;
        WarpPanel.IsVisible = warp;
        ChannelPanel.IsVisible = secret;
        if (secret && obj is not null && ChannelBox.Text != obj.Channel)
        {
            ChannelBox.Text = obj.Channel;
        }

        (int Slot, string DefaultName)? starTarget = obj is not null
            ? LevelObjects.StarNameTarget(zone, _session.SelectedObject)
            : null;
        StarNamePanel.IsVisible = starTarget is not null;

        // nested in RefreshUi: keep the outer guard up
        bool previous = _updating;
        _updating = true;
        try
        {
            ParticlesBox.IsChecked = obj?.Particles == true;
            if (starTarget is { } target)
            {
                _starNameSlot = target.Slot;
                StarNameBox.Watermark = target.DefaultName;
                string preset = target.Slot < zone.StarNames.Count
                    ? zone.StarNames[target.Slot] ?? ""
                    : "";
                if (StarNameBox.Text != preset)
                {
                    StarNameBox.Text = preset;
                }
            }
            else
            {
                _starNameSlot = -1;
            }
        }
        finally
        {
            _updating = previous;
        }
    }

    private void OnParticlesChanged(object? sender, RoutedEventArgs e)
    {
        if (_updating)
        {
            return;
        }

        Zone zone = _session.Project.CurrentZone;
        if (_session.SelectedObject < 0 || _session.SelectedObject >= zone.Objects.Count)
        {
            return;
        }

        PlacedObject obj = zone.Objects[_session.SelectedObject];
        if (obj.Kind is not ("teleporter" or ProjectNames.SecretTpKind))
        {
            return;
        }

        bool on = ParticlesBox.IsChecked == true;
        if (obj.Particles == on)
        {
            return;
        }

        _session.PushHistory("particles");
        obj.Particles = on;
        _session.NotifyChanged();
        ShowStatus(on ? "particules activées" : "particules désactivées");
        RefreshPreviewIfAuto();
    }

    private void OnChannelKey(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || sender is not TextBox box)
        {
            return;
        }

        CommitChannel(box);
        e.Handled = true;
    }

    private void OnChannelCommit(object? sender, RoutedEventArgs e)
    {
        if (sender is TextBox box)
        {
            CommitChannel(box);
        }
    }

    /// <summary>The channel is always lowercase: the text is rewritten on blur.</summary>
    private void CommitChannel(TextBox box)
    {
        if (_updating)
        {
            return;
        }

        Zone zone = _session.Project.CurrentZone;
        if (_session.SelectedObject < 0 || _session.SelectedObject >= zone.Objects.Count)
        {
            return;
        }

        PlacedObject obj = zone.Objects[_session.SelectedObject];
        if (obj.Kind != ProjectNames.SecretTpKind)
        {
            return;
        }

        string channel = ProjectNames.NormalizeChannel(box.Text ?? "");
        if (box.Text != channel)
        {
            box.Text = channel;
        }

        if (obj.Channel == channel)
        {
            return;
        }

        _session.PushHistory("channel");
        obj.Channel = channel;
        _session.NotifyChanged();
        ShowStatus(channel.Length == 0 ? "canal vide" : "canal " + channel);
    }

    private void OnStarNameKey(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || sender is not TextBox box)
        {
            return;
        }

        CommitStarName(box);
        e.Handled = true;
    }

    private void OnStarNameCommit(object? sender, RoutedEventArgs e)
    {
        if (sender is TextBox box)
        {
            CommitStarName(box);
        }
    }

    /// <summary>Rename the star of the selected star source in its slot.</summary>
    private void CommitStarName(TextBox box)
    {
        if (_updating || _starNameSlot < 0)
        {
            return;
        }

        Zone zone = _session.Project.CurrentZone;
        int slot = _starNameSlot;
        string name = (box.Text ?? "").Trim();
        if (name.Length > 24)
        {
            name = name[..24];
        }

        bool previous = _updating;
        _updating = true;
        try
        {
            if (box.Text != name)
            {
                box.Text = name;
            }
        }
        finally
        {
            _updating = previous;
        }

        string current = slot < zone.StarNames.Count ? zone.StarNames[slot] ?? "" : "";
        if (current == name)
        {
            return;
        }

        _session.PushHistory("star_name");
        while (zone.StarNames.Count <= slot)
        {
            zone.StarNames.Add("");
        }

        zone.StarNames[slot] = name;
        while (zone.StarNames.Count > 0 && zone.StarNames[^1].Length == 0)
        {
            zone.StarNames.RemoveAt(zone.StarNames.Count - 1);
        }

        _session.NotifyChanged();
        ShowStatus(name.Length == 0 ? "nom d'étoile par défaut" : "nom d'étoile : " + name);
        RefreshPreviewIfAuto();
    }

    private async void OnEditStars(object? sender, RoutedEventArgs e)
    {
        Zone zone = _session.Project.CurrentZone;
        (List<string> Order, List<string> Names)? result = await StarConfigWindow.EditAsync(this, zone);
        if (result is not { } value)
        {
            return;
        }

        _session.PushHistory("stars");
        zone.StarOrder = value.Order;
        zone.StarNames = value.Names;
        _session.NotifyChanged();
        ShowStatus($"étoiles : {value.Order.Count} source(s)");
        RefreshPreviewIfAuto();
    }

    private void OnObjectFilterChanged(object? sender, TextChangedEventArgs e)
    {
        _objectFilter = ObjectFilterBox.Text ?? string.Empty;
        FillObjectList();
    }

    private void SyncTeleportTarget()
    {
        Zone zone = _session.Project.CurrentZone;
        bool isTeleporter = _session.SelectedObject >= 0
                            && _session.SelectedObject < zone.Objects.Count
                            && ProjectNames.IsWarp(zone.Objects[_session.SelectedObject].Kind);
        int index = 0;
        if (isTeleporter)
        {
            PlacedObject obj = zone.Objects[_session.SelectedObject];
            index = _teleportTargets.FindIndex(t => t.Zone == obj.Target && t.Area == obj.TargetArea);
            if (index < 0)
            {
                index = _teleportTargets.FindIndex(t => t.Zone == obj.Target);
            }

            if (index < 0)
            {
                index = 0;
            }
        }

        TeleportTargetCombo.IsEnabled = isTeleporter;
        bool previous = _updating;
        _updating = true;
        try
        {
            TeleportTargetCombo.SelectedIndex = index;
        }
        finally
        {
            _updating = previous;
        }
    }

    private void OnTeleportTargetChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_updating)
        {
            return;
        }

        Zone zone = _session.Project.CurrentZone;
        if (_session.SelectedObject < 0 || _session.SelectedObject >= zone.Objects.Count)
        {
            return;
        }

        PlacedObject obj = zone.Objects[_session.SelectedObject];
        if (!ProjectNames.IsWarp(obj.Kind))
        {
            return;
        }

        int index = TeleportTargetCombo.SelectedIndex;
        if (index < 0 || index >= _teleportTargets.Count)
        {
            return;
        }

        (int target, int targetArea) = _teleportTargets[index];
        if (target == obj.Target && targetArea == obj.TargetArea)
        {
            return;
        }

        _session.PushHistory("teleport target");
        obj.Target = target;
        obj.TargetArea = targetArea;
        _session.NotifyChanged();
        RefreshPreviewIfAuto();
    }

    private void OnDuplicateObject(object? sender, RoutedEventArgs e)
    {
        Zone zone = _session.Project.CurrentZone;
        if (_session.SelectedObject < 0 || _session.SelectedObject >= zone.Objects.Count)
        {
            ShowStatus("sélectionnez d'abord un objet");
            return;
        }

        Structure? structure = zone.Structure;
        if (structure is null)
        {
            ShowStatus("importez d'abord une structure");
            return;
        }

        PlacedObject source = zone.Objects[_session.SelectedObject];
        (int sx, _, int sz) = structure.Size;
        double x = source.X + 1, y = source.Y, z = source.Z;
        bool placed = false;
        foreach ((int dx, int dz) in new[] { (0, -1), (1, 0), (0, 1), (-1, 0), (1, -1), (1, 1), (-1, 1), (-1, -1) })
        {
            double nx = source.X + dx, nz = source.Z + dz;
            if (nx < 0 || nz < 0 || nx >= sx || nz >= sz)
            {
                continue;
            }

            List<double> levels = LevelObjects.FloorLevels(structure, nx, nz);
            if (levels.Count == 0)
            {
                continue;
            }

            x = nx;
            z = nz;
            y = levels.OrderBy(level => Math.Abs(level - source.Y)).First();
            placed = true;
            break;
        }

        _ = placed;
        _session.PushHistory("duplicate");
        PlacedObject copy = source.Clone();
        copy.X = x;
        copy.Y = y;
        copy.Z = z;
        // a duplicated secret keeps its yellow coin, like a placed one
        if (copy.Kind == ProjectNames.SecretKind)
        {
            zone.Objects.Add(new PlacedObject
                { Kind = "coin", X = x, Y = y, Z = z, Facing = copy.Facing, AutoCoin = true });
        }

        zone.Objects.Add(copy);
        _session.SelectedObject = zone.Objects.Count - 1;
        _session.NotifyChanged();
        ShowStatus($"{copy.Kind} dupliqué en {x:0.##} / {y:0.##} / {z:0.##}");
        RefreshPreviewIfAuto();
    }

    private void OnSkyboxChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_updating || SkyboxCombo.SelectedIndex < 0 || SkyboxCombo.SelectedIndex >= SkyboxChoices.Length)
        {
            return;
        }

        Zone zone = _session.Project.CurrentZone;
        int value = SkyboxChoices[SkyboxCombo.SelectedIndex].Value;
        if (zone.Skybox == value)
        {
            return;
        }

        zone.Skybox = value;
        _session.NotifyChanged();
        RefreshPreviewIfAuto();
    }

    private async void OnPickSkyboxImage(object? sender, RoutedEventArgs e)
    {
        IReadOnlyList<IStorageFile> files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Image de skybox",
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("Images")
                {
                    Patterns = new[] { "*.png", "*.jpg", "*.jpeg", "*.webp", "*.bmp" },
                },
            },
        });
        IStorageFile? file = files.FirstOrDefault();
        if (file is null)
        {
            return;
        }

        try
        {
            byte[] data = await File.ReadAllBytesAsync(file.Path.LocalPath);
            if (data.Length > 16 * 1024 * 1024)
            {
                throw new InvalidOperationException("16 Mo maximum");
            }

            if (MCintoSM64.Core.Imaging.Bitmap.Decode(data) is null)
            {
                throw new InvalidOperationException("image illisible");
            }

            Zone zone = _session.Project.CurrentZone;
            zone.Skybox = Zone.SkyboxCustom;
            zone.SkyboxName = Path.GetFileName(file.Path.LocalPath);
            zone.SkyboxBytes = data;
            _session.NotifyChanged();
            ShowStatus("skybox : " + zone.SkyboxName);
            RefreshPreviewIfAuto();
        }
        catch (Exception exception)
        {
            await ShowMessage("Image de skybox", exception.Message);
        }
    }

    private void OnClearSkyboxImage(object? sender, RoutedEventArgs e)
    {
        Zone zone = _session.Project.CurrentZone;
        zone.Skybox = Zone.SkyboxDefault;
        zone.SkyboxName = "";
        zone.SkyboxBytes = Array.Empty<byte>();
        _session.NotifyChanged();
        RefreshPreviewIfAuto();
    }

    private void OnMarkerSelected(int index)
    {
        if (index >= 0 && index < _session.Project.CurrentZone.Objects.Count)
        {
            SelectObject(index);
        }
    }

    private void OnMarkerDragged(int index, double x, double z)
    {
        Zone zone = _session.Project.CurrentZone;
        if (index < 0 || index >= zone.Objects.Count)
        {
            return;
        }

        PlacedObject obj = zone.Objects[index];
        double ox = obj.X, oy = obj.Y, oz = obj.Z;
        Structure? structure = zone.Structure;
        double? floor = obj.Kind is "spawn" or "teleporter" or ProjectNames.WarpPipeKind
                        or ProjectNames.SecretTpKind
                        or "redstarspot" or "secretspot"
            ? Terrain.NearestFloorAny(structure, x, z, obj.Y)
            : null;
        obj.X = Math.Round(x * 4) / 4;
        obj.Z = Math.Round(z * 4) / 4;
        if (floor is not null)
        {
            obj.Y = floor.Value;
        }

        MoveAutoCoins(zone, obj, ox, oy, oz);
        if (!_dragModificationCounted)
        {
            // the whole drag is one modification, not one per mouse move
            _dragModificationCounted = true;
            _session.NoteModification();
        }

        _session.NotifyChanged(modification: false);
        FillObjectList();
        RefreshPreviewIfAuto();
    }

    /// <summary>Move the selected object to the next floor above or below.</summary>
    private void MoveSelectedFloor(int direction)
    {
        Zone zone = _session.Project.CurrentZone;
        if (_session.SelectedObject < 0 || _session.SelectedObject >= zone.Objects.Count)
        {
            ShowStatus("sélectionnez d'abord un objet dans la liste");
            return;
        }

        if (zone.Structure is null)
        {
            ShowStatus("importez d'abord une structure");
            return;
        }

        PlacedObject obj = zone.Objects[_session.SelectedObject];
        int need = ProjectNames.MarkerKinds.Contains(obj.Kind) ? Terrain.MinHeadroom : 0;
        double? floor = Terrain.NearestFloor(zone.Structure, obj.X, obj.Z, obj.Y, direction, need);
        if (floor is null)
        {
            ShowStatus(direction > 0
                ? $"pas d'étage au-dessus de {obj.Y:0.##}"
                : $"pas d'étage en dessous de {obj.Y:0.##}");
            return;
        }

        _session.PushHistory("floor");
        double oldY = obj.Y;
        obj.Y = floor.Value;
        MoveAutoCoins(zone, obj, obj.X, oldY, obj.Z);
        _session.NotifyChanged();
        ShowStatus($"{obj.Kind} : y = {obj.Y:0.##} ({(direction > 0 ? "étage au-dessus" : "étage en dessous")})");
        RefreshPreviewIfAuto();
    }

    private void OnFloorUp(object? sender, RoutedEventArgs e) => MoveSelectedFloor(1);

    private void OnFloorDown(object? sender, RoutedEventArgs e) => MoveSelectedFloor(-1);

    // ------------------------------------------------------------------
    // Settings
    // ------------------------------------------------------------------

    private void OnSettingChanged(object? sender, EventArgs e)
    {
        if (_updating)
        {
            return;
        }

        Project project = _session.Project;
        if (sender == ScaleBox)
        {
            project.Scale = (int)(ScaleBox.Value ?? Project.ScaleDefault);
            MarioHint.Text = $"Mario mesure 160 unités = {160.0 / project.Scale:0.00} bloc";
        }
        else if (sender == AlphaBox)
        {
            project.Alpha = AlphaBox.IsChecked == true;
        }
        else if (sender == CollisionBox)
        {
            project.Collision = CollisionBox.IsChecked == true;
        }
        else if (sender == OptimizeBox)
        {
            project.Optimize = OptimizeBox.IsChecked == true;
        }
        else if (sender == CullBox)
        {
            project.Cull = CullBox.IsChecked == true;
        }
        else if (sender == TexturesBox)
        {
            project.Textures = TexturesBox.IsChecked == true;
        }
        else if (sender == TpMarkerBox)
        {
            project.TpMarker = TpMarkerBox.IsChecked == true;
        }
        else if (sender == DevLogBox)
        {
            project.DevLog = DevLogBox.IsChecked == true;
        }
        else if (sender == WorldLimitBox)
        {
            project.CurrentZone.WorldLimit = WorldLimitBox.IsChecked == true;
        }
        else if (sender == ProjectSurfaceCombo && ProjectSurfaceCombo.SelectedItem is string surface)
        {
            project.Surface = surface;
        }

        bool geometry = sender == AlphaBox || sender == OptimizeBox || sender == CullBox
                        || sender == ScaleBox || sender == WorldLimitBox;
        if (geometry)
        {
            _session.InvalidateMesh();
        }

        _session.NotifyChanged();
        UpdateStats();
        RefreshPreviewIfAuto();
    }

    private async void OnPickAssets(object? sender, RoutedEventArgs e)
    {
        IReadOnlyList<IStorageFolder> folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Dossier des textures Minecraft (contient textures/block)",
            AllowMultiple = false,
            SuggestedStartLocation = await TryFolder("textures"),
        });
        IStorageFolder? folder = folders.FirstOrDefault();

        if (folder is null)
        {
            return;
        }

        string path = folder.Path.LocalPath;
        string? resolved = BlockTextures.FindAssetsDir(path);
        _session.SetAssetsDir(resolved ?? path, path);   // scans the pack for new block names
        _session.InvalidateMesh();
        RefreshUi();
        RefreshPreviewIfAuto();
    }

    private void OnOpenLog(object? sender, RoutedEventArgs e)
    {
        try
        {
            // open with the OS handler, never inside the app
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = Log.FilePath,
                UseShellExecute = true,
            });
        }
        catch (Exception exception)
        {
            ShowStatus("log introuvable : " + exception.Message);
        }
    }

    /// <summary>Write the current layer cut into both fields and the map.</summary>
    private void ApplyLayerRange()
    {
        int layers = Math.Max(1, _session.Project.CurrentZone.Size.Y);
        _layerMin = Math.Clamp(_layerMin, 0, layers - 1);
        _layerMax = _layerMax < 0 ? -1 : Math.Clamp(_layerMax, _layerMin, layers - 1);
        _session.LayerMin = _layerMin;
        _session.LayerMax = _layerMax;
        TopView.SetLayerRange(_layerMin, _layerMax < 0 ? null : _layerMax);
        LayerMinText.Text = _layerMin.ToString(CultureInfo.InvariantCulture);
        LayerMaxText.Text = _layerMax < 0 ? "toutes" : _layerMax.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// − and + of the two layer fields. Shift turns one step into ten, so
    /// Shift + click always moves the cut by ten layers.
    /// </summary>
    private void OnLayerStep(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag })
        {
            return;
        }

        string[] parts = tag.Split(':');
        if (parts.Length != 2 || !int.TryParse(parts[1], out int direction))
        {
            return;
        }

        int step = _shiftDown ? 10 : 1;
        int layers = Math.Max(1, _session.Project.CurrentZone.Size.Y);
        if (parts[0] == "min")
        {
            int high = _layerMax < 0 ? layers - 1 : _layerMax;
            _layerMin = Math.Clamp(_layerMin + (direction * step), 0, high);
        }
        else
        {
            // -1 is "toutes": it behaves as the top layer for a step
            int low = _layerMax < 0 ? layers - 1 : _layerMax;
            int target = Math.Clamp(low + (direction * step), _layerMin, layers - 1);
            _layerMax = target >= layers - 1 && direction > 0 ? -1 : target;
        }

        ApplyLayerRange();
        ShowStatus(_layerMax < 0
            ? $"couches {_layerMin} à toutes"
            : $"couches {_layerMin} à {_layerMax}");
        RefreshPreviewIfAuto();
    }

    private void OnLayerTextKey(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
        {
            return;
        }

        CommitLayerText();
        e.Handled = true;
    }

    private void OnLayerTextBlur(object? sender, RoutedEventArgs e) => CommitLayerText();

    /// <summary>Read both layer fields; a wrong or empty number keeps the old value.</summary>
    private void CommitLayerText()
    {
        if (_updating)
        {
            return;
        }

        int layers = Math.Max(1, _session.Project.CurrentZone.Size.Y);
        if (int.TryParse(LayerMinText.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int low))
        {
            _layerMin = low;
        }

        if (int.TryParse(LayerMaxText.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int high))
        {
            _layerMax = high;
        }
        else if ((LayerMaxText.Text ?? "").Trim().Length == 0
                 || (LayerMaxText.Text ?? "").Trim() is "toutes" or "all")
        {
            _layerMax = -1;
        }

        ApplyLayerRange();
        RefreshPreviewIfAuto();
    }

    private void OnFitTopView(object? sender, RoutedEventArgs e) => TopView.Fit();

    // ------------------------------------------------------------------
    // Affichage : visibilité des icônes
    // ------------------------------------------------------------------

    private void BuildIconsMenu()
    {
        IconsMenu.Items.Clear();
        IconsMenu.Items.Add(IconMenuItem("Tout afficher", "cmd:show"));
        IconsMenu.Items.Add(IconMenuItem("Tout masquer", "cmd:hide"));
        IconsMenu.Items.Add(new Separator());
        AddIconCategory("Mobs", ProjectNames.EnemyKinds);
        AddIconCategory("Boss", ProjectNames.BossKinds);
        AddIconCategory("Objets", ProjectNames.ItemKinds);
        AddIconCategory("Décor", ProjectNames.DecorKinds);
        AddIconCategory("Objectif", ProjectNames.GoalKinds);
    }

    private void AddIconCategory(string title, IEnumerable<string> kinds)
    {
        var parent = new MenuItem { Header = title };
        foreach (string kind in kinds)
        {
            parent.Items.Add(IconMenuItem(null, kind));
        }

        IconsMenu.Items.Add(parent);
    }

    /// <summary>One row: a green tick when the kind is shown, a red cross when hidden.</summary>
    private MenuItem IconMenuItem(string? label, string tag)
    {
        bool command = tag.StartsWith("cmd:", StringComparison.Ordinal);
        bool visible = command || Services.IconVisibility.IsVisible(tag);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        // a command row is not a kind: it gets no tick, only the colour of its state
        row.Children.Add(new TextBlock
        {
            Text = command ? "" : visible ? "✓" : "✗",
            Width = 12,
            FontWeight = FontWeight.Bold,
            Foreground = new SolidColorBrush(Color.Parse(visible ? "#4CAF50" : "#E5484D")),
            VerticalAlignment = VerticalAlignment.Center,
        });

        if (command)
        {
            row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        }
        else
        {
            // the tile of both views, small enough for a menu row
            (byte R, byte G, byte B) colour = ObjectStyle.For(tag).Colour;
            row.Children.Add(new IconTileControl(
                tag, null, Color.FromRgb(colour.R, colour.G, colour.B), side: 16, badge: false));
            row.Children.Add(new TextBlock
            {
                Text = PaletteWindow.LabelFor(tag),
                VerticalAlignment = VerticalAlignment.Center,
            });
        }

        var item = new MenuItem { Header = row, Tag = tag };
        // the header is a panel: give the menu item a readable name
        AutomationProperties.SetName(item, command ? label ?? tag : PaletteWindow.LabelFor(tag));
        item.Click += OnIconVisibilityClicked;
        return item;
    }

    private void OnIconVisibilityClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string tag })
        {
            return;
        }

        if (tag == "cmd:show")
        {
            Services.IconVisibility.SetAll(ProjectNames.ObjectKinds, true);
            ShowStatus("toutes les icônes sont affichées");
        }
        else if (tag == "cmd:hide")
        {
            Services.IconVisibility.SetAll(ProjectNames.ObjectKinds, false);
            ShowStatus("toutes les icônes sont masquées");
        }
        else
        {
            bool visible = !Services.IconVisibility.IsVisible(tag);
            Services.IconVisibility.Set(tag, visible);
            ShowStatus($"icône {(visible ? "affichée" : "masquée")} : {PaletteWindow.LabelFor(tag)}");
        }

        // the click comes from an item of the menu being rebuilt: do it after
        // the menu has closed, or its own tear-down fights the rebuild
        Dispatcher.UIThread.Post(() =>
        {
            BuildIconsMenu();
            // the export never reads this list: a hidden object is still in the mod
            TopView.InvalidateVisual();
            Overlay.InvalidateVisual();
        });
    }

    // ------------------------------------------------------------------
    // Preview
    // ------------------------------------------------------------------

    private void OnAutoRenderChanged(object? sender, RoutedEventArgs e)
    {
        _session.AutoRender = AutoRenderBox.IsChecked == true;
        _session.Folders.SetAutoRender(_session.AutoRender);
        if (_session.AutoRender)
        {
            RenderPreview();
        }
    }

    private void OnRendererChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_updating)
        {
            return;
        }

        _session.RenderChoice = RendererCombo.SelectedIndex switch
        {
            1 => "gpu",
            2 => "vulkan",
            3 => "software",
            _ => "auto",
        };
        _session.Folders.SetRenderBackend(_session.RenderChoice);
        _gpuFailed = false;
        _vulkanFailed = false;
        _frames.Reset();
        RenderPreview();
    }

    private void OnFpsLimitChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_updating)
        {
            return;
        }

        int limit = FpsLimitCombo.SelectedIndex switch { 1 => 30, 2 => 0, _ => 60 };
        _session.SetFpsLimit(limit);
        _frames.Limit = limit;
        _frames.Reset();
    }

    private void RefreshPreviewIfAuto()
    {
        if (_session.AutoRender)
        {
            RenderPreview();
        }
        else
        {
            PreviewStats.Text = "Modifications non rendues — cliquer sur Rendre";
        }
    }

    private void OnRender(object? sender, RoutedEventArgs e) => RenderPreview();

    private Border PreviewArea => this.FindControl<Border>("PreviewHost")
                                 ?? throw new InvalidOperationException("PreviewHost missing");

    private void RenderPreview()
    {
        if (PreviewArea.Bounds.Width < 20 || PreviewArea.Bounds.Height < 20)
        {
            return;
        }

        int width = Math.Max(64, (int)PreviewArea.Bounds.Width);
        int height = Math.Max(64, (int)PreviewArea.Bounds.Height);
        // a cheap orbit frame queued or rendering when this full frame starts is
        // abandoned: it must not land on top of the full picture later
        _renderRevision++;
        _quickPending = null;
        if (_logFrames)
        {
            Log.Info($"full frame started: {width}x{height} {_session.RenderChoice}");
        }

        PreviewScene scene = _session.BuildScene(width, height);
        Overlay.SetScene(scene);

        if (_session.RenderChoice == "vulkan" && !_vulkanFailed)
        {
            RenderVulkan(scene);
            return;
        }

        bool wantGpu = _session.RenderChoice is "auto" or "gpu" && !_gpuFailed;
        if (wantGpu)
        {
            PreviewImage.IsVisible = false;
            GpuPreview.IsVisible = true;
            GpuPreview.SetScene(scene);
            if (GpuPreview.IsBroken)
            {
                _gpuFailed = true;
                ShowStatus("OpenGL indisponible : " + GpuPreview.LastError + " — essai de Vulkan");
                if (!_vulkanFailed && VulkanPreviewRenderer.IsAvailable)
                {
                    RenderVulkan(scene);
                    return;
                }

                RenderSoftware(scene);
                return;
            }

            BackendText.Text = "GPU · " + GpuPreview.RendererName;
            _backendLabel = "GPU";
            _frames.Record(FrameRate.NowMs);
            _renderRevision++;   // the full frame is on screen now
            return;
        }

        GpuPreview.IsVisible = false;
        if (_session.RenderChoice is "auto" or "gpu" && _gpuFailed && !_vulkanFailed
            && VulkanPreviewRenderer.IsAvailable)
        {
            RenderVulkan(scene);
            return;
        }

        RenderSoftware(scene);
    }

    /// <summary>
    /// Vulkan path: the frame is rendered offscreen and shown as a bitmap, so it
    /// goes through the same code as a software frame.
    /// </summary>
    private async void RenderVulkan(PreviewScene scene)
    {
        int revision = ++_renderRevision;
        BackendText.Text = "Vulkan…";
        try
        {
            _vulkan ??= new VulkanPreviewRenderer();
            VulkanPreviewRenderer renderer = _vulkan;
            PreviewResult result = await Task.Run(() => renderer.RenderAsync(scene).GetAwaiter().GetResult());
            if (revision != _renderRevision)
            {
                return;   // a newer frame is already requested
            }

            GpuPreview.IsVisible = false;
            PreviewImage.Source = ToBitmap(result.Image);
            PreviewImage.IsVisible = true;
            _backendLabel = "Vulkan";
            _frames.Record(FrameRate.NowMs);
            _renderRevision++;   // the full frame is on screen now
            BackendText.Text = StatusLine($"Vulkan · {result.Milliseconds:0} ms");
        }
        catch (Exception exception)
        {
            _vulkanFailed = true;
            ShowStatus("Vulkan indisponible : " + exception.Message + " — rendu logiciel");
            Log.Warn("Vulkan preview failed: " + exception.Message);
            RenderSoftware(scene);
        }
    }

    private async void RenderSoftware(PreviewScene scene)
    {
        int revision = ++_renderRevision;
        BackendText.Text = "Logiciel…";
        try
        {
            PreviewResult result = await Task.Run(() =>
                new SoftwarePreviewRenderer().RenderAsync(scene).GetAwaiter().GetResult());
            if (revision != _renderRevision)
            {
                return;   // a newer frame is already requested
            }

            PreviewImage.Source = ToBitmap(result.Image);
            PreviewImage.IsVisible = true;
            _backendLabel = "Logiciel";
            _frames.Record(FrameRate.NowMs);
            _renderRevision++;   // the full frame is on screen now
            BackendText.Text = StatusLine($"Logiciel · {result.Milliseconds:0} ms");
        }
        catch (Exception exception)
        {
            BackendText.Text = "rendu impossible";
            ShowStatus("rendu : " + exception.Message);
        }
    }

    /// <summary>
    /// OpenGL failed while drawing: move to Vulkan (or the software renderer)
    /// on the next pass instead of leaving a frozen picture.
    /// </summary>
    private void OnGpuFrameFailed(object? sender, EventArgs e)
    {
        if (_gpuFailed)
        {
            return;
        }

        _gpuFailed = true;
        string reason = GpuPreview.LastError ?? "raison inconnue";
        ShowStatus("OpenGL indisponible : " + reason + " — bascule automatique");
        Log.Warn("OpenGL preview failed: " + reason + " (fallback queued)");
        Dispatcher.UIThread.Post(RenderPreview, DispatcherPriority.Background);
    }

    private WriteableBitmap ToBitmap(TextureImage image)
    {
        // A new bitmap for every frame: writing into a cached one is not always
        // sent to the screen again (the Image keeps the same Source).
        var bitmap = new WriteableBitmap(
            new PixelSize(image.Width, image.Height),
            new Vector(96, 96),
            PixelFormat.Rgba8888,
            AlphaFormat.Opaque);

        using (ILockedFramebuffer frame = bitmap.Lock())
        {
            int rowBytes = image.Width * 4;
            if (frame.RowBytes == rowBytes)
            {
                Marshal.Copy(image.Rgba, 0, frame.Address, rowBytes * image.Height);
            }
            else
            {
                for (int y = 0; y < image.Height; y++)
                {
                    Marshal.Copy(image.Rgba, y * rowBytes, frame.Address + (y * frame.RowBytes), rowBytes);
                }
            }
        }

        return bitmap;
    }

    private void OnPreviewPressed(object? sender, PointerPressedEventArgs e)
    {
        // the arrow keys steer this view only while it holds the keyboard
        PreviewHost.Focus();
        Point point = e.GetPosition(this);
        _dragX = point.X;
        _dragY = point.Y;
        _dragging = true;
        if (_logFrames)
        {
            Log.Info("drag started");
        }

        e.Pointer.Capture(PreviewArea);
    }

    /// <summary>
    /// Arrow keys move the view: Up forward (the way the top of the screen
    /// points), Down back, Left and Right strafe. Right-drag turns the view
    /// through the existing pointer drag.
    /// </summary>
    private void OnPreviewKeyDown(object? sender, KeyEventArgs e)
    {
        const double step = 32;
        switch (e.Key)
        {
            case Key.Up:
                _session.PanY += step;
                break;
            case Key.Down:
                _session.PanY -= step;
                break;
            case Key.Left:
                _session.PanX += step;
                break;
            case Key.Right:
                _session.PanX -= step;
                break;
            default:
                return;
        }

        e.Handled = true;
        RenderAfterViewChange();
    }

    /// <summary>Cheap frame now, full one when the view stops moving.</summary>
    private void RenderAfterViewChange()
    {
        QuickPreview();
        _zoomSettle.Stop();
        _zoomSettle.Start();
    }

    private void OnPreviewMoved(object? sender, PointerEventArgs e)
    {
        if (!_dragging)
        {
            return;
        }

        Point point = e.GetPosition(this);
        double dx = point.X - _dragX;
        double dy = point.Y - _dragY;
        _dragX = point.X;
        _dragY = point.Y;
        _session.Yaw += dx * 0.01;
        _session.Pitch = Math.Clamp(_session.Pitch - (dy * 0.01), -1.4, 1.4);
        QuickPreview();
    }

    private void OnPreviewReleased(object? sender, PointerReleasedEventArgs e)
    {
        _dragging = false;
        e.Pointer.Capture(null);
        if (_logFrames)
        {
            Log.Info("drag released");
        }

        RenderPreview();
    }

    private void OnPreviewWheel(object? sender, PointerWheelEventArgs e)
    {
        _session.Zoom = Math.Clamp(
            _session.Zoom * (e.Delta.Y > 0 ? 1.12 : 0.89), 0.2, 6.0);
        RenderAfterViewChange();
        e.Handled = true;
    }

    /// <summary>Orbit frame: flat colours at 0.28x, like the Python LOD path.</summary>
    private void QuickPreview()
    {
        if (PreviewArea.Bounds.Width < 20 || PreviewArea.Bounds.Height < 20)
        {
            return;
        }

        double startMs = FrameRate.NowMs;
        ReportDragSecond(startMs);
        _dragMoves++;
        int width = Math.Max(64, (int)(PreviewArea.Bounds.Width * 0.28));
        int height = Math.Max(64, (int)(PreviewArea.Bounds.Height * 0.28));
        PreviewScene scene = _session.BuildScene(width, height);
        scene.TexturesEnabled = false;
        Overlay.SetScene(null);
        _quickQueuedAt = FrameRate.NowMs;
        _dragMoveMs += _quickQueuedAt - startMs;
        _quickPending = scene;
        if (!_quickBusy)
        {
            _ = QuickPreviewLoopAsync();
        }
    }

    /// <summary>
    /// One orbit frame at a time, newest wins. A task per mouse move made the
    /// frames pile up and lag behind the pointer; the Python editor queues in
    /// the same way.
    /// </summary>
    private async Task QuickPreviewLoopAsync()
    {
        _quickBusy = true;
        try
        {
            while (_quickPending is PreviewScene scene)
            {
                _quickPending = null;
                int revision = _renderRevision;

                // Frame limit: the orbit frame waits for its slot. A newer
                // pointer position is already in _quickPending, so a 30 fps
                // limit drops frames and never makes the view lag behind.
                double wait = _frames.WaitMs(FrameRate.NowMs);
                if (wait >= 1)
                {
                    await Task.Delay((int)Math.Ceiling(wait));
                    if (_quickPending is not null)
                    {
                        continue;   // a newer pointer position is already queued
                    }

                    if (Stale(revision, "during the wait"))
                    {
                        continue;
                    }
                }

                TextureImage image;
                var watch = System.Diagnostics.Stopwatch.StartNew();
                try
                {
                    image = await Task.Run(() => SoftwarePreviewRenderer.Render(scene));
                }
                catch (Exception exception)
                {
                    Log.Warn("orbit frame: " + exception.Message);
                    return;
                }

                if (Stale(revision, "during the render"))
                {
                    continue;
                }

                // the LOD frame is drawn on top of the GL control, which keeps
                // its surface (hiding it would lose the context and the frame)
                PreviewImage.Source = ToBitmap(image);
                PreviewImage.IsVisible = true;
                double now = FrameRate.NowMs;
                double interval = _lastFrameAt > 0 ? now - _lastFrameAt : 0;
                _lastFrameAt = now;
                _frames.Record(now);
                BackendText.Text = StatusLine($"{_backendLabel} · aperçu {watch.Elapsed.TotalMilliseconds:0.0} ms");
                if (_logFrames)
                {
                    Log.Info($"orbit frame: render {watch.Elapsed.TotalMilliseconds:0.0} ms, "
                             + $"latency {now - _quickQueuedAt:0} ms, "
                             + $"interval {interval:0} ms, size {scene.Width}x{scene.Height}");
                }

                _dragShown++;
                ReportDragSecond(now);
                ReportOrbitFrame(now, watch.Elapsed.TotalMilliseconds);
            }
        }
        finally
        {
            _quickBusy = false;
        }
    }

    /// <summary>
    /// Once a second during a drag: how many pointer moves came in, how many
    /// frames were shown, and how long the UI thread spent queueing them. This
    /// tells a slow renderer apart from a slow pointer stream.
    /// </summary>
    private void ReportDragSecond(double nowMs)
    {
        if (_dragReportStart <= 0)
        {
            _dragReportStart = nowMs;
            _dragMoves = 0;
            _dragMoveMs = 0;
            _dragShown = 0;
            return;
        }

        double elapsed = nowMs - _dragReportStart;
        if (elapsed < 1000)
        {
            return;
        }

        if (_dragMoves > 0)
        {
            Log.Info($"drag: {_dragMoves * 1000.0 / elapsed:0} moves/s, "
                     + $"{_dragShown * 1000.0 / elapsed:0} orbit frames/s, "
                     + $"queue {_dragMoveMs / _dragMoves:0.0} ms per move, "
                     + $"limit {(_frames.Limit == 0 ? "none" : _frames.Limit + " fps")}");
        }

        _dragReportStart = nowMs;
        _dragMoves = 0;
        _dragMoveMs = 0;
        _dragShown = 0;
    }

    /// <summary>
    /// True when a full frame started or landed after this orbit frame read the
    /// revision. The maker bumps the revision on both events, so a cheap frame
    /// never covers a full one, however the two overlap in time.
    /// </summary>
    private bool Stale(int revision, string when)
    {
        if (revision == _renderRevision)
        {
            return false;
        }

        if (_logFrames)
        {
            Log.Info("orbit frame dropped: full render " + when);
        }

        return true;
    }

    /// <summary>Renderer time first, then the frames that were really shown.</summary>
    private string StatusLine(string text)
    {
        // a lone frame after a pause is not a rate: only a steady stream shows fps
        double fps = _frames.Fps;
        return fps >= 5 && _frames.Frames >= 4 ? $"{text} · {fps:0} fps" : text;
    }

    /// <summary>One log line per second of orbit, to compare the limit with reality.</summary>
    private void ReportOrbitFrame(double nowMs, double renderMs)
    {
        if (_orbitReportStart <= 0)
        {
            _orbitReportStart = nowMs;
            _orbitReportFrames = 0;
            _orbitReportMs = 0;
        }

        _orbitReportFrames++;
        _orbitReportMs += renderMs;
        double elapsed = nowMs - _orbitReportStart;
        if (elapsed < 1000)
        {
            return;
        }

        if (_orbitReportFrames >= 3)
        {
            Log.Info($"orbit: {_orbitReportFrames * 1000.0 / elapsed:0} frames/s shown, "
                     + $"render {_orbitReportMs / _orbitReportFrames:0.0} ms, "
                     + $"limit {(_frames.Limit == 0 ? "none" : _frames.Limit + " fps")}");
        }

        _orbitReportStart = nowMs;
        _orbitReportFrames = 0;
        _orbitReportMs = 0;
    }

    private void ResetView()
    {
        _session.Yaw = -0.6;
        _session.Pitch = 0.55;
        _session.Zoom = 1.0;
        _session.PanX = 0;
        _session.PanY = 0;
        RenderPreview();
    }

    private void OnViewDefault(object? sender, RoutedEventArgs e) => ResetView();

    private void OnViewSide(object? sender, RoutedEventArgs e)
    {
        _session.Yaw = Math.PI;
        _session.Pitch = 0;
        _session.Zoom = 1.0;
        RenderPreview();
    }

    private void OnYawRight(object? sender, RoutedEventArgs e)
    {
        _session.Yaw += Math.PI / 4;
        RenderPreview();
    }

    private void OnYawLeft(object? sender, RoutedEventArgs e)
    {
        _session.Yaw -= Math.PI / 4;
        RenderPreview();
    }

    private void OnPitchDown(object? sender, RoutedEventArgs e)
    {
        _session.Pitch = Math.Clamp(_session.Pitch - (Math.PI / 4), -1.4, 1.4);
        RenderPreview();
    }

    private void OnPitchUp(object? sender, RoutedEventArgs e)
    {
        _session.Pitch = Math.Clamp(_session.Pitch + (Math.PI / 4), -1.4, 1.4);
        RenderPreview();
    }

    // ------------------------------------------------------------------
    // Keyboard and drag & drop
    // ------------------------------------------------------------------

    /// <summary>Drop a half-typed coordinate so an undo does not write it back.</summary>
    private void DropPendingCellEdit()
    {
        if (FocusManager?.GetFocusedElement() is not TextBox box || box.Tag is not string)
        {
            return;
        }

        FinishScrub();   // undo must see the drag that is still open

        // the focus change fires LostFocus, which must not write the text back
        bool previous = _updating;
        _updating = true;
        try
        {
            TopView.Focus();
        }
        finally
        {
            _updating = previous;
        }
    }

    private async void OnKeyDown(object? sender, KeyEventArgs e)
    {
        bool ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        bool typing = FocusManager?.GetFocusedElement() is TextBox;
        if (ctrl && e.Key == Key.S)
        {
            await SaveProjectDialog();
            e.Handled = true;
        }
        else if (ctrl && e.Key == Key.I)
        {
            OnImport(sender, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (ctrl && e.Key == Key.O)
        {
            OnOpenProject(sender, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (ctrl && e.Key == Key.E)
        {
            OnExport(sender, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (ctrl && e.Key == Key.OemComma)
        {
            OnOpenSettings(sender, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (ctrl && (e.Key == Key.Y || (e.Key == Key.Z && e.KeyModifiers.HasFlag(KeyModifiers.Shift))))
        {
            DropPendingCellEdit();
            RedoObjects();
            e.Handled = true;
        }
        else if (ctrl && e.Key == Key.Z)
        {
            DropPendingCellEdit();
            UndoObjects();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            SetTool(null);
            e.Handled = true;
        }
        else if (ctrl && e.Key == Key.D)
        {
            OnDuplicateObject(sender, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (e.Key == Key.R && !typing)
        {
            OnRotateObject(sender, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (e.Key == Key.Delete && !typing)
        {
            OnDeleteObject(sender, new RoutedEventArgs());
            e.Handled = true;
        }
    }

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        if (!e.Data.Contains(DataFormats.Files))
        {
            return;
        }

        var paths = e.Data.GetFiles()?
            .Select(item => item.Path.LocalPath)
            .Where(path => path.EndsWith(".schem", StringComparison.OrdinalIgnoreCase)
                           || path.EndsWith(".schematic", StringComparison.OrdinalIgnoreCase)
                           || path.EndsWith(".litematic", StringComparison.OrdinalIgnoreCase)
                           || path.EndsWith(".nbt", StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (paths is null || paths.Count == 0)
        {
            return;
        }

        await ImportFiles(paths);
    }

    // ------------------------------------------------------------------
    // Small dialogs
    // ------------------------------------------------------------------

    /// <summary>A backup left by the previous session: offer to reopen it.</summary>
    private async Task OfferBackupAsync()
    {
        BackupInfo? info = _session.PendingBackup();
        if (info is null)
        {
            return;
        }

        string when = info.SavedAt == default
            ? ""
            : $"\nDernière modification : {info.SavedAt:dd/MM/yyyy HH:mm}";
        string text = $"Un backup non enregistré a été trouvé :\n\n{info.Name}{when}\n\nVoulez-vous le réouvrir ?";
        bool restore = await Confirm("Backup trouvé", text, "Réouvrir le backup", "Ignorer");
        if (!restore)
        {
            // ignoring must never destroy the recovery copy: it stays on disk
            // (and is offered again) until an explicit save or until 3 new
            // modifications replace it
            ShowStatus("backup ignoré (conservé)");
            return;
        }

        try
        {
            _session.OpenBackup(info);
            RenderPreview();
            ShowStatus("backup réouvert — pensez à enregistrer le projet");
        }
        catch (Exception exception)
        {
            Log.Warn("backup restore failed: " + exception.Message);
            _session.DiscardBackup();   // unreadable file: do not offer it again
            await ShowMessage("Backup illisible", exception.Message);
        }
    }

    private async Task ShowMessage(string title, string text)
    {
        var window = new Window
        {
            Title = title,
            Icon = AppIcon.Load(),
            Width = 520,
            Height = 280,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Avalonia.Media.Brushes.Black,
            Content = new ScrollViewer
            {
                Padding = new Thickness(16),
                Content = new TextBlock
                {
                    Text = text,
                    TextWrapping = Avalonia.Media.TextWrapping.Wrap,
                    Foreground = Avalonia.Media.Brushes.Gainsboro,
                },
            },
        };
        await window.ShowDialog(this);
    }

    private async Task<bool> Confirm(string title, string text, string yesLabel = "Exporter", string noLabel = "Annuler")
    {
        bool result = false;
        var window = new Window
        {
            Title = title,
            Icon = AppIcon.Load(),
            Width = 560,
            Height = 300,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Avalonia.Media.Brushes.Black,
        };
        var yes = new Button { Content = yesLabel, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right };
        var no = new Button { Content = noLabel, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right };
        yes.Click += (_, _) => { result = true; window.Close(); };
        no.Click += (_, _) => window.Close();
        window.Content = new DockPanel
        {
            Margin = new Thickness(16),
            Children =
            {
                new StackPanel
                {
                    Orientation = Avalonia.Layout.Orientation.Horizontal,
                    Spacing = 8,
                    HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
                    [DockPanel.DockProperty] = Dock.Bottom,
                    Children = { no, yes },
                },
                new ScrollViewer
                {
                    Content = new TextBlock
                    {
                        Text = text,
                        TextWrapping = Avalonia.Media.TextWrapping.Wrap,
                        Foreground = Avalonia.Media.Brushes.Gainsboro,
                    },
                },
            },
        };
        await window.ShowDialog(this);
        return result;
    }

    private async Task<string?> Prompt(string title, string initial)
    {
        string? result = null;
        var window = new Window
        {
            Title = title,
            Icon = AppIcon.Load(),
            Width = 420,
            Height = 160,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Avalonia.Media.Brushes.Black,
        };
        var box = new TextBox { Text = initial };
        var ok = new Button { Content = "OK", HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right };
        var cancel = new Button { Content = "Annuler", HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right };
        ok.Click += (_, _) => { result = box.Text; window.Close(); };
        cancel.Click += (_, _) => window.Close();
        window.Content = new StackPanel
        {
            Margin = new Thickness(16),
            Spacing = 8,
            Children =
            {
                box,
                new StackPanel
                {
                    Orientation = Avalonia.Layout.Orientation.Horizontal,
                    Spacing = 8,
                    HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
                    Children = { cancel, ok },
                },
            },
        };
        await window.ShowDialog(this);
        return result;
    }
}
