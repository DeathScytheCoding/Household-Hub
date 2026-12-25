using System.Buffers.Binary;

/// <summary>
/// Copies an image without the details cameras and editors store beside the picture, such as where it was taken.
/// Only the parts needed to show the picture are kept, so unknown parts are dropped. The picture itself is not re-encoded.
/// </summary>
public static class ImageMetadata
{
    private const int ExifOrientation = 0x0112;
    private const int MaxExif = 64 * 1024;
    private static readonly HashSet<string> PngChunks = ["IHDR", "PLTE", "IDAT", "IEND", "tRNS", "cHRM", "gAMA", "iCCP", "sBIT", "sRGB", "cICP", "mDCV", "mDCv", "cLLI", "cLLi", "bKGD", "pHYs", "acTL", "fcTL", "fdAT"];
    private static readonly HashSet<string> WebpChunks = ["VP8 ", "VP8L", "VP8X", "ALPH", "ANIM", "ANMF", "ICCP"];

    /// <summary>Writes the cleaned image to a seekable stream. Returns false when the image is too damaged to follow.</summary>
    public static bool TryRemove(string contentType, Stream input, Stream output)
    {
        try
        {
            switch (contentType)
            {
                case "image/jpeg": Jpeg(input, output); break;
                case "image/png": Png(input, output); break;
                case "image/webp": Webp(input, output); break;
                case "image/gif": Gif(input, output); break;
                default: throw new ArgumentException("Not an image type that pages accept.", nameof(contentType));
            }
            return true;
        }
        catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException) { return false; }
    }

    private static void Jpeg(Stream input, Stream output)
    {
        Copy(input, output, 2);
        bool inScan = false, sawScan = false, sawOrientation = false;
        while (true)
        {
            var marker = NextJpegMarker(input, inScan ? output : null);
            // Browsers show a picture whose end is missing, so keep one that has at least started.
            if (marker < 0 && sawScan)
            {
                return;
            }

            if (marker is < 0 or 0xD8)
            {
                throw new InvalidDataException();
            }

            if (marker == 0xD9)
            {
                if (!sawScan)
                {
                    throw new InvalidDataException();
                }

                output.Write([0xFF, 0xD9]);
                // Phones can put more pictures or a video after the end, each with its own location.
                return;
            }
            inScan = false;
            if (marker == 0x01)
            {
                continue;
            }

            var size = Read(input, 2);
            var length = BinaryPrimitives.ReadUInt16BigEndian(size) - 2;
            if (length < 0)
            {
                throw new InvalidDataException();
            }

            var data = Read(input, length);
            if (marker == 0xE1 && !sawOrientation && data.AsSpan().StartsWith("Exif\0\0"u8) && Orientation(data) is > 1 and var orientation)
            {
                byte[] exif = [.. "Exif\0\0"u8, .. OrientationOnly(orientation)];
                output.Write([0xFF, 0xE1, 0, (byte)(exif.Length + 2)]);
                output.Write(exif);
                sawOrientation = true;
            }
            var keep = marker is (>= 0xC0 and <= 0xCF) or (>= 0xDA and <= 0xDD)
                || (marker == 0xE0 && data.AsSpan().StartsWith("JFIF\0"u8))
                || (marker == 0xE2 && data.AsSpan().StartsWith("ICC_PROFILE\0"u8))
                || (marker == 0xEE && data.AsSpan().StartsWith("Adobe"u8));
            if (!keep)
            {
                continue;
            }

            output.Write([0xFF, (byte)marker]);
            output.Write(size);
            output.Write(data);
            if (marker == 0xDA)
            {
                inScan = sawScan = true;
            }
        }
    }

    /// <summary>Finds the next marker, copying the compressed picture data before it. Returns -1 at the end of the file.</summary>
    private static int NextJpegMarker(Stream input, Stream? scan)
    {
        while (true)
        {
            var value = input.ReadByte();
            if (value < 0)
            {
                return -1;
            }

            if (value != 0xFF) { scan?.WriteByte((byte)value); continue; }
            do
            {
                value = input.ReadByte();
            }
            while (value == 0xFF);
            if (value < 0)
            {
                return -1;
            }
            // An escaped 0xFF or a restart marker belongs to the picture data.
            if (value is not (0x00 or (>= 0xD0 and <= 0xD7)))
            {
                return value;
            }

            scan?.Write([0xFF, (byte)value]);
        }
    }

    private static void Png(Stream input, Stream output)
    {
        Copy(input, output, 8);
        var sawOrientation = false;
        while (true)
        {
            var header = Read(input, 8);
            var length = BinaryPrimitives.ReadUInt32BigEndian(header);
            var type = Name(header.AsSpan(4));
            if (PngChunks.Contains(type))
            {
                output.Write(header);
                Copy(input, output, length + 4L);
                if (type == "IEND")
                {
                    return;
                }
            }
            else if (type == "eXIf" && !sawOrientation)
            {
                var orientation = ReadExif(input, length, 4);
                if (orientation == 1)
                {
                    continue;
                }

                byte[] chunk = [.. "eXIf"u8, .. OrientationOnly(orientation)];
                var number = new byte[4];
                BinaryPrimitives.WriteInt32BigEndian(number, chunk.Length - 4);
                output.Write(number);
                output.Write(chunk);
                BinaryPrimitives.WriteUInt32BigEndian(number, Crc32(chunk));
                output.Write(number);
                sawOrientation = true;
            }
            else
            {
                Skip(input, length + 4L);
            }
        }
    }

    private static void Webp(Stream input, Stream output)
    {
        var header = Read(input, 12);
        var end = Math.Min(input.Length, 8L + BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(4)));
        var start = output.Position;
        output.Write(header);
        long flagsAt = -1; byte flags = 0; var orientation = 1; var sawPicture = false;
        while (end - input.Position >= 8)
        {
            var chunk = Read(input, 8);
            var type = Name(chunk);
            var length = (long)BinaryPrimitives.ReadUInt32LittleEndian(chunk.AsSpan(4));
            // Chunks are padded to an even length, but some writers leave the last padding out.
            var padding = length % 2 == 1 && input.Position + length < input.Length ? 1 : 0;
            if (type == "EXIF" && orientation == 1)
            {
                orientation = ReadExif(input, length, padding);
            }
            else if (!WebpChunks.Contains(type))
            {
                Skip(input, length + padding);
            }
            else
            {
                output.Write(chunk);
                if (type == "VP8X" && flagsAt < 0)
                {
                    flagsAt = output.Position;
                    flags = Read(input, 1)[0];
                    output.WriteByte(flags);
                    Copy(input, output, length - 1);
                }
                else
                {
                    Copy(input, output, length);
                }

                if (length % 2 == 1)
                {
                    output.WriteByte(0);
                }

                Skip(input, padding);
                sawPicture |= type is "VP8 " or "VP8L" or "ANMF";
            }
        }
        if (!sawPicture)
        {
            throw new InvalidDataException();
        }
        // Only the extended format can hold an orientation.
        if (flagsAt < 0)
        {
            orientation = 1;
        }

        if (orientation > 1)
        {
            var exif = OrientationOnly(orientation);
            output.Write([.. "EXIF"u8, (byte)exif.Length, 0, 0, 0]);
            output.Write(exif);
        }
        var finish = output.Position;
        var size = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(size, (uint)(finish - start - 8));
        output.Position = start + 4;
        output.Write(size);
        if (flagsAt >= 0)
        {
            // The flags say whether EXIF (0x08) and XMP (0x04) details follow.
            output.Position = flagsAt;
            output.WriteByte((byte)((flags & ~0x0C) | (orientation > 1 ? 0x08 : 0)));
        }
        output.Position = finish;
    }

    private static void Gif(Stream input, Stream output)
    {
        Copy(input, output, 6);
        var screen = Read(input, 7);
        output.Write(screen);
        Copy(input, output, GifColors(screen[4]));
        var sawPicture = false;
        while (true)
        {
            var block = input.ReadByte();
            if (block == 0x2C)
            {
                output.WriteByte(0x2C);
                var frame = Read(input, 9);
                output.Write(frame);
                // The color table is followed by one byte that sets the code size.
                Copy(input, output, GifColors(frame[8]) + 1);
                GifBlocks(input, output);
                sawPicture = true;
            }
            else if (block == 0x21)
            {
                var label = Read(input, 1)[0];
                if (label == 0xF9) { output.Write([0x21, label]); GifBlocks(input, output); }
                else if (label == 0xFF)
                {
                    var length = Read(input, 1);
                    var application = Read(input, length[0]);
                    // These two hold the repeat count of an animation.
                    var keep = application.AsSpan().SequenceEqual("NETSCAPE2.0"u8) || application.AsSpan().SequenceEqual("ANIMEXTS1.0"u8);
                    if (keep) { output.Write([0x21, label, length[0]]); output.Write(application); }
                    GifBlocks(input, keep ? output : null);
                }
                else
                {
                    GifBlocks(input, null);
                }
            }
            else
            {
                // Browsers stop at the end mark, at the end of the file, or at anything unknown.
                if (!sawPicture)
                {
                    throw new InvalidDataException();
                }

                output.WriteByte(0x3B);
                return;
            }
        }
    }

    private static int GifColors(byte flags) => (flags & 0x80) == 0 ? 0 : 3 << ((flags & 0x07) + 1);

    private static void GifBlocks(Stream input, Stream? output)
    {
        while (true)
        {
            var length = Read(input, 1);
            output?.Write(length);
            if (length[0] == 0)
            {
                return;
            }

            if (output is null)
            {
                Skip(input, length[0]);
            }
            else
            {
                Copy(input, output, length[0]);
            }
        }
    }

    /// <summary>Reads the orientation from an EXIF part and moves past the part and the bytes that follow it.</summary>
    private static int ReadExif(Stream input, long length, int trailing)
    {
        var data = Read(input, (int)Math.Min(length, MaxExif));
        Skip(input, length - data.Length + trailing);
        return Orientation(data);
    }

    /// <summary>Returns 1 (upright) to 8, or 1 when the orientation is missing or unreadable.</summary>
    private static int Orientation(ReadOnlySpan<byte> exif)
    {
        if (exif.StartsWith("Exif\0\0"u8))
        {
            exif = exif[6..];
        }

        if (exif.Length < 8)
        {
            return 1;
        }

        var little = exif.StartsWith("II*\0"u8);
        if (!little && !exif.StartsWith("MM\0*"u8))
        {
            return 1;
        }

        var directory = Number32(exif[4..], little);
        if (directory > exif.Length - 2)
        {
            return 1;
        }

        var entries = exif[(int)directory..];
        var count = Number16(entries, little);
        entries = entries[2..];
        for (var i = 0; i < count && entries.Length >= 12; i++, entries = entries[12..])
        {
            if (Number16(entries, little) != ExifOrientation)
            {
                continue;
            }

            var value = Number16(entries[8..], little);
            return Number16(entries[2..], little) == 3 && value is >= 1 and <= 8 ? value : 1;
        }
        return 1;
    }

    private static ushort Number16(ReadOnlySpan<byte> data, bool little) => little ? BinaryPrimitives.ReadUInt16LittleEndian(data) : BinaryPrimitives.ReadUInt16BigEndian(data);
    private static uint Number32(ReadOnlySpan<byte> data, bool little) => little ? BinaryPrimitives.ReadUInt32LittleEndian(data) : BinaryPrimitives.ReadUInt32BigEndian(data);

    /// <summary>An EXIF block whose only entry is the orientation.</summary>
    private static byte[] OrientationOnly(int orientation) =>
        [.. "MM\0*"u8, 0, 0, 0, 8, 0, 1, ExifOrientation >> 8, ExifOrientation & 0xFF, 0, 3, 0, 0, 0, 1, 0, (byte)orientation, 0, 0, 0, 0, 0, 0];

    private static uint Crc32(ReadOnlySpan<byte> data)
    {
        var crc = uint.MaxValue;
        foreach (var value in data)
        {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc & 1) == 0 ? crc >> 1 : (crc >> 1) ^ 0xEDB88320;
            }
        }
        return ~crc;
    }

    private static string Name(ReadOnlySpan<byte> type) => System.Text.Encoding.Latin1.GetString(type[..4]);

    private static byte[] Read(Stream input, int length)
    {
        var data = new byte[length];
        input.ReadExactly(data);
        return data;
    }

    private static void Copy(Stream input, Stream output, long length)
    {
        if (length < 0)
        {
            throw new InvalidDataException();
        }

        var buffer = new byte[(int)Math.Min(length, 81920)];
        for (; length > 0; length -= buffer.Length)
        {
            if (length < buffer.Length)
            {
                buffer = new byte[(int)length];
            }

            input.ReadExactly(buffer);
            output.Write(buffer);
        }
    }

    private static void Skip(Stream input, long length)
    {
        if (length > input.Length - input.Position)
        {
            throw new EndOfStreamException();
        }

        input.Seek(length, SeekOrigin.Current);
    }
}
