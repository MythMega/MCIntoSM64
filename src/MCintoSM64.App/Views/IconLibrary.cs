using Avalonia.Media.Imaging;

namespace MCintoSM64.App.Views;

/// <summary>
/// Loads the 8x8 item icons written by <c>mcintosm64 icons</c>. Looks for a
/// <c>sm64icons</c> folder next to the exe first (where the build script copies
/// it), then walks up to the source tree so a dev run shows the same icons.
/// A missing or unreadable file returns null; the caller then draws the
/// coloured disc with its letter.
/// </summary>
internal static class IconLibrary
{
    private const string FolderName = "sm64icons";
    private static readonly Dictionary<string, Bitmap?> Cache = new(StringComparer.Ordinal);
    private static string? _folder;
    private static bool _searched;

    public static Bitmap? Load(string? id)
    {
        if (string.IsNullOrEmpty(id))
        {
            return null;
        }

        if (Cache.TryGetValue(id, out Bitmap? cached))
        {
            return cached;
        }

        Bitmap? bitmap = null;
        string? folder = Folder();
        if (folder is not null)
        {
            string path = Path.Combine(folder, id + ".png");
            if (File.Exists(path))
            {
                try
                {
                    bitmap = new Bitmap(path);
                }
                catch (Exception)
                {
                    // a broken file must not stop the editor: the disc is drawn
                    bitmap = null;
                }
            }
        }

        Cache[id] = bitmap;
        return bitmap;
    }

    private static string? Folder()
    {
        if (_searched)
        {
            return _folder;
        }

        _searched = true;
        string direct = Path.Combine(AppContext.BaseDirectory, FolderName);
        if (Directory.Exists(direct))
        {
            _folder = direct;
            return _folder;
        }

        // a dev run starts in src/MCintoSM64.App/bin/Release/net9.0
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        for (int i = 0; i < 10 && dir is not null; i++)
        {
            string candidate = Path.Combine(dir.FullName, "App", "MCintoSM64", "assets", FolderName);
            if (Directory.Exists(candidate))
            {
                _folder = candidate;
                return _folder;
            }

            dir = dir.Parent;
        }

        return _folder;
    }
}
