namespace MCintoSM64.Core.Render;

/// <summary>
/// Small triangle rasteriser: flat fill, texture sampling, alpha blend.
///
/// The three edge functions are linear in x and y, so the loop evaluates them
/// once per scanline and then adds a constant per pixel. The inside test is the
/// same sign test as before, so the picture does not change.
/// </summary>
internal static class Rasterizer
{
    public static void Triangle(
        byte[] pixels, int width, int height,
        double x0, double y0, double x1, double y1, double x2, double y2,
        (byte R, byte G, byte B) colour, double alpha,
        TextureImage? texture,
        double u0, double v0, double u1, double v1, double u2, double v2,
        double shade, bool textured)
    {
        double area = ((x1 - x0) * (y2 - y0)) - ((y1 - y0) * (x2 - x0));
        if (Math.Abs(area) < 1e-9)
        {
            return;
        }

        int minX = Math.Max(0, (int)Math.Floor(Math.Min(x0, Math.Min(x1, x2))));
        int maxX = Math.Min(width - 1, (int)Math.Ceiling(Math.Max(x0, Math.Max(x1, x2))));
        int minY = Math.Max(0, (int)Math.Floor(Math.Min(y0, Math.Min(y1, y2))));
        int maxY = Math.Min(height - 1, (int)Math.Ceiling(Math.Max(y0, Math.Max(y1, y2))));
        if (minX > maxX || minY > maxY)
        {
            return;
        }

        double inverse = 1.0 / area;

        // w0 = (x1 - x)(y2 - y) - (y1 - y)(x2 - x), same for w1 and w2, expanded
        // to A*x + B*y + C.
        double a0 = y1 - y2, b0 = x2 - x1, c0 = (x1 * y2) - (x2 * y1);
        double a1 = y2 - y0, b1 = x0 - x2, c1 = (x2 * y0) - (x0 * y2);
        double a2 = y0 - y1, b2 = x1 - x0, c2 = (x0 * y1) - (x1 * y0);

        double left = minX + 0.5;
        bool sampled = textured && texture is not null;
        int tw = texture?.Width ?? 1;
        int th = texture?.Height ?? 1;
        byte[]? tex = sampled ? texture!.Rgba : null;

        for (int py = minY; py <= maxY; py++)
        {
            double fy = py + 0.5;
            double w0 = (a0 * left) + (b0 * fy) + c0;
            double w1 = (a1 * left) + (b1 * fy) + c1;
            double w2 = (a2 * left) + (b2 * fy) + c2;
            int row = py * width;
            for (int px = minX; px <= maxX; px++, w0 += a0, w1 += a1, w2 += a2)
            {
                bool inside = (w0 >= 0 && w1 >= 0 && w2 >= 0) || (w0 <= 0 && w1 <= 0 && w2 <= 0);
                if (!inside)
                {
                    continue;
                }

                if (tex is null)
                {
                    Blend(pixels, (row + px) * 4, colour, alpha);
                    continue;
                }

                double bu = (w0 * inverse * u0) + (w1 * inverse * u1) + (w2 * inverse * u2);
                double bv = (w0 * inverse * v0) + (w1 * inverse * v1) + (w2 * inverse * v2);
                int iu = (int)Math.Floor(bu) % tw;
                int iv = (int)Math.Floor(bv) % th;
                if (iu < 0) iu += tw;
                if (iv < 0) iv += th;
                int offset = ((iv * tw) + iu) * 4;
                double a = alpha * (tex[offset + 3] / 255.0);
                if (a <= 0.002)
                {
                    continue;
                }

                var sample = (
                    (byte)Math.Min(255, tex[offset] * shade),
                    (byte)Math.Min(255, tex[offset + 1] * shade),
                    (byte)Math.Min(255, tex[offset + 2] * shade));
                Blend(pixels, (row + px) * 4, sample, a);
            }
        }
    }

    private static void Blend(
        byte[] pixels, int offset,
        (byte R, byte G, byte B) colour, double alpha)
    {
        if (alpha >= 0.999)
        {
            pixels[offset] = colour.R;
            pixels[offset + 1] = colour.G;
            pixels[offset + 2] = colour.B;
            pixels[offset + 3] = 255;
            return;
        }

        double keep = 1.0 - alpha;
        pixels[offset] = (byte)Math.Clamp((pixels[offset] * keep) + (colour.R * alpha), 0, 255);
        pixels[offset + 1] = (byte)Math.Clamp((pixels[offset + 1] * keep) + (colour.G * alpha), 0, 255);
        pixels[offset + 2] = (byte)Math.Clamp((pixels[offset + 2] * keep) + (colour.B * alpha), 0, 255);
        pixels[offset + 3] = 255;
    }

    public static void BlendPixel(
        byte[] pixels, int width, int height, int x, int y,
        (byte R, byte G, byte B) colour, double alpha)
    {
        if (x < 0 || y < 0 || x >= width || y >= height)
        {
            return;
        }

        Blend(pixels, ((y * width) + x) * 4, colour, alpha);
    }
}
