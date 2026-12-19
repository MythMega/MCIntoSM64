using MCintoSM64.Core.Render;
using SkiaSharp;

namespace MCintoSM64.Core.Imaging;

/// <summary>
/// PNG decode/encode helpers built on SkiaSharp (MIT, already part of the
/// Avalonia stack). Everything the editor needs is 16x16 RGBA, so the helpers
/// keep pixel access explicit and predictable.
/// </summary>
public static class Bitmap
{
    public static SKBitmap? Decode(string path)
    {
        try
        {
            return Decode(File.ReadAllBytes(path));
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Decode straight to unpremultiplied RGBA.  Skia's default premultiplied
    /// path loses the colour of fully transparent texels and rounds the RGB of
    /// semi-transparent ones, which would make the exported PNGs differ from
    /// the Python (Pillow) output by one unit.
    /// </summary>
    public static SKBitmap? Decode(byte[] data)
    {
        try
        {
            using var stream = new MemoryStream(data);
            using SKCodec? codec = SKCodec.Create(stream);
            if (codec is null)
            {
                return null;
            }

            SKImageInfo info = codec.Info;
            var target = new SKImageInfo(info.Width, info.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
            var bitmap = new SKBitmap(target);
            SKCodecResult result = codec.GetPixels(target, bitmap.GetPixels());
            if (result is not (SKCodecResult.Success or SKCodecResult.IncompleteInput))
            {
                bitmap.Dispose();
                return null;
            }

            return bitmap;
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static TextureImage ToTextureImage(SKBitmap source)
    {
        var data = new byte[source.Width * source.Height * 4];
        for (int y = 0; y < source.Height; y++)
        {
            for (int x = 0; x < source.Width; x++)
            {
                SKColor pixel = source.GetPixel(x, y);
                int index = ((y * source.Width) + x) * 4;
                data[index] = pixel.Red;
                data[index + 1] = pixel.Green;
                data[index + 2] = pixel.Blue;
                data[index + 3] = pixel.Alpha;
            }
        }

        return new TextureImage(source.Width, source.Height, data);
    }

    public static SKBitmap FromTextureImage(TextureImage image)
    {
        var bitmap = new SKBitmap(new SKImageInfo(image.Width, image.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        for (int y = 0; y < image.Height; y++)
        {
            for (int x = 0; x < image.Width; x++)
            {
                int index = ((y * image.Width) + x) * 4;
                bitmap.SetPixel(x, y, new SKColor(
                    image.Rgba[index], image.Rgba[index + 1], image.Rgba[index + 2], image.Rgba[index + 3]));
            }
        }

        return bitmap;
    }

    public static SKBitmap Copy(SKBitmap source)
    {
        var copy = new SKBitmap(new SKImageInfo(source.Width, source.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        for (int y = 0; y < source.Height; y++)
        {
            for (int x = 0; x < source.Width; x++)
            {
                copy.SetPixel(x, y, source.GetPixel(x, y));
            }
        }

        return copy;
    }

    public static SKBitmap Crop(SKBitmap source, int x, int y, int width, int height)
    {
        var crop = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        for (int row = 0; row < height; row++)
        {
            for (int col = 0; col < width; col++)
            {
                int sx = x + col;
                int sy = y + row;
                crop.SetPixel(col, row,
                    sx >= 0 && sy >= 0 && sx < source.Width && sy < source.Height
                        ? source.GetPixel(sx, sy)
                        : SKColors.Transparent);
            }
        }

        return crop;
    }

    public static SKBitmap Resize(SKBitmap source, int width, int height, SKFilterQuality quality = SKFilterQuality.None)
    {
        SKBitmap? resized = source.Resize(
            new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul), quality);
        if (resized is not null)
        {
            return resized;
        }

        // fallback: nearest sample
        var fallback = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        for (int y = 0; y < height; y++)
        {
            int sy = (int)((long)y * source.Height / Math.Max(1, height));
            for (int x = 0; x < width; x++)
            {
                int sx = (int)((long)x * source.Width / Math.Max(1, width));
                fallback.SetPixel(x, y, source.GetPixel(sx, sy));
            }
        }

        return fallback;
    }

    /// <summary>
    /// Pillow's <c>Image.LANCZOS</c> resize (support 3), ported so a custom
    /// skybox matches the Python exporter. Two separable passes, each rounded
    /// and clamped like Pillow's 8-bit path.
    /// </summary>
    public static TextureImage ResizeLanczos(TextureImage source, int width, int height)
    {
        if (width <= 0 || height <= 0 || source.Width == 0 || source.Height == 0)
        {
            return source;
        }

        if (source.Width == width && source.Height == height)
        {
            return source;
        }

        byte[] rows = ResampleHorizontal(source.Rgba, source.Width, source.Height, width);
        byte[] pixels = ResampleVertical(rows, width, source.Height, height);
        return new TextureImage(width, height, pixels);
    }

    private static (int Start, double[] Weights)[] Coefficients(int inSize, int outSize)
    {
        double scale = (double)inSize / outSize;
        double filterScale = scale < 1 ? 1 : scale;
        double support = 3.0 * filterScale;
        var result = new (int, double[])[outSize];
        for (int index = 0; index < outSize; index++)
        {
            double center = (index + 0.5) * scale;
            int start = (int)(center - support + 0.5);
            if (start < 0)
            {
                start = 0;
            }

            int end = (int)(center + support + 0.5);
            if (end > inSize)
            {
                end = inSize;
            }

            int count = Math.Max(1, end - start);
            var weights = new double[count];
            double total = 0;
            for (int k = 0; k < count; k++)
            {
                weights[k] = Lanczos((k + start - center + 0.5) / filterScale);
                total += weights[k];
            }

            if (total != 0)
            {
                for (int k = 0; k < count; k++)
                {
                    weights[k] /= total;
                }
            }

            result[index] = (start, weights);
        }

        return result;
    }

    private static double Lanczos(double x)
    {
        if (x < 0)
        {
            x = -x;
        }

        if (x < 1e-9)
        {
            return 1.0;
        }

        if (x > 3.0)
        {
            return 0.0;
        }

        double pix = Math.PI * x;
        return 3.0 * Math.Sin(pix) * Math.Sin(pix / 3.0) / (pix * pix);
    }

    private static byte[] ResampleHorizontal(byte[] source, int width, int height, int newWidth)
    {
        (int Start, double[] Weights)[] coeffs = Coefficients(width, newWidth);
        var target = new byte[newWidth * height * 4];
        for (int y = 0; y < height; y++)
        {
            int row = y * width * 4;
            for (int x = 0; x < newWidth; x++)
            {
                (int start, double[] weights) = coeffs[x];
                int outIndex = ((y * newWidth) + x) * 4;
                for (int channel = 0; channel < 4; channel++)
                {
                    double total = 0;
                    for (int k = 0; k < weights.Length; k++)
                    {
                        total += source[row + ((start + k) * 4) + channel] * weights[k];
                    }

                    target[outIndex + channel] = ToByte(total);
                }
            }
        }

        return target;
    }

    private static byte[] ResampleVertical(byte[] source, int width, int height, int newHeight)
    {
        (int Start, double[] Weights)[] coeffs = Coefficients(height, newHeight);
        var target = new byte[width * newHeight * 4];
        for (int y = 0; y < newHeight; y++)
        {
            (int start, double[] weights) = coeffs[y];
            for (int x = 0; x < width; x++)
            {
                int outIndex = ((y * width) + x) * 4;
                for (int channel = 0; channel < 4; channel++)
                {
                    double total = 0;
                    for (int k = 0; k < weights.Length; k++)
                    {
                        total += source[(((start + k) * width) + x) * 4 + channel] * weights[k];
                    }

                    target[outIndex + channel] = ToByte(total);
                }
            }
        }

        return target;
    }

    private static byte ToByte(double value) =>
        (byte)Math.Clamp((int)Math.Round(value, MidpointRounding.AwayFromZero), 0, 255);

    /// <summary>First frame of an animated strip, resized to 16x16 with NN.</summary>
    public static TextureImage Normalize(SKBitmap source, int size)
    {
        SKBitmap frame = source;
        if (source.Height > size && source.Height % size == 0)
        {
            frame = Crop(source, 0, 0, source.Width, size);
        }

        if (frame.Width == size && frame.Height == size)
        {
            return ToTextureImage(frame);
        }

        SKBitmap resized = Resize(frame, size, size, SKFilterQuality.None);
        return ToTextureImage(resized);
    }

    /// <summary>Average colour with the Python 4x4 bilinear downsample and alpha &gt; 8 rule.</summary>
    public static (byte R, byte G, byte B) Average(TextureImage image)
    {
        using SKBitmap full = FromTextureImage(image);
        using SKBitmap small = Resize(full, 4, 4, SKFilterQuality.Medium);
        long r = 0, g = 0, b = 0, n = 0;
        long fallbackR = 0, fallbackG = 0, fallbackB = 0, fallbackN = 0;
        for (int y = 0; y < 4; y++)
        {
            for (int x = 0; x < 4; x++)
            {
                SKColor pixel = small.GetPixel(x, y);
                fallbackR += pixel.Red;
                fallbackG += pixel.Green;
                fallbackB += pixel.Blue;
                fallbackN++;
                if (pixel.Alpha > 8)
                {
                    r += pixel.Red;
                    g += pixel.Green;
                    b += pixel.Blue;
                    n++;
                }
            }
        }

        if (n == 0)
        {
            n = Math.Max(1, fallbackN);
            r = fallbackR;
            g = fallbackG;
            b = fallbackB;
        }

        return ((byte)(r / n), (byte)(g / n), (byte)(b / n));
    }

    public static bool SavePng(SKBitmap bitmap, string path)
    {
        try
        {
            string? folder = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(folder))
            {
                Directory.CreateDirectory(folder);
            }

            using SKImage image = SKImage.FromBitmap(bitmap);
            if (image is null)
            {
                return false;
            }

            using SKData data = image.Encode(SKEncodedImageFormat.Png, 100);
            using FileStream stream = File.Create(path);
            using var managed = data.AsStream();
            managed.CopyTo(stream);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
