using System.Text;

namespace MCintoSM64.Core.App;

/// <summary>
/// Application paths. The editor keeps its remembered folders in
/// <c>%APPDATA%/JMD/SM64xMinecraft/folders.ini</c>, exactly like the Python
/// version, so both apps share the same settings file.
/// </summary>
public static class AppPaths
{
    public const string VendorDir = "JMD";
    public const string AppDirName = "SM64xMinecraft";

    public static string ConfigDir()
    {
        string? baseDir = Environment.GetEnvironmentVariable("APPDATA");
        if (string.IsNullOrEmpty(baseDir))
        {
            baseDir = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        }

        if (string.IsNullOrEmpty(baseDir))
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            baseDir = Path.Combine(home, ".config");
        }

        return Path.Combine(baseDir, VendorDir, AppDirName);
    }

    public static string FolderSettingsPath() => Path.Combine(ConfigDir(), "folders.ini");

    /// <summary>Log folder: next to the executable when not running from a build tree.</summary>
    public static string LogDir()
    {
        string baseDir = AppContext.BaseDirectory;
        try
        {
            Directory.CreateDirectory(baseDir);
            return baseDir;
        }
        catch (Exception)
        {
            return ConfigDir();
        }
    }
}

/// <summary>Reads and writes the shared <c>folders.ini</c> (INI, UTF-8).</summary>
public sealed class Folders
{
    public static readonly string[] Keys = { "structure", "project", "export", "textures" };

    private readonly Dictionary<string, string> _values = new(StringComparer.OrdinalIgnoreCase);

    public Folders(string? path = null)
    {
        Path_ = path ?? AppPaths.FolderSettingsPath();
    }

    public string Path_ { get; }

    public bool AutoRender { get; private set; }

    /// <summary>Render backend saved by the user: <c>auto</c>, <c>gpu</c> or <c>software</c>.</summary>
    public string RenderBackend { get; private set; } = "auto";

    /// <summary>Preview frame-rate limit: 60 or 30 frames per second, 0 = none.</summary>
    public int FpsLimit { get; private set; } = 60;

    /// <summary>
    /// True draws the real 8x8 item icons on the 3D markers; false draws the
    /// coloured disc with its letter. Saved as <c>real_icons_3d</c> in
    /// <c>[settings]</c>, on by default.
    /// </summary>
    public bool RealIcons3D { get; private set; } = true;

    /// <summary>
    /// Object kinds whose icon the user hid from the views. Saved as
    /// <c>hidden_icons</c> in <c>[settings]</c>, so the choice survives a restart;
    /// an empty list shows every icon.
    /// </summary>
    public IReadOnlyList<string> HiddenIcons { get; private set; } = Array.Empty<string>();

    /// <summary>Export: drop true blue coins to the floor or water surface below. Off by default.</summary>
    public bool GroundBlueCoins { get; private set; }

    /// <summary>Export: drop red coins to the floor or water surface below. Off by default.</summary>
    public bool GroundRedCoins { get; private set; }

    /// <summary>Export: drop yellow coins to the floor or water surface below. Off by default.</summary>
    public bool GroundYellowCoins { get; private set; }

    private static bool IsOn(string value) =>
        value.Equals("true", StringComparison.OrdinalIgnoreCase) || value == "1";

    public static Folders Load(string? path = null)
    {
        var folders = new Folders(path);
        try
        {
            if (!File.Exists(folders.Path_))
            {
                return folders;
            }

            string section = "";
            foreach (string rawLine in File.ReadAllLines(folders.Path_, Encoding.UTF8))
            {
                string line = rawLine.Trim();
                if (line.Length == 0 || line.StartsWith(';') || line.StartsWith('#'))
                {
                    continue;
                }

                if (line.StartsWith('[') && line.EndsWith(']'))
                {
                    section = line[1..^1].Trim().ToLowerInvariant();
                    continue;
                }

                int eq = line.IndexOf('=');
                if (eq <= 0)
                {
                    continue;
                }

                string key = line[..eq].Trim();
                string value = line[(eq + 1)..].Trim();
                if (section == "folders")
                {
                    folders._values[key] = value;
                }
                else if (section == "settings")
                {
                    if (key.Equals("auto_render", StringComparison.OrdinalIgnoreCase))
                    {
                        folders.AutoRender = value.Equals("true", StringComparison.OrdinalIgnoreCase)
                                              || value == "1";
                    }
                    else if (key.Equals("render_backend", StringComparison.OrdinalIgnoreCase) && value.Length > 0)
                    {
                        folders.RenderBackend = value.ToLowerInvariant();
                    }
                    else if (key.Equals("fps_limit", StringComparison.OrdinalIgnoreCase)
                             && int.TryParse(value, out int limit))
                    {
                        folders.FpsLimit = NormalizeFpsLimit(limit);
                    }
                    else if (key.Equals("hidden_icons", StringComparison.OrdinalIgnoreCase))
                    {
                        folders.HiddenIcons = SplitKinds(value);
                    }
                    else if (key.Equals("real_icons_3d", StringComparison.OrdinalIgnoreCase))
                    {
                        folders.RealIcons3D = !(value.Equals("false", StringComparison.OrdinalIgnoreCase)
                                               || value == "0");
                    }
                    else if (key.Equals("ground_blue_coins", StringComparison.OrdinalIgnoreCase))
                    {
                        folders.GroundBlueCoins = IsOn(value);
                    }
                    else if (key.Equals("ground_red_coins", StringComparison.OrdinalIgnoreCase))
                    {
                        folders.GroundRedCoins = IsOn(value);
                    }
                    else if (key.Equals("ground_yellow_coins", StringComparison.OrdinalIgnoreCase))
                    {
                        folders.GroundYellowCoins = IsOn(value);
                    }
                }
            }
        }
        catch (Exception)
        {
            // A locked or unreadable profile must not stop the editor.
        }

        return folders;
    }

    public string Get(string key, string fallback = "")
    {
        foreach (string candidate in new[] { _values.GetValueOrDefault(key, ""), fallback })
        {
            if (!string.IsNullOrEmpty(candidate) && Directory.Exists(candidate))
            {
                return candidate;
            }
        }

        return "";
    }

    public void Set(string key, string path, bool save = true)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        string normalized = System.IO.Path.GetFullPath(path);
        if (_values.GetValueOrDefault(key) == normalized && File.Exists(Path_))
        {
            return;
        }

        _values[key] = normalized;
        if (save)
        {
            Save();
        }
    }

    public void SetAutoRender(bool enabled)
    {
        if (AutoRender == enabled)
        {
            return;
        }

        AutoRender = enabled;
        Save();
    }

    public void SetHiddenIcons(IEnumerable<string> kinds)
    {
        string[] normalized = kinds
            .Where(kind => !string.IsNullOrWhiteSpace(kind))
            .Select(kind => kind.Trim())
            .Distinct(StringComparer.Ordinal)
            .OrderBy(kind => kind, StringComparer.Ordinal)
            .ToArray();
        if (HiddenIcons.SequenceEqual(normalized))
        {
            return;
        }

        HiddenIcons = normalized;
        Save();
    }

    private static string[] SplitKinds(string value) => value
        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Distinct(StringComparer.Ordinal)
        .OrderBy(kind => kind, StringComparer.Ordinal)
        .ToArray();

    /// <summary>Only 60, 30 and none are offered; any other value falls back to 60.</summary>
    public static int NormalizeFpsLimit(int limit) => limit switch
    {
        <= 0 => 0,
        <= 45 => 30,
        _ => 60,
    };

    public void SetFpsLimit(int limit)
    {
        int normalized = NormalizeFpsLimit(limit);
        if (FpsLimit == normalized)
        {
            return;
        }

        FpsLimit = normalized;
        Save();
    }

    public void SetRealIcons3D(bool on)
    {
        if (RealIcons3D == on)
        {
            return;
        }

        RealIcons3D = on;
        Save();
    }

    public void SetRenderBackend(string backend)
    {
        string normalized = backend.ToLowerInvariant();
        if (normalized is not ("auto" or "gpu" or "vulkan" or "software"))
        {
            normalized = "auto";
        }

        if (RenderBackend == normalized)
        {
            return;
        }

        RenderBackend = normalized;
        Save();
    }

    /// <summary>Saves the three export coin-grounding switches at once.</summary>
    public void SetGroundCoins(bool blue, bool red, bool yellow)
    {
        if (GroundBlueCoins == blue && GroundRedCoins == red && GroundYellowCoins == yellow)
        {
            return;
        }

        GroundBlueCoins = blue;
        GroundRedCoins = red;
        GroundYellowCoins = yellow;
        Save();
    }

    public void Save()
    {
        try
        {
            string parent = System.IO.Path.GetDirectoryName(Path_) ?? AppPaths.ConfigDir();
            Directory.CreateDirectory(parent);
            var builder = new StringBuilder();
            builder.AppendLine("[folders]");
            foreach (string key in Keys)
            {
                if (_values.TryGetValue(key, out string? value) && !string.IsNullOrEmpty(value))
                {
                    builder.AppendLine(key + " = " + value);
                }
            }

            builder.AppendLine();
            builder.AppendLine("[settings]");
            builder.AppendLine("auto_render = " + (AutoRender ? "true" : "false"));
            builder.AppendLine("render_backend = " + RenderBackend);
            builder.AppendLine("fps_limit = " + FpsLimit);
            builder.AppendLine("hidden_icons = " + string.Join(",", HiddenIcons));
            builder.AppendLine("real_icons_3d = " + (RealIcons3D ? "true" : "false"));
            builder.AppendLine("ground_blue_coins = " + (GroundBlueCoins ? "true" : "false"));
            builder.AppendLine("ground_red_coins = " + (GroundRedCoins ? "true" : "false"));
            builder.AppendLine("ground_yellow_coins = " + (GroundYellowCoins ? "true" : "false"));
            builder.AppendLine();
            string tmp = Path_ + ".tmp";
            File.WriteAllText(tmp, builder.ToString(), new UTF8Encoding(false));
            File.Move(tmp, Path_, true);
        }
        catch (Exception)
        {
            // read-only profile, OneDrive lock: keep running with in-memory values
        }
    }
}
