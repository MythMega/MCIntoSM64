using System.Text;
using System.Text.Json;
using MCintoSM64.Core.App;

namespace MCintoSM64.Core.Blocks;

/// <summary>One colour preset: a name and the four colours of a section.</summary>
public sealed record BlockTintPreset(string Name, BlockTints Tints, bool BuiltIn);

/// <summary>
/// Built-in colour presets and the custom presets saved by the user in
/// <c>%APPDATA%/JMD/SM64xMinecraft/tint_presets</c>. A preset only carries
/// the four colours (leaves, grass, grass_block, water); applying one changes
/// nothing else.
/// </summary>
public static class BlockTintPresets
{
    public const string FolderName = "tint_presets";
    public const int MaxNameLength = 40;

    /// <summary>The presets that ship with the editor; they can never be deleted.</summary>
    public static IReadOnlyList<BlockTintPreset> BuiltIn { get; } = new[]
    {
        new BlockTintPreset("default", BlockTints.Default, true),
        // water more cyan, grass and leaves more radiant
        new BlockTintPreset("Summer", Tints("#6FE24A", "#6FE24A", "#A6EC5A", "#35CFE0"), true),
        // darker water, green-blue grass, white grass_block and leaves
        new BlockTintPreset("Winter", Tints("#FFFFFF", "#4FB7B0", "#FFFFFF", "#2E5EA8"), true),
        // default water, yellow-orange grass and leaves
        new BlockTintPreset("early_autumn", Tints("#E8A63A", "#DDB84A", "#C9A64A"), true),
        // default water, orange-red grass and leaves
        new BlockTintPreset("late_autumn", Tints("#D9482B", "#D96B2B", "#B85A2A"), true),
        // every colour pink
        new BlockTintPreset("pinkworld", Tints("#FF8FC7", "#F28DBB", "#FFB3D9", "#F07FB8"), true),
        // blue grass, purple leaves, default water
        new BlockTintPreset("magical", Tints("#9B4DFF", "#4A8CFF", "#6A6CFF"), true),
        // grey grass and leaves, default water
        new BlockTintPreset("ashes", Tints("#8A8A8A", "#8A8A8A", "#9A9A9A"), true),
    };

    /// <summary>Dedicated folder of the custom presets inside appdata.</summary>
    public static string PresetsDir() => Path.Combine(AppPaths.ConfigDir(), FolderName);

    public static bool IsBuiltInName(string? name)
    {
        string trimmed = (name ?? string.Empty).Trim();
        return BuiltIn.Any(preset => preset.Name.Equals(trimmed, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Built-in presets first, then the user's custom presets sorted by name.</summary>
    public static List<BlockTintPreset> List(string? dir = null)
    {
        var presets = new List<BlockTintPreset>(BuiltIn);
        presets.AddRange(LoadCustom(dir));
        return presets;
    }

    /// <summary>Read the custom preset files of one folder; bad or reserved files are skipped.</summary>
    public static List<BlockTintPreset> LoadCustom(string? dir = null)
    {
        string folder = dir ?? PresetsDir();
        var presets = new List<BlockTintPreset>();
        try
        {
            if (!Directory.Exists(folder))
            {
                return presets;
            }

            foreach (string file in Directory.EnumerateFiles(folder, "*.json")
                         .OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    using JsonDocument document = JsonDocument.Parse(File.ReadAllText(file, Encoding.UTF8));
                    JsonElement root = document.RootElement;
                    if (root.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    string name = Text(root, "name").Trim();
                    if (name.Length == 0)
                    {
                        name = Path.GetFileNameWithoutExtension(file).Trim();
                    }

                    if (name.Length == 0 || IsBuiltInName(name))
                    {
                        continue;
                    }

                    BlockTints tints = BlockTints.Parse(
                        Text(root, "leaves"), Text(root, "grass"), Text(root, "grass_block"), Text(root, "water"));
                    if (presets.Any(preset => preset.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                    {
                        continue;
                    }

                    presets.Add(new BlockTintPreset(name, tints, false));
                }
                catch (Exception)
                {
                    // a damaged custom file must not hide the other presets
                }
            }
        }
        catch (Exception)
        {
            // unreadable profile: the built-in presets still work
        }

        presets.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name));
        return presets;
    }

    /// <summary>Why a preset name cannot be saved, or null when it is valid.</summary>
    public static string? ValidateName(string? name)
    {
        string trimmed = (name ?? string.Empty).Trim();
        if (trimmed.Length == 0)
        {
            return "Entrez un nom de preset.";
        }

        if (trimmed.Length > MaxNameLength)
        {
            return $"{MaxNameLength} caractères maximum.";
        }

        if (IsBuiltInName(trimmed))
        {
            return $"« {trimmed} » est un preset interne : choisissez un autre nom.";
        }

        return null;
    }

    /// <summary>True when a custom preset (not a built-in) already uses this name.</summary>
    public static bool ExistsCustom(string? name, string? dir = null)
    {
        string trimmed = (name ?? string.Empty).Trim();
        return trimmed.Length > 0 && !IsBuiltInName(trimmed)
            && LoadCustom(dir).Any(preset => preset.Name.Equals(trimmed, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Save the four colours under a custom name; built-in names are refused.</summary>
    public static bool SaveCustom(string name, BlockTints tints, out string? error, string? dir = null)
    {
        error = ValidateName(name);
        if (error is not null)
        {
            return false;
        }

        string trimmed = (name ?? string.Empty).Trim();
        string folder = dir ?? PresetsDir();
        try
        {
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, FileName(trimmed) + ".json");
            var data = new Dictionary<string, string>
            {
                ["name"] = trimmed,
                ["leaves"] = tints.Leaves.Hex,
                ["grass"] = tints.Grass.Hex,
                ["grass_block"] = tints.GrassBlock.Hex,
                ["water"] = tints.Water.Hex,
            };
            string json = JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true });
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, json, new UTF8Encoding(false));
            File.Move(tmp, path, true);
            error = null;
            return true;
        }
        catch (Exception exception)
        {
            error = "sauvegarde impossible : " + exception.Message;
            return false;
        }
    }

    /// <summary>Delete a custom preset file; a built-in preset is never deleted.</summary>
    public static bool DeleteCustom(string name, string? dir = null)
    {
        string trimmed = (name ?? string.Empty).Trim();
        if (trimmed.Length == 0 || IsBuiltInName(trimmed))
        {
            return false;
        }

        string folder = dir ?? PresetsDir();
        try
        {
            if (!Directory.Exists(folder))
            {
                return false;
            }

            string direct = Path.Combine(folder, FileName(trimmed) + ".json");
            if (File.Exists(direct))
            {
                File.Delete(direct);
                return true;
            }

            // a file dropped by hand may use another file name: match its stored name
            foreach (string file in Directory.EnumerateFiles(folder, "*.json"))
            {
                try
                {
                    using JsonDocument document = JsonDocument.Parse(File.ReadAllText(file, Encoding.UTF8));
                    if (document.RootElement.ValueKind == JsonValueKind.Object
                        && Text(document.RootElement, "name").Trim()
                            .Equals(trimmed, StringComparison.OrdinalIgnoreCase))
                    {
                        File.Delete(file);
                        return true;
                    }
                }
                catch (Exception)
                {
                    // unreadable file: skip it
                }
            }

            return false;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// File name of one custom preset: the readable part of the name plus a
    /// short hash of the exact name. Names that differ only by punctuation or
    /// spacing ("Mon preset" / "Mon-preset") never share a file.
    /// </summary>
    private static string FileName(string name)
    {
        string trimmed = name.Trim().ToLowerInvariant();
        var builder = new StringBuilder();
        foreach (char c in trimmed)
        {
            builder.Append(char.IsLetterOrDigit(c) ? c : '_');
        }

        string value = builder.ToString().Trim('_');
        while (value.Contains("__", StringComparison.Ordinal))
        {
            value = value.Replace("__", "_", StringComparison.Ordinal);
        }

        if (value.Length == 0)
        {
            value = "preset";
        }
        else if (value.Length > 24)
        {
            value = value[..24];
        }

        uint hash = 2166136261;
        foreach (char c in trimmed)
        {
            hash ^= c;
            hash *= 16777619;
        }

        return $"{value}_{hash:x8}";
    }

    private static string Text(JsonElement root, string property) =>
        root.TryGetProperty(property, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;

    private static BlockTints Tints(string leaves, string grass, string grassBlock, string? water = null) =>
        BlockTints.Parse(leaves, grass, grassBlock, water);
}
