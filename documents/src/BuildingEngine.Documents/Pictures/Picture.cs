using StbImageSharp;

namespace BuildingEngine.Documents.Pictures;

/// <summary>A picture's pixels, three bytes each (red, green, blue), row by row from the top.</summary>
public sealed record Picture(int Width, int Height, byte[] Rgb)
{
    /// <summary>Larger pictures are made smaller: walls are still many pixels thick, and the tracing stays quick.</summary>
    public const int MaxSide = 1800;

    private const long MaxPixels = 60_000_000;

    /// <summary>True for the first bytes of a JPEG or PNG file.</summary>
    public static bool IsPicture(ReadOnlySpan<byte> header) =>
        header.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]) || header.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47]);

    /// <summary>Reads a JPEG or PNG. Throws <see cref="PictureRejectedException"/> when it cannot be read or is too large.</summary>
    public static Picture Read(Stream file)
    {
        ArgumentNullException.ThrowIfNull(file);
        ImageResult image;
        try
        {
            // The decoder waits for ever for the end of a JPEG that was cut short.
            file = Whole(file);
            if (ImageInfo.FromStream(file) is not { } info || (long)info.Width * info.Height > MaxPixels)
            {
                throw new PictureRejectedException("The picture is too large or could not be read.");
            }

            file.Position = 0;
            image = ImageResult.FromStream(file, ColorComponents.RedGreenBlueAlpha);
        }
        catch (Exception e) when (e is not (PictureRejectedException or OutOfMemoryException))
        {
            throw new PictureRejectedException("The picture could not be read.", e);
        }

        return Shrink(OnWhite(image));
    }

    /// <summary>The file, a JPEG with end markers after it.</summary>
    private static MemoryStream Whole(Stream file)
    {
        var whole = new MemoryStream();
        file.CopyTo(whole);
        if (whole.TryGetBuffer(out var bytes) && bytes.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8]))
        {
            for (var i = 0; i < 70_000; i++)
            {
                whole.Write([0xFF, 0xD9]);
            }
        }

        whole.Position = 0;
        return whole;
    }

    /// <summary>Transparent parts are paper.</summary>
    private static Picture OnWhite(ImageResult image)
    {
        var rgb = new byte[image.Width * image.Height * 3];
        for (int i = 0, o = 0; o < rgb.Length; i += 4)
        {
            var alpha = image.Data[i + 3];
            for (var c = 0; c < 3; c++)
            {
                rgb[o++] = (byte)(((image.Data[i + c] * alpha) + (255 * (255 - alpha))) / 255);
            }
        }

        return new Picture(image.Width, image.Height, rgb);
    }

    /// <summary>Each new pixel is the average of the ones it covers.</summary>
    private static Picture Shrink(Picture p)
    {
        var by = Math.Max(p.Width, p.Height) / (double)MaxSide;
        if (by <= 1)
        {
            return p;
        }

        int width = (int)(p.Width / by), height = (int)(p.Height / by);
        var rgb = new byte[width * height * 3];
        for (var y = 0; y < height; y++)
        {
            int y0 = (int)(y * by), y1 = Math.Min(p.Height, Math.Max(y0 + 1, (int)((y + 1) * by)));
            for (var x = 0; x < width; x++)
            {
                int x0 = (int)(x * by), x1 = Math.Min(p.Width, Math.Max(x0 + 1, (int)((x + 1) * by)));
                for (var c = 0; c < 3; c++)
                {
                    var sum = 0;
                    for (var v = y0; v < y1; v++)
                    {
                        for (var u = x0; u < x1; u++)
                        {
                            sum += p.Rgb[(((v * p.Width) + u) * 3) + c];
                        }
                    }

                    rgb[(((y * width) + x) * 3) + c] = (byte)(sum / ((y1 - y0) * (x1 - x0)));
                }
            }
        }

        return new Picture(width, height, rgb);
    }
}

/// <summary>The picture cannot be read as a plan; the message says why, for the person who uploaded it.</summary>
public sealed class PictureRejectedException(string message, Exception? inner = null) : Exception(message, inner);
