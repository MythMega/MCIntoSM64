namespace MCintoSM64.Core.Render;

/// <summary>RGBA8 image, top row first.</summary>
public sealed record TextureImage(int Width, int Height, byte[] Rgba)
{
    public static TextureImage Opaque(int width, int height, byte r, byte g, byte b)
    {
        var data = new byte[width * height * 4];
        for (int i = 0; i < data.Length; i += 4)
        {
            data[i] = r;
            data[i + 1] = g;
            data[i + 2] = b;
            data[i + 3] = 255;
        }

        return new TextureImage(width, height, data);
    }

    public (byte R, byte G, byte B) Average()
    {
        long r = 0, g = 0, b = 0, n = 0;
        for (int i = 0; i < Rgba.Length; i += 4)
        {
            if (Rgba[i + 3] <= 8)
            {
                continue;
            }

            r += Rgba[i];
            g += Rgba[i + 1];
            b += Rgba[i + 2];
            n++;
        }

        if (n == 0)
        {
            return (170, 170, 170);
        }

        return ((byte)(r / n), (byte)(g / n), (byte)(b / n));
    }
}

/// <summary>Object marker drawn on top of the preview (spawn, coin, teleporter...).</summary>
public sealed record PreviewMarker(
    double X,
    double Y,
    double Z,
    string Label,
    (byte R, byte G, byte B) Colour,
    int Radius = 8,
    int? Group = null,
    string? Kind = null);

/// <summary>Everything one preview frame needs. Camera and framing match preview.py.</summary>
public sealed class PreviewScene
{
    public required IReadOnlyList<Mesh.Face> Faces { get; init; }

    public IReadOnlyDictionary<string, (byte R, byte G, byte B)> Averages { get; init; } =
        new Dictionary<string, (byte, byte, byte)>();

    public IReadOnlyDictionary<string, TextureImage> Textures { get; init; } =
        new Dictionary<string, TextureImage>();

    public int Width { get; set; } = 640;

    public int Height { get; set; } = 460;

    public double Yaw { get; set; } = -0.6;

    public double Pitch { get; set; } = 0.55;

    public double Zoom { get; set; } = 1.0;

    public double PanX { get; set; }

    public double PanY { get; set; }

    public bool TexturesEnabled { get; set; }

    public int LayerMin { get; set; }

    /// <summary>-1 = no upper cut.</summary>
    public int LayerMax { get; set; } = -1;

    public IReadOnlyList<PreviewMarker> Markers { get; set; } = Array.Empty<PreviewMarker>();

    public bool ShowGrid { get; set; } = true;

    /// <summary>Alpha multiplier of the transparent layer (0.55 textured, 130/255 flat).</summary>
    public double AlphaFactor { get; set; } = 0.55;

    public (byte R, byte G, byte B) Background { get; set; } = (32, 36, 44);
}

public enum RenderBackend
{
    Software,

    /// <summary>OpenGL (Avalonia GL control).</summary>
    Gpu,

    /// <summary>Vulkan, rendered offscreen and copied back.</summary>
    Vulkan,
}

public sealed record PreviewResult(TextureImage Image, RenderBackend Backend, double Milliseconds, string? Error = null);

/// <summary>A preview renderer: either the OpenGL one or the software fallback.</summary>
public interface IPreviewRenderer
{
    RenderBackend Backend { get; }

    Task<PreviewResult> RenderAsync(PreviewScene scene, CancellationToken cancellationToken = default);
}
