using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using MCintoSM64.App.Services;
using MCintoSM64.Core.Render;

namespace MCintoSM64.App.Rendering;

/// <summary>
/// Marker layer drawn above the 3D preview. Both renderers project with the
/// same <see cref="PreviewProjection"/>, so a marker always sits on its block.
/// Each marker shows the same tile as the surface map and the palettes
/// (<see cref="IconTile"/>), and a hidden kind is skipped.
/// </summary>
public sealed class PreviewOverlay : Control
{
    private static readonly IPen Border = new Pen(new SolidColorBrush(Color.FromRgb(12, 14, 18)), 1);

    private PreviewScene? _scene;
    private PreviewProjection? _projection;

    /// <summary>True draws the 8x8 item icon; false the coloured disc and letter.</summary>
    public bool UseRealIcons { get; set; } = true;

    public PreviewOverlay()
    {
        IsHitTestVisible = false;
    }

    public void SetScene(PreviewScene? scene)
    {
        _scene = scene;
        _projection = scene is null ? null : PreviewProjection.Compute(scene);
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (_scene is null || _projection is null)
        {
            return;
        }

        foreach (PreviewMarker marker in _scene.Markers)
        {
            if (!IconVisibility.IsVisible(marker.Kind))
            {
                continue;
            }

            (double x, double y) = _projection.ToScreen(marker.X, marker.Y, marker.Z);
            if (x < -20 || y < -20 || x > Bounds.Width + 20 || y > Bounds.Height + 20)
            {
                continue;
            }

            double side = Math.Max(18.0, marker.Radius * 2.0);
            var tile = new Rect(Math.Round(x - (side / 2)), Math.Round(y - (side / 2)), side, side);
            IconTile.Draw(
                context,
                tile,
                marker.Kind ?? string.Empty,
                marker.Label,
                Color.FromRgb(marker.Colour.R, marker.Colour.G, marker.Colour.B),
                Border,
                useIcon: UseRealIcons);
        }
    }
}
