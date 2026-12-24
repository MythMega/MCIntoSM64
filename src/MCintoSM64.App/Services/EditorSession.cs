using MCintoSM64.Core.App;
using MCintoSM64.Core.Blocks;
using MCintoSM64.Core.Export;
using MCintoSM64.Core.Mesh;
using MCintoSM64.Core.Models;
using MCintoSM64.Core.Render;
using MCintoSM64.Core.Structures;

namespace MCintoSM64.App.Services;

/// <summary>What to do when a structure is imported while a section is loaded.</summary>
public enum ImportChoice
{
    Cancel,
    ReplaceArea,
    NewArea,
    NewZone,
}

/// <summary>
/// Editor state: the open project, the mesh of the active zone, its textures
/// and the preview framing. Kept out of the window so the CLI and the tests
/// can use the same code.
/// </summary>
public sealed class EditorSession
{
    /// <summary>Modifications between two automatic backups.</summary>
    public const int BackupEvery = 3;

    private readonly ProjectBackup _backup = new();
    private string _meshKey = "";
    private string _textureKey = "";
    private string _rawTextureKey = "";
    private string _blockThumbsKey = "";
    private string _blockThumbRawKey = "";
    private TextureSet? _blockThumbRaw;
    private List<Face> _faces = new();
    private MeshStats _stats = new();
    private TextureSet _textures = new();
    private Dictionary<string, TextureImage> _finalImages = new();
    private readonly Dictionary<string, (byte R, byte G, byte B)> _averages = new(StringComparer.Ordinal);

    public EditorSession()
    {
        Folders = Folders.Load();
        IconVisibility.Load(Folders);
        Project = Project.CreateEmpty();
        // the remembered folder is what the user picked (resource-pack root,
        // minecraft folder or assets folder): resolve it like the Python app
        string rememberedTextures = Folders.Get("textures", "");
        AssetsDir = rememberedTextures.Length == 0
            ? ""
            : BlockTextures.FindAssetsDir(rememberedTextures) ?? rememberedTextures;
        // the texture pack names blocks the built-in catalogue does not list, so
        // a new import must map against it before it runs
        BlockCatalog.EnsureCatalog(AssetsDir);
        Yaw = -0.6;
        Pitch = 0.55;
        Zoom = 1.0;
        AutoRender = Folders.AutoRender;
        RenderChoice = Folders.RenderBackend;
        FpsLimit = Folders.FpsLimit;
        RealIcons3D = Folders.RealIcons3D;
        History.SetProject(Project.Uid);
    }

    public ObjectHistory History { get; } = new();

    /// <summary>Snapshot of the active zone before an object edit.</summary>
    public void PushHistory(string label = "") => History.Push(Project.CurrentZone, label);

    /// <summary>
    /// Rotate or mirror the active zone: the structure, its oriented blocks and
    /// all its objects move together. Undo restores both the old grid and the
    /// old object positions.
    /// </summary>
    public bool TransformStructure(StructureTurn turn)
    {
        Zone zone = Project.CurrentZone;
        Structure? structure = zone.Structure;
        if (structure is null || !zone.HasStructure)
        {
            Status = "aucune structure à retourner";
            return false;
        }

        if (!StructureTransform.Apply(zone, turn,
                () => History.PushStructure(zone, "retourner")))
        {
            Status = "aucune structure à retourner";
            return false;
        }

        Structure transformed = zone.Structure!;
        InvalidateMesh();
        string action = turn switch
        {
            StructureTurn.RotateClockwise => "rotation 90° horaire",
            StructureTurn.RotateCounterClockwise => "rotation 90° antihoraire",
            StructureTurn.FlipX => "miroir largeur (X)",
            _ => "miroir longueur (Z)",
        };
        Status = $"{zone.Name} : {action}, " +
            $"{transformed.Size.X}×{transformed.Size.Y}×{transformed.Size.Z}, {zone.Objects.Count} objet(s)";
        Log.Info($"structure transformed: zone={zone.Name} turn={turn} " +
            $"size={transformed.Size.X}x{transformed.Size.Y}x{transformed.Size.Z} objects={zone.Objects.Count}");
        NotifyChanged();
        return true;
    }

    public bool Undo() => ApplyHistory(History.Undo(Project), "annulé");

    public bool Redo() => ApplyHistory(History.Redo(Project), "rétabli");

    private bool ApplyHistory(HistoryState? result, string verb)
    {
        if (result is null)
        {
            Status = "rien à annuler ni à rétablir";
            return false;
        }

        int index = Project.Zones.FindIndex(zone => zone.Name == result.Zone);
        if (index < 0)
        {
            Status = "zone de l'historique introuvable";
            return false;
        }

        Project.ActiveZone = index;
        Zone zone = Project.CurrentZone;
        result.Restore(zone);
        SelectedObject = -1;
        InvalidateMesh();
        string areaName = zone.CurrentArea.Name;
        Status = result.Structure is not null
            ? $"{verb} : structure et {result.Objects.Count} objet(s) dans {result.Zone}/{areaName}"
            : $"{verb} : {result.Objects.Count} objet(s) dans {result.Zone}/{areaName}";
        Log.Info($"history: {verb} {result.Zone}/{areaName} objects={result.Objects.Count} " +
            $"structure={result.Structure is not null}");
        NotifyChanged();
        return true;
    }

    public Project Project { get; private set; }

    public Folders Folders { get; }

    public string? ProjectPath { get; private set; }

    public string AssetsDir { get; private set; }

    public string Status { get; set; } = "prêt";

    public string LogText { get; set; } = "";

    public bool AutoRender { get; set; }

    public string RenderChoice { get; set; }

    /// <summary>Preview frame-rate limit: 60 or 30 frames per second, 0 = none.</summary>
    public int FpsLimit { get; private set; }

    /// <summary>The 3D markers draw the real item icons (saved in folders.ini).</summary>
    public bool RealIcons3D { get; private set; }

    public void SetRealIcons3D(bool on)
    {
        RealIcons3D = on;
        Folders.SetRealIcons3D(on);
        Status = on ? "icônes réelles sur le modèle 3D" : "icônes simplifiées sur le modèle 3D";
        Log.Info("real icons 3d: " + on);
        NotifyChanged(false);
    }

    public void SetFpsLimit(int limit)
    {
        FpsLimit = Folders.NormalizeFpsLimit(limit);
        Folders.SetFpsLimit(FpsLimit);
        Status = FpsLimit == 0 ? "images libres" : $"limite {FpsLimit} images/s";
        Log.Info("fps limit: " + (FpsLimit == 0 ? "none" : FpsLimit.ToString()));
        NotifyChanged(false);
    }

    public double Yaw { get; set; }

    public double Pitch { get; set; }

    public double Zoom { get; set; }

    public double PanX { get; set; }

    public double PanY { get; set; }

    public int LayerMin { get; set; }

    public int LayerMax { get; set; } = -1;

    public int SelectedObject { get; set; } = -1;

    public IReadOnlyList<Face> Faces => _faces;

    public MeshStats Stats => _stats;

    public TextureSet Textures => _textures;

    public bool Dirty { get; private set; }

    public event Action? Changed;

    /// <summary>
    /// Refresh every view. A modification (the default) counts for the backup;
    /// view-only changes such as choosing a zone pass <paramref name="modification"/> = false.
    /// </summary>
    public void NotifyChanged(bool modification = true)
    {
        if (modification)
        {
            NoteModification();
        }

        Changed?.Invoke();
    }

    /// <summary>Public count of one user modification, e.g. a whole marker drag.</summary>
    public void NoteModification()
    {
        Dirty = true;
        ModificationsSinceBackup++;
        if (ModificationsSinceBackup >= BackupEvery)
        {
            SaveBackup();
        }
    }

    /// <summary>Unsaved modifications since the last backup (0..2).</summary>
    public int ModificationsSinceBackup { get; private set; }

    /// <summary>Write the open project to the backup slot; true when the file is written.</summary>
    public bool SaveBackup()
    {
        try
        {
            Project.AssetsDir = AssetsDir;
            _backup.Save(Project, ProjectPath);
            ModificationsSinceBackup = 0;
            Log.Info("backup saved: " + _backup.FilePath);
            return true;
        }
        catch (Exception exception)
        {
            Log.Warn("backup failed: " + exception.Message);
            return false;
        }
    }

    /// <summary>The backup left by an earlier session, or null when there is none.</summary>
    public BackupInfo? PendingBackup() => _backup.Exists ? _backup.Read() : null;

    /// <summary>Delete the backup (used when its file is unreadable).</summary>
    public void DiscardBackup()
    {
        _backup.Clear();
        ModificationsSinceBackup = 0;
    }

    /// <summary>Reopen the backup of an earlier session; it stays the backup until an explicit save.</summary>
    public void OpenBackup(BackupInfo info)
    {
        Project = Project.Load(info.BackupPath);
        ProjectPath = string.IsNullOrEmpty(info.ProjectPath) ? null : info.ProjectPath;
        History.SetProject(Project.Uid);
        if (!string.IsNullOrEmpty(Project.AssetsDir) && Directory.Exists(Project.AssetsDir))
        {
            AssetsDir = Project.AssetsDir;
            BlockCatalog.EnsureCatalog(AssetsDir);
            Folders.Set("textures", AssetsDir);
        }

        InvalidateMesh();
        ModificationsSinceBackup = 0;
        Dirty = true;
        Status = "backup réouvert";
        Log.Info("backup restored: " + info.BackupPath);
        NotifyChanged(false);
    }

    public void SetAssetsDir(string dir, string? remembered = null)
    {
        if (string.IsNullOrWhiteSpace(dir))
        {
            return;
        }

        AssetsDir = dir;
        BlockCatalog.EnsureCatalog(dir);
        // remember the folder the user picked, not only the resolved
        // minecraft folder (same rule as the Python app)
        Folders.Set("textures", string.IsNullOrWhiteSpace(remembered) ? dir : remembered);
        _textureKey = "";
        _rawTextureKey = "";
        _blockThumbs = null;
        _blockThumbsKey = "";
        _blockThumbRaw = null;
        _blockThumbRawKey = "";
        NotifyChanged(false);
    }

    public void NewProject()
    {
        Project = Project.CreateEmpty();
        ProjectPath = null;
        History.SetProject(Project.Uid);
        // the backup stays on disk until an explicit save: a new project must
        // not destroy the recovery copy of a crash
        ModificationsSinceBackup = 0;
        Dirty = false;
        InvalidateMesh();
        Status = "nouveau projet";
        NotifyChanged(false);
    }

    public void OpenProject(string path)
    {
        Project = Project.Load(path);
        ProjectPath = path;
        History.SetProject(Project.Uid);
        Folders.Set("project", Path.GetDirectoryName(Path.GetFullPath(path)) ?? "");
        if (!string.IsNullOrEmpty(Project.AssetsDir) && Directory.Exists(Project.AssetsDir))
        {
            AssetsDir = Project.AssetsDir;
            BlockCatalog.EnsureCatalog(AssetsDir);
            // the project remembers its texture folder: keep it for the next start
            Folders.Set("textures", AssetsDir);
        }

        InvalidateMesh();
        // same rule as NewProject: the crash backup survives until a save
        ModificationsSinceBackup = 0;
        Dirty = false;
        Status = "projet chargé";
        Log.Info($"project loaded: {path} ({Project.Zones.Count} zones)");
        NotifyChanged(false);
    }

    public void SaveProject(string path)
    {
        string folder = Path.GetDirectoryName(Path.GetFullPath(path)) ?? "";
        Project.AssetsDir = AssetsDir;
        // remember the chosen folder even if writing fails (same as Python)
        Folders.Set("project", folder);
        Project.Save(path);
        ProjectPath = path;
        _backup.Clear();
        ModificationsSinceBackup = 0;
        Dirty = false;
        Status = "projet enregistré";
        Log.Info("project saved: " + path);
        NotifyChanged(false);
    }

    public bool ImportStructure(string path, ImportChoice choice)
    {
        if (choice == ImportChoice.Cancel)
        {
            Status = "import abandonné";
            Log.Info("structure import cancelled: " + path);
            return false;
        }

        return ImportStructure(path, asNewZone: choice == ImportChoice.NewZone,
            asNewArea: choice == ImportChoice.NewArea);
    }

    public void ImportStructure(string path, bool asNewZone) =>
        ImportStructure(path, asNewZone, asNewArea: false);

    private bool ImportStructure(string path, bool asNewZone, bool asNewArea)
    {
        string fullPath = Path.GetFullPath(path);
        // remember the chosen folder before parsing: a failed import must keep
        // the picked folder (same rule as the Python app)
        Folders.Set("structure", Path.GetDirectoryName(fullPath) ?? "");
        Structure structure = StructureReader.Read(fullPath);
        if (asNewZone)
        {
            Project.AddZone();
        }
        else if (asNewArea)
        {
            if (Project.CurrentZone.Areas.Count >= Zone.MaxAreas)
            {
                Status = $"ce niveau a déjà {Zone.MaxAreas} sections (maximum SM64)";
                return false;
            }

            Project.AddArea();
        }

        Zone zone = Project.CurrentZone;
        zone.AttachStructure(structure, File.ReadAllBytes(fullPath), Path.GetFileName(fullPath), Project);
        Project.DedupeZoneNames();
        InvalidateMesh();
        Status = $"{zone.DisplayName}: {structure.Size.X}×{structure.Size.Y}×{structure.Size.Z}, {structure.CellCount} blocs"
            + (structure.Markers.Count > 0 ? $", {structure.Markers.Count} objets de marqueurs" : "");
        Log.Info($"structure imported: {fullPath} cells={structure.CellCount} markers={structure.Markers.Count}");
        NotifyChanged();
        return true;
    }

    public void InvalidateMesh()
    {
        _meshKey = "";
        _textureKey = "";
        _rawTextureKey = "";
    }

    private string MeshKey()
    {
        Zone zone = Project.CurrentZone;
        var mapping = string.Join(";", zone.Mapping
            .OrderBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => $"{kv.Key}:{kv.Value.Target}:{kv.Value.Shape}:{kv.Value.Surface}"));
        return string.Join("|",
            zone.StructureToken,
            zone.Size.X, zone.Size.Y, zone.Size.Z,
            mapping,
            Project.Scale, Project.Alpha, Project.Optimize, Project.Cull, Project.Surface);
    }

    /// <summary>Mesh of the active zone, rebuilt only when the settings changed.</summary>
    public (IReadOnlyList<Face> Faces, MeshStats Stats) EnsureMesh()
    {
        string key = MeshKey();
        if (key == _meshKey && _faces.Count > 0)
        {
            // tints or textures can change without changing the mesh
            LoadTextures();
            return (_faces, _stats);
        }

        try
        {
            using (new Log.Timer("compile"))
            {
                (_faces, _stats) = ZoneCompiler.CompileZone(Project.CurrentZone, Project, preview: true);
            }

            _meshKey = key;
            LoadTextures();
            Status = $"compilé : {_stats.Faces} faces, {_stats.Tris} triangles";
        }
        catch (Exception exception)
        {
            _faces = new List<Face>();
            _stats = new MeshStats();
            _meshKey = key;
            Status = "compilation impossible : " + exception.Message;
            Log.Error("compile: " + exception.Message);
        }

        return (_faces, _stats);
    }

    private void LoadTextures()
    {
        List<string> names = ZoneCompiler.TextureNames(_faces).ToList();
        ResolveAssetsDir();
        string rawKey = AssetsDir + "|" + string.Join(",", names);
        if (rawKey != _rawTextureKey)
        {
            _rawTextureKey = rawKey;
            _textures = BlockTextures.Load(AssetsDir, names);
            if (_textures.Missing.Count > 0)
            {
                Log.Warn($"missing textures: {_textures.Missing.Count} ({string.Join(", ", _textures.Missing.Take(6))})");
            }
        }

        BlockTints tints = Project.CurrentZone.Tints;
        string key = rawKey + "|" + tints.Key;
        if (key == _textureKey)
        {
            return;
        }

        _textureKey = key;
        _finalImages = BlockTextures.FinalImages(_textures, names, tints);
        _averages.Clear();
        foreach (var entry in BlockTextures.ImageAverages(_finalImages))
        {
            _averages[entry.Key] = entry.Value;
        }
    }

    private void ResolveAssetsDir()
    {
        if (string.IsNullOrEmpty(AssetsDir))
        {
            string? found = BlockTextures.FindAssetsDir(AppContext.BaseDirectory);
            if (found is not null)
            {
                AssetsDir = found;
            }
        }
    }

    private Dictionary<string, TextureImage>? _blockThumbs;

    /// <summary>16x16 top texture of a mapping target, for the block picker.</summary>
    public TextureImage? BlockThumbnail(string target)
    {
        if (target is BlockCatalog.NoneTarget or BlockCatalog.IgnoreTarget)
        {
            return null;
        }

        BlockDef? definition = BlockCatalog.Get(target);
        if (definition is null)
        {
            return null;
        }

        ResolveAssetsDir();
        BlockTints tints = Project.CurrentZone.Tints;
        string key = AssetsDir + "|" + tints.Key;
        if (_blockThumbs is null || key != _blockThumbsKey)
        {
            _blockThumbs = LoadBlockThumbnails(tints);
            _blockThumbsKey = key;
        }

        return _blockThumbs.GetValueOrDefault(definition.Top);
    }

    private Dictionary<string, TextureImage> LoadBlockThumbnails(BlockTints tints)
    {
        try
        {
            List<string> names = BlockCatalog.Catalog.Values
                .Select(definition => definition.Top)
                .Distinct(StringComparer.Ordinal)
                .ToList();
            string rawKey = AssetsDir + "|" + string.Join(",", names);
            if (_blockThumbRaw is null || rawKey != _blockThumbRawKey)
            {
                _blockThumbRaw = BlockTextures.Load(AssetsDir, names);
                _blockThumbRawKey = rawKey;
            }

            return BlockTextures.FinalImages(_blockThumbRaw, names, tints);
        }
        catch (Exception exception)
        {
            Log.Warn("block thumbnails: " + exception.Message);
            return new Dictionary<string, TextureImage>(StringComparer.Ordinal);
        }
    }

    /// <summary>Colour of a column on the top view: average of the mapped block's top texture.</summary>
    public (byte R, byte G, byte B)? ColourForBlock(string shortName)
    {
        if (!Project.Mapping.TryGetValue(shortName, out Mapping? mapping))
        {
            mapping = new Mapping { Target = BlockCatalog.GuessTarget(shortName) };
        }

        if (mapping.Target is BlockCatalog.NoneTarget or BlockCatalog.IgnoreTarget)
        {
            return null;
        }

        BlockDef? definition = BlockCatalog.Get(mapping.Target);
        if (definition is null)
        {
            return (140, 140, 140);
        }

        if (_finalImages.TryGetValue(definition.Top, out TextureImage? image))
        {
            return image.Average();
        }

        if (_averages.TryGetValue(definition.Top, out var average))
        {
            return average;
        }

        return (140, 140, 140);
    }

    public PreviewScene BuildScene(int width, int height)
    {
        (IReadOnlyList<Face> faces, _) = EnsureMesh();
        var markers = new List<PreviewMarker>();
        foreach (PlacedObject obj in Project.CurrentZone.Objects)
        {
            ObjectStyle.Style style = ObjectStyle.For(obj.Kind);
            string label = style.Label;
            if (ProjectNames.IsWarp(obj.Kind) && obj.Target >= 0)
            {
                label = (obj.Target + 1).ToString();
                if (obj.Target < Project.Zones.Count
                    && Project.Zones[obj.Target].Areas.Count > 1)
                {
                    label += "." + (obj.TargetArea + 1).ToString();
                }
            }
            markers.Add(new PreviewMarker(obj.X, obj.Y, obj.Z, label, style.Colour, style.Radius, null, obj.Kind));
        }

        return new PreviewScene
        {
            Faces = faces,
            Averages = _averages,
            Textures = _finalImages,
            Width = width,
            Height = height,
            Yaw = Yaw,
            Pitch = Pitch,
            Zoom = Zoom,
            PanX = PanX,
            PanY = PanY,
            TexturesEnabled = Project.Textures && _finalImages.Count > 0,
            LayerMin = LayerMin,
            LayerMax = LayerMax,
            Markers = markers,
            AlphaFactor = Project.Textures ? 0.55 : 130.0 / 255.0,
        };
    }

    public int ZoneCount => Project.Zones.Count;

    public void AddZone()
    {
        Project.AddZone();
        InvalidateMesh();
        NotifyChanged();
    }

    public void RemoveZone()
    {
        Project.RemoveZone(Project.ActiveZone);
        InvalidateMesh();
        NotifyChanged();
    }

    public void SelectZone(int index)
    {
        if (index < 0 || index >= Project.Zones.Count)
        {
            return;
        }

        Project.ActiveZone = index;
        InvalidateMesh();
        NotifyChanged(false);
    }

    public void SelectArea(int zoneIndex, int areaIndex)
    {
        if (zoneIndex < 0 || zoneIndex >= Project.Zones.Count)
        {
            return;
        }

        Zone zone = Project.Zones[zoneIndex];
        if (areaIndex < 0 || areaIndex >= zone.Areas.Count)
        {
            return;
        }

        Project.ActiveZone = zoneIndex;
        zone.ActiveArea = areaIndex;
        SelectedObject = -1;
        InvalidateMesh();
        NotifyChanged(false);
    }

    public void AddArea()
    {
        Project.AddArea();
        SelectedObject = -1;
        InvalidateMesh();
        NotifyChanged();
    }

    public bool RemoveArea()
    {
        Zone zone = Project.CurrentZone;
        int zoneIndex = Project.ActiveZone;
        string zoneName = zone.Name;
        bool removed = Project.RemoveArea();
        if (removed)
        {
            History.DropForSectionChange(zoneName, zoneIndex);
            SelectedObject = -1;
            InvalidateMesh();
            NotifyChanged();
        }

        return removed;
    }

    public bool MoveArea(int delta)
    {
        Zone zone = Project.CurrentZone;
        int zoneIndex = Project.ActiveZone;
        string zoneName = zone.Name;
        bool moved = Project.MoveArea(zoneIndex, zone.ActiveArea, delta);
        if (moved)
        {
            History.DropForSectionChange(zoneName, zoneIndex);
            InvalidateMesh();
            NotifyChanged();
        }

        return moved;
    }

    public void SetEntryArea(int areaIndex)
    {
        Zone zone = Project.CurrentZone;
        if (areaIndex < 0 || areaIndex >= zone.Areas.Count)
        {
            return;
        }

        Project.SetEntryArea(areaIndex);
        NotifyChanged();
    }

    /// <summary>
    /// Move the active section under another level (the « Parent » picker of
    /// the Section tab). The moved section becomes the active section there.
    /// </summary>
    public bool ChangeAreaParent(int zoneIndex)
    {
        if (zoneIndex < 0 || zoneIndex >= Project.Zones.Count)
        {
            return false;
        }

        Zone source = Project.CurrentZone;
        if (zoneIndex == Project.ActiveZone)
        {
            return false;
        }

        Zone target = Project.Zones[zoneIndex];
        if (target.Areas.Count >= Zone.MaxAreas)
        {
            Status = $"ce niveau a déjà {Zone.MaxAreas} sections (maximum SM64)";
            return false;
        }

        int sourceIndex = Project.ActiveZone;
        string sourceName = source.Name;
        ZoneArea? moved = Project.MoveAreaToZone(sourceIndex, source.ActiveArea, zoneIndex);
        if (moved is null)
        {
            Status = "déplacement de la section impossible";
            return false;
        }

        // the old level no longer has this section at its old index
        History.DropForSectionChange(sourceName, sourceIndex);
        SelectedObject = -1;
        InvalidateMesh();
        Status = $"section « {moved.Name} » rattachée à {target.Name} (section {target.ActiveArea + 1})";
        Log.Info($"section moved: {source.Name} -> {target.Name}/{moved.Name}");
        NotifyChanged();
        return true;
    }

    public ExportReport ExportMod(string outputDir)
    {
        // keep the chosen export folder even if the export itself fails
        Folders.Set("export", outputDir);
        Project.AssetsDir = AssetsDir;
        SaveProjectInModFolder(outputDir);
        CoinGroundSettings coinGround = CoinGroundSettings.FromFolders(Folders);
        ExportReport report = ModExporter.Export(Project, outputDir, coinGround: coinGround);
        Status = $"export : {report.Files.Count} fichiers dans {report.ModDir}";
        Log.Info($"export: {report.ModDir} files={report.Files.Count} warnings={report.Warnings.Count}");
        foreach (string warning in report.Warnings)
        {
            Log.Warn("export: " + warning);
        }

        return report;
    }

    private void SaveProjectInModFolder(string outputDir)
    {
        string slug = Project.Name;
        try
        {
            // the mod writer names the folder; the project copy goes next to main.lua
            string modDir = Path.Combine(outputDir, SanitizeFolder(Project.Name));
            Directory.CreateDirectory(modDir);
            Project.Save(Path.Combine(modDir, SanitizeFolder(Project.Name) + Project.Extension));
            _ = slug;
        }
        catch (Exception exception)
        {
            Log.Warn("project copy: " + exception.Message);
        }
    }

    private static string SanitizeFolder(string name)
    {
        var builder = new System.Text.StringBuilder();
        foreach (char c in name.ToLowerInvariant())
        {
            builder.Append(char.IsLetterOrDigit(c) ? c : '_');
        }

        string value = builder.ToString().Trim('_');
        return value.Length == 0 ? "build" : value[..Math.Min(20, value.Length)];
    }
}

