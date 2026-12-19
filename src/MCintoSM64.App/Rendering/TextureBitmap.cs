using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using MCintoSM64.Core.Render;

namespace MCintoSM64.App.Rendering;

/// <summary>Small RGBA bitmaps (16x16 block textures) for the lists and popups.</summary>
public static class TextureBitmap
{
    private static readonly Dictionary<TextureImage, Bitmap> Cache =
        new(ReferenceEqualityComparer.Instance);

    public static Bitmap From(TextureImage image)
    {
        if (Cache.TryGetValue(image, out Bitmap? cached))
        {
            return cached;
        }

        var bitmap = new WriteableBitmap(
            new PixelSize(image.Width, image.Height),
            new Vector(96, 96),
            PixelFormat.Rgba8888,
            AlphaFormat.Unpremul);
        using (ILockedFramebuffer frame = bitmap.Lock())
        {
            int rowBytes = image.Width * 4;
            if (frame.RowBytes == rowBytes)
            {
                Marshal.Copy(image.Rgba, 0, frame.Address, rowBytes * image.Height);
            }
            else
            {
                for (int y = 0; y < image.Height; y++)
                {
                    Marshal.Copy(image.Rgba, y * rowBytes, frame.Address + (y * frame.RowBytes), rowBytes);
                }
            }
        }

        Cache[image] = bitmap;
        return bitmap;
    }
}
