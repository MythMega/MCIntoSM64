using System.Diagnostics;
using MCintoSM64.Core.Mesh;

namespace MCintoSM64.Core.Render;

/// <summary>
/// Software preview renderer: orthographic camera, painter's algorithm, flat
/// or textured faces. This is the fallback when OpenGL is not available, and
/// it produces the same picture as the Python Pillow renderer.
/// </summary>
public sealed class SoftwarePreviewRenderer : IPreviewRenderer
{
    public RenderBackend Backend => RenderBackend.Software;

    public Task<PreviewResult> RenderAsync(PreviewScene scene, CancellationToken cancellationToken = default)
    {
        var watch = Stopwatch.StartNew();
        TextureImage image = Render(scene, cancellationToken);
        return Task.FromResult(new PreviewResult(image, Backend, watch.Elapsed.TotalMilliseconds));
    }

    private sealed record Item(double Depth, double[] X, double[] Y, (byte R, byte G, byte B) Colour, bool Alpha, Face Face, double[] U, double[] V);

    private static (double X, double Y, double Z) Rotate(double x, double y, double z, double yaw, double pitch)
    {
        double cy = Math.Cos(yaw), sy = Math.Sin(yaw);
        double rx = (x * cy) - (z * sy);
        double rz = (x * sy) + (z * cy);
        double cp = Math.Cos(pitch), sp = Math.Sin(pitch);
        return (rx, (y * cp) + (rz * sp), (-y * sp) + (rz * cp));
    }

    public static TextureImage Render(PreviewScene scene, CancellationToken cancellationToken = default)
    {
        int width = Math.Max(1, scene.Width);
        int height = Math.Max(1, scene.Height);
        var pixels = new byte[width * height * 4];
        Fill(pixels, scene.Background);

        List<Face> clipped = PreviewClipper.LayerFaces(
            scene.Faces,
            scene.LayerMin,
            scene.LayerMax >= 0 ? scene.LayerMax : null);
        List<Face> visible = clipped.Where(f => f.Layer != "hidden").ToList();
        if (visible.Count == 0)
        {
            return new TextureImage(width, height, pixels);
        }

        // rotation centre: bounding box of every clipped face (hidden included)
        var lo = new[] { double.MaxValue, double.MaxValue, double.MaxValue };
        var hi = new[] { double.MinValue, double.MinValue, double.MinValue };
        foreach (Face face in clipped)
        {
            double units = face.UnitsPerBlock;
            foreach (Vec3i point in face.Points)
            {
                UpdateBounds(lo, hi, point.X / units, point.Y / units, point.Z / units);
            }
        }

        double cx = (lo[0] + hi[0]) / 2.0;
        double cy = (lo[1] + hi[1]) / 2.0;
        double cz = (lo[2] + hi[2]) / 2.0;

        double minX = double.MaxValue, maxX = double.MinValue;
        double minY = double.MaxValue, maxY = double.MinValue;
        var markers = new List<(double X, double Y)>();
        foreach (PreviewMarker marker in scene.Markers)
        {
            var rotated = Rotate(marker.X - cx, marker.Y - cy, marker.Z - cz, scene.Yaw, scene.Pitch);
            markers.Add((rotated.X, rotated.Y));
            minX = Math.Min(minX, rotated.X);
            maxX = Math.Max(maxX, rotated.X);
            minY = Math.Min(minY, rotated.Y);
            maxY = Math.Max(maxY, rotated.Y);
        }

        var items = new List<Item>(visible.Count);
        int guard = 0;
        foreach (Face face in visible)
        {
            if ((guard++ & 0x3FF) == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            Vec3d normal = face.Normal();
            var rotatedNormal = Rotate(normal.X, normal.Y, normal.Z, scene.Yaw, scene.Pitch);
            // a cross quad is drawn from both sides, like the cutout material
            if (rotatedNormal.Z >= -1e-6 && face.UvMode != "cross")
            {
                continue;
            }

            int count = face.Points.Length;
            var xs = new double[count];
            var ys = new double[count];
            var us = new double[count];
            var vs = new double[count];
            double depth = 0;
            double units = face.UnitsPerBlock;
            for (int i = 0; i < count; i++)
            {
                Vec3i point = face.Points[i];
                double bx = (point.X / units) - cx;
                double by = (point.Y / units) - cy;
                double bz = (point.Z / units) - cz;
                var rotated = Rotate(bx, by, bz, scene.Yaw, scene.Pitch);
                xs[i] = rotated.X;
                ys[i] = rotated.Y;
                depth += rotated.Z;
                (double u, double v) = PreviewGeometry.FaceUv(face, point.X, point.Y, point.Z);
                us[i] = u;
                vs[i] = v;
                minX = Math.Min(minX, rotated.X);
                maxX = Math.Max(maxX, rotated.X);
                minY = Math.Min(minY, rotated.Y);
                maxY = Math.Max(maxY, rotated.Y);
            }

            (byte R, byte G, byte B) colour = scene.Averages.TryGetValue(face.Tex, out var avg)
                ? avg
                : ((byte)170, (byte)170, (byte)170);
            double k = face.Shade / 255.0;
            var shaded = (
                (byte)Math.Min(255, (int)(colour.R * k)),
                (byte)Math.Min(255, (int)(colour.G * k)),
                (byte)Math.Min(255, (int)(colour.B * k)));
            items.Add(new Item(depth / count, xs, ys, shaded, face.Layer == "alpha", face, us, vs));
        }

        if (items.Count == 0)
        {
            return new TextureImage(width, height, pixels);
        }

        double spanX = Math.Max(1e-6, maxX - minX);
        double spanY = Math.Max(1e-6, maxY - minY);
        double scale = Math.Min(width * 0.92 / spanX, height * 0.92 / spanY) * Math.Max(0.05, scene.Zoom);
        double ox = (width / 2.0) - (scale * (minX + maxX) / 2.0) + scene.PanX;
        double oy = (height / 2.0) + (scale * (minY + maxY) / 2.0) + scene.PanY;

        if (scene.ShowGrid)
        {
            double baseY = lo[1] - cy;
            var corners = new[]
            {
                (lo[0] - cx, baseY, lo[2] - cz),
                (hi[0] - cx, baseY, lo[2] - cz),
                (hi[0] - cx, baseY, hi[2] - cz),
                (lo[0] - cx, baseY, hi[2] - cz),
            };
            var screen = new List<(double X, double Y)>();
            foreach (var corner in corners)
            {
                var rotated = Rotate(corner.Item1, corner.Item2, corner.Item3, scene.Yaw, scene.Pitch);
                screen.Add((ox + (rotated.X * scale), oy - (rotated.Y * scale)));
            }

            for (int i = 0; i < screen.Count; i++)
            {
                var a = screen[i];
                var b = screen[(i + 1) % screen.Count];
                DrawLine(pixels, width, height, a.X, a.Y, b.X, b.Y, (58, 64, 76), 0.33);
            }
        }

        items.Sort((a, b) => b.Depth.CompareTo(a.Depth));

        Dictionary<string, TextureImage>? textures = null;
        if (scene.TexturesEnabled && scene.Textures.Count > 0)
        {
            textures = new Dictionary<string, TextureImage>(StringComparer.Ordinal);
            foreach (Face face in visible)
            {
                if (scene.Textures.TryGetValue(face.Tex, out TextureImage? tex))
                {
                    textures[face.Tex] = tex;
                }
            }
        }

        // Base pass: flat colours. A face that the textured pass will paint on
        // top is skipped here, because the textured pass covers exactly the same
        // pixels; drawing it twice was the bulk of the software frame time.
        foreach (Item item in items)
        {
            if (textures is not null && textures.ContainsKey(item.Face.Tex))
            {
                continue;
            }

            double alpha = item.Alpha ? 130.0 / 255.0 : 1.0;
            FillPolygon(pixels, width, height, item, scale, ox, oy, alpha);
        }

        if (textures is not null)
        {
            foreach (Item item in items)
            {
                if (!textures.TryGetValue(item.Face.Tex, out TextureImage? tex))
                {
                    continue;
                }

                double layerAlpha = item.Alpha ? scene.AlphaFactor : 1.0;
                TexturePolygon(pixels, width, height, item, tex, scale, ox, oy, layerAlpha, cancellationToken);
            }
        }

        return new TextureImage(width, height, pixels);
    }

    private static void Fill(byte[] pixels, (byte R, byte G, byte B) colour)
    {
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = colour.R;
            pixels[i + 1] = colour.G;
            pixels[i + 2] = colour.B;
            pixels[i + 3] = 255;
        }
    }

    private static void UpdateBounds(double[] lo, double[] hi, double x, double y, double z)
    {
        if (x < lo[0]) lo[0] = x;
        if (y < lo[1]) lo[1] = y;
        if (z < lo[2]) lo[2] = z;
        if (x > hi[0]) hi[0] = x;
        if (y > hi[1]) hi[1] = y;
        if (z > hi[2]) hi[2] = z;
    }

    private static void FillPolygon(
        byte[] pixels, int width, int height, Item item, double scale, double ox, double oy, double alpha)
    {
        int n = item.X.Length;
        for (int i = 1; i < n - 1; i++)
        {
            double x0 = ox + (item.X[0] * scale), y0 = oy - (item.Y[0] * scale);
            double x1 = ox + (item.X[i] * scale), y1 = oy - (item.Y[i] * scale);
            double x2 = ox + (item.X[i + 1] * scale), y2 = oy - (item.Y[i + 1] * scale);
            Rasterizer.Triangle(
                pixels, width, height,
                x0, y0, x1, y1, x2, y2,
                item.Colour, alpha,
                null, 0, 0, 0, 0, 0, 0, 0, false);
        }
    }

    private static void TexturePolygon(
        byte[] pixels, int width, int height, Item item, TextureImage tex,
        double scale, double ox, double oy, double alpha, CancellationToken cancellationToken)
    {
        int n = item.X.Length;
        for (int i = 1; i < n - 1; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            double x0 = ox + (item.X[0] * scale), y0 = oy - (item.Y[0] * scale);
            double x1 = ox + (item.X[i] * scale), y1 = oy - (item.Y[i] * scale);
            double x2 = ox + (item.X[i + 1] * scale), y2 = oy - (item.Y[i + 1] * scale);
            Rasterizer.Triangle(
                pixels, width, height,
                x0, y0, x1, y1, x2, y2,
                item.Colour, alpha,
                tex,
                item.U[0], item.V[0], item.U[i], item.V[i], item.U[i + 1], item.V[i + 1],
                item.Face.Shade / 255.0, true);
        }
    }

    private static void DrawLine(
        byte[] pixels, int width, int height, double x0, double y0, double x1, double y1,
        (byte R, byte G, byte B) colour, double alpha)
    {
        double dx = x1 - x0, dy = y1 - y0;
        double span = Math.Sqrt((dx * dx) + (dy * dy));
        if (span < 1e-6)
        {
            return;
        }

        int steps = (int)Math.Ceiling(span);
        for (int i = 0; i <= steps; i++)
        {
            double t = i / (double)steps;
            int px = (int)Math.Round(x0 + (dx * t));
            int py = (int)Math.Round(y0 + (dy * t));
            Rasterizer.BlendPixel(pixels, width, height, px, py, colour, alpha);
        }
    }
}
