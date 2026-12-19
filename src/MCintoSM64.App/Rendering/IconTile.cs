using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using MCintoSM64.App.Views;
using MCintoSM64.Core.Models;

namespace MCintoSM64.App.Rendering;

/// <summary>
/// One icon tile: a dark rounded square with the 8x8 icon in crisp pixels, or
/// the coloured disc with its letter when the icon file is missing, plus the
/// teleporter destination badge. The surface map, the 3D overlay and the
/// palettes all draw through here, so the three look the same.
/// </summary>
public static class IconTile
{
    private static readonly IBrush Background = new SolidColorBrush(Color.FromArgb(0xD8, 12, 14, 18));
    private static readonly IBrush BadgeInk = new SolidColorBrush(Color.Parse("#CBD5E1"));
    private static readonly IBrush LetterInk = new SolidColorBrush(Color.FromRgb(12, 14, 18));
    private const double Corner = 3;

    public static void Draw(
        DrawingContext context,
        Rect tile,
        string kind,
        string? label,
        Color fallback,
        IPen? border = null,
        bool badge = true,
        bool useIcon = true)
    {
        Bitmap? icon = useIcon ? IconLibrary.Load(kind) : null;
        if (icon is null)
        {
            // no icon file: the coloured disc with its letter still works
            double radius = Math.Max(3, tile.Width / 2);
            Point centre = tile.Center;
            context.DrawEllipse(LetterInk, border, centre, radius, radius);
            context.DrawEllipse(new SolidColorBrush(fallback), null, centre,
                Math.Max(2, radius - 3), Math.Max(2, radius - 3));
            DrawLabel(context, label, centre, LetterInk, radius >= 10 ? 12 : 10);
            return;
        }

        context.DrawRectangle(Background, border, new RoundedRect(tile, Corner));
        using (context.PushRenderOptions(
            new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.None }))
        {
            context.DrawImage(icon, tile.Deflate(2));
        }

        if (badge && ProjectNames.IsWarp(kind) && !string.IsNullOrEmpty(label))
        {
            // the destination zone stays readable on a corner badge
            var corner = new Point(tile.Right - 2, tile.Bottom - 2);
            context.DrawEllipse(LetterInk, new Pen(BadgeInk, 1), corner, 6, 6);
            DrawLabel(context, label, corner, BadgeInk, 8);
        }
    }

    private static void DrawLabel(DrawingContext context, string? text, Point centre, IBrush brush, double size)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        var formatted = new FormattedText(
            text,
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            new Typeface("Inter"),
            size,
            brush);
        context.DrawText(formatted, new Point(centre.X - (formatted.Width / 2), centre.Y - (formatted.Height / 2)));
    }
}

/// <summary>The same tile as a control, for the palette lists.</summary>
public sealed class IconTileControl : Control
{
    private readonly string _kind;
    private readonly string? _label;
    private readonly Color _fallback;
    private readonly bool _badge;
    private readonly IPen _border = new Pen(new SolidColorBrush(Color.Parse("#0E1116")), 1);

    public IconTileControl(string kind, string? label, Color fallback, double side = 22, bool badge = true)
    {
        _kind = kind;
        _label = label;
        _fallback = fallback;
        _badge = badge;
        Width = side;
        Height = side;
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        IconTile.Draw(context, new Rect(0, 0, Bounds.Width, Bounds.Height), _kind, _label, _fallback, _border, _badge);
    }
}
