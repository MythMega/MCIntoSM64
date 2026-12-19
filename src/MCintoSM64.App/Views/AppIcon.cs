using Avalonia.Controls;
using Avalonia.Platform;

namespace MCintoSM64.App.Views;

/// <summary>The application icon, shared by every window.</summary>
internal static class AppIcon
{
    /// <summary>Windows takes the multi-size ICO; other desktops take the PNG.</summary>
    public static WindowIcon Load()
    {
        string file = OperatingSystem.IsWindows() ? "icon.ico" : "icon.png";
        string assembly = typeof(AppIcon).Assembly.GetName().Name!;
        using Stream stream = AssetLoader.Open(new Uri($"avares://{assembly}/Assets/{file}"));
        return new WindowIcon(stream);
    }
}
