using MCintoSM64.Core.App;

namespace MCintoSM64.App.Services;

/// <summary>
/// Object kinds the user hid from the two views. A hidden object stays in the
/// project and in the exported mod: only its marker is skipped, on the surface
/// map and on the 3D preview. The list is kept in <c>folders.ini</c>, so the
/// choice survives a restart.
/// </summary>
public static class IconVisibility
{
    private static readonly HashSet<string> Hidden = new(StringComparer.Ordinal);
    private static Folders? _folders;

    /// <summary>Reads the saved kinds once, at start-up.</summary>
    public static void Load(Folders folders)
    {
        _folders = folders;
        Hidden.Clear();
        foreach (string kind in folders.HiddenIcons)
        {
            Hidden.Add(kind);
        }
    }

    /// <summary>The hidden kinds, sorted, ready for <see cref="Folders.SetHiddenIcons"/>.</summary>
    public static IReadOnlyCollection<string> HiddenKinds => Hidden;

    public static bool IsVisible(string? kind) => kind is null || !Hidden.Contains(kind);

    public static void Set(string kind, bool visible)
    {
        if (visible ? !Hidden.Remove(kind) : !Hidden.Add(kind))
        {
            return;
        }

        Save();
    }

    public static void SetAll(IEnumerable<string> kinds, bool visible)
    {
        bool changed = false;
        foreach (string kind in kinds)
        {
            changed |= visible ? Hidden.Remove(kind) : Hidden.Add(kind);
        }

        if (changed)
        {
            Save();
        }
    }

    private static void Save() => _folders?.SetHiddenIcons(Hidden);
}
