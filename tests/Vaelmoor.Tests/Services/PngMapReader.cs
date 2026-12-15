using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

using Microsoft.Xna.Framework;

namespace Vaelmoor.Tests.Services;

/// <summary>
/// Minimal PNG reader for the color-coded zone maps (T6.2). It decodes non-interlaced 8-bit RGB/RGBA files without a
/// graphics device, so the data-integrity tests can feed the real shipped pixels to
/// <see cref="Vaelmoor.Services.ZoneLoaderService.ParseLayout(ReadOnlySpan{Color}, int, int, int)"/>.
/// </summary>
internal static class PngMapReader
{
    private static readonly byte[] _signature = { 137, 80, 78, 71, 13, 10, 26, 10 };

    /// <summary>Reads every pixel of a PNG into row-major <see cref="Color"/> values.</summary>
    public static Color[] Read(string path, out int width, out int height)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        byte[] file = File.ReadAllBytes(path);

        if (file.Length < _signature.Length || !file.AsSpan(0, _signature.Length).SequenceEqual(_signature))
        {
            throw new InvalidDataException($"'{path}' is not a PNG file.");
        }

        width = 0;
        height = 0;
        int bitDepth = 0;
        int colorType = 0;
        int interlace = 0;
        using MemoryStream compressed = new();

        int offset = _signature.Length;

        while (offset + 12 <= file.Length)
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(offset, 4));

            if (length < 0 || offset + 12 + length > file.Length)
            {
                throw new InvalidDataException($"'{path}' has a truncated PNG chunk.");
            }

            string type = Encoding.ASCII.GetString(file, offset + 4, 4);
            ReadOnlySpan<byte> data = file.AsSpan(offset + 8, length);

            if (type == "IHDR")
            {
                if (length < 13)
                {
                    throw new InvalidDataException($"'{path}' has a truncated IHDR chunk.");
                }

                width = BinaryPrimitives.ReadInt32BigEndian(data[..4]);
                height = BinaryPrimitives.ReadInt32BigEndian(data.Slice(4, 4));
                bitDepth = data[8];
                colorType = data[9];
                interlace = data[12];
            }
            else if (type == "IDAT")
            {
                compressed.Write(data);
            }
            else if (type == "IEND")
            {
                break;
            }

            offset += 12 + length;
        }

        if (width <= 0 || height <= 0)
        {
            throw new InvalidDataException($"'{path}' has no usable PNG header.");
        }

        if (bitDepth != 8 || (colorType != 2 && colorType != 6) || interlace != 0)
        {
            throw new NotSupportedException(
                $"'{path}' uses PNG bit depth {bitDepth}, color type {colorType} and interlace {interlace}; " +
                "only non-interlaced 8-bit RGB/RGBA maps are supported.");
        }

        int bytesPerPixel = colorType == 6 ? 4 : 3;
        int stride = width * bytesPerPixel;
        byte[] raw = new byte[height * (stride + 1)];

        compressed.Position = 0;

        using (ZLibStream zlib = new(compressed, CompressionMode.Decompress))
        {
            int read = 0;

            while (read < raw.Length)
            {
                int count = zlib.Read(raw, read, raw.Length - read);

                if (count == 0)
                {
                    break;
                }

                read += count;
            }

            if (read != raw.Length)
            {
                throw new InvalidDataException($"'{path}' has incomplete image data.");
            }
        }

        Color[] pixels = new Color[width * height];
        byte[] previous = new byte[stride];
        byte[] current = new byte[stride];
        int rawOffset = 0;

        for (int y = 0; y < height; y++)
        {
            byte filter = raw[rawOffset++];
            Array.Copy(raw, rawOffset, current, 0, stride);
            rawOffset += stride;
            Unfilter(filter, current, previous, bytesPerPixel);

            for (int x = 0; x < width; x++)
            {
                int index = x * bytesPerPixel;
                byte alpha = bytesPerPixel == 4 ? current[index + 3] : (byte)255;
                pixels[(y * width) + x] = new Color(
                    current[index],
                    current[index + 1],
                    current[index + 2],
                    alpha);
            }

            byte[] swap = previous;
            previous = current;
            current = swap;
        }

        return pixels;
    }

    private static void Unfilter(byte filter, byte[] current, byte[] previous, int bytesPerPixel)
    {
        switch (filter)
        {
            case 0:
                return;

            case 1:
                for (int i = bytesPerPixel; i < current.Length; i++)
                {
                    current[i] = (byte)(current[i] + current[i - bytesPerPixel]);
                }

                return;

            case 2:
                for (int i = 0; i < current.Length; i++)
                {
                    current[i] = (byte)(current[i] + previous[i]);
                }

                return;

            case 3:
                for (int i = 0; i < current.Length; i++)
                {
                    int left = i >= bytesPerPixel ? current[i - bytesPerPixel] : 0;
                    current[i] = (byte)(current[i] + ((left + previous[i]) >> 1));
                }

                return;

            case 4:
                for (int i = 0; i < current.Length; i++)
                {
                    int left = i >= bytesPerPixel ? current[i - bytesPerPixel] : 0;
                    int upperLeft = i >= bytesPerPixel ? previous[i - bytesPerPixel] : 0;
                    current[i] = (byte)(current[i] + Paeth(left, previous[i], upperLeft));
                }

                return;

            default:
                throw new InvalidDataException($"Unsupported PNG filter type {filter}.");
        }
    }

    private static int Paeth(int left, int up, int upperLeft)
    {
        int estimate = left + up - upperLeft;
        int distanceLeft = Math.Abs(estimate - left);
        int distanceUp = Math.Abs(estimate - up);
        int distanceUpperLeft = Math.Abs(estimate - upperLeft);

        if (distanceLeft <= distanceUp && distanceLeft <= distanceUpperLeft)
        {
            return left;
        }

        return distanceUp <= distanceUpperLeft ? up : upperLeft;
    }
}
