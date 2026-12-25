using System.Buffers.Binary;
using System.Text;

public static class ImageMetadataChecks
{
    private static readonly byte[] Secret = "GPS 39.7684N 86.1581W"u8.ToArray();
    // Orientation 6 means the picture must be turned a quarter turn to be upright.
    private static readonly byte[] Upright = Tiff(6);

    public static void Run()
    {
        byte[] exif = [.. "Exif\0\0"u8, .. Tiff(6, little: true), .. Secret];
        byte[] picture = [.. Segment(0xDB, [1, 2, 3]), .. Segment(0xC2, [4, 5]), .. Segment(0xDA, [6]), 0x11, 0xFF, 0x00, 0xFF, 0xD0, 0x22];
        byte[] secondScan = [.. Segment(0xC4, [7]), .. Segment(0xDA, [8]), 0x33, 0xFF, 0xD9];
        byte[] jfif = Segment(0xE0, [.. "JFIF\0"u8, 1, 2]), color = Segment(0xE2, [.. "ICC_PROFILE\0"u8, 1, 1, 9]), adobe = Segment(0xEE, [.. "Adobe"u8, 1]);
        Check("image/jpeg", "JPEG",
            [0xFF, 0xD8, .. jfif, .. Segment(0xE1, exif), .. Segment(0xE1, [.. "http://ns.adobe.com/xap/1.0/\0"u8, .. Secret]), .. color, .. Segment(0xE2, [.. "MPF\0"u8, .. Secret]), .. Segment(0xED, Secret), .. adobe, .. Segment(0xFE, Secret), .. picture, .. Segment(0xE1, exif), .. secondScan, 0xFF, 0xD8, .. Segment(0xE1, exif)],
            [0xFF, 0xD8, .. jfif, .. Segment(0xE1, [.. "Exif\0\0"u8, .. Upright]), .. color, .. adobe, .. picture, .. secondScan]);
        Check("image/jpeg", "cut-off JPEG", [0xFF, 0xD8, .. Segment(0xFE, Secret), .. picture], [0xFF, 0xD8, .. picture]);
        Check("image/jpeg", "upright JPEG", [0xFF, 0xD8, .. Segment(0xE1, [.. "Exif\0\0"u8, .. Tiff(1), .. Secret]), .. picture, .. secondScan], [0xFF, 0xD8, .. picture, .. secondScan]);

        byte[] signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        byte[] head = PngChunk("IHDR", new byte[13]), profile = PngChunk("iCCP", [1, 2]), body = PngChunk("IDAT", [3, 4, 5]), end = PngChunk("IEND", []);
        Check("image/png", "PNG",
            [.. signature, .. head, .. profile, .. PngChunk("tEXt", Secret), .. PngChunk("eXIf", [.. Tiff(6, little: true), .. Secret]), .. body, .. PngChunk("iTXt", Secret), .. end, .. Secret],
            [.. signature, .. head, .. profile, .. PngChunk("eXIf", Upright), .. body, .. end]);

        byte[] lossy = RiffChunk("VP8 ", [1, 2, 3]), icc = RiffChunk("ICCP", [4, 5]);
        Check("image/webp", "WebP",
            [.. Riff([.. RiffChunk("VP8X", [0x2C, 0, 0, 0, 9, 9, 9, 9, 9, 9]), .. icc, .. lossy, .. RiffChunk("EXIF", [.. Tiff(6, little: true), .. Secret]), .. RiffChunk("XMP ", Secret)]), .. Secret],
            Riff([.. RiffChunk("VP8X", [0x28, 0, 0, 0, 9, 9, 9, 9, 9, 9]), .. icc, .. lossy, .. RiffChunk("EXIF", Upright)]));
        Check("image/webp", "simple WebP", Riff(lossy), Riff(lossy));

        byte[] screen = [.. "GIF89a"u8, 1, 0, 1, 0, 0x80, 0, 0, 1, 2, 3, 4, 5, 6];
        byte[] loop = [0x21, 0xFF, 11, .. "NETSCAPE2.0"u8, 3, 1, 0, 0, 0], timing = [0x21, 0xF9, 4, 0, 1, 0, 0, 0], frame = [0x2C, 0, 0, 0, 0, 1, 0, 1, 0, 0, 2, 2, 0x44, 0x01, 0];
        byte[] note = [(byte)Secret.Length, .. Secret, 0];
        Check("image/gif", "GIF",
            [.. screen, .. loop, 0x21, 0xFE, .. note, 0x21, 0xFF, 11, .. "XMP DataXMP"u8, .. note, .. timing, .. frame, 0x3B, .. Secret],
            [.. screen, .. loop, .. timing, .. frame, 0x3B]);

        Damaged("image/jpeg", [0xFF, 0xD8, 0xFF, 0xE1, 0xFF, 0xFF, .. Secret]);
        Damaged("image/jpeg", [0xFF, 0xD8, 0xFF, 0xE0, 0, 1]);
        Damaged("image/png", [.. signature, .. head]);
        Damaged("image/png", [.. signature, 0xFF, 0xFF, 0xFF, 0xFF, .. "tEXt"u8]);
        Damaged("image/webp", Riff(RiffChunk("EXIF", Secret)));
        Damaged("image/gif", [.. "GIF89a"u8, 1]);
        Console.WriteLine("PASS: uploaded images lose their location details and keep their orientation and picture data.");
    }

    private static void Check(string type, string name, byte[] input, byte[] expected)
    {
        using var output = new MemoryStream();
        if (!ImageMetadata.TryRemove(type, new MemoryStream(input), output))
        {
            throw new InvalidOperationException($"Image details check failed: {name} was refused.");
        }

        if (!output.ToArray().AsSpan().SequenceEqual(expected))
        {
            throw new InvalidOperationException($"Image details check failed: {name} expected {Convert.ToHexString(expected)} but got {Convert.ToHexString(output.ToArray())}.");
        }
    }

    private static void Damaged(string type, byte[] input)
    {
        if (ImageMetadata.TryRemove(type, new MemoryStream(input), new MemoryStream()))
        {
            throw new InvalidOperationException($"Image details check failed: a damaged {type} was accepted.");
        }
    }

    private static byte[] Tiff(byte orientation, bool little = false) => little
        ? [.. "II*\0"u8, 8, 0, 0, 0, 1, 0, 0x12, 1, 3, 0, 1, 0, 0, 0, orientation, 0, 0, 0, 0, 0, 0, 0]
        : [.. "MM\0*"u8, 0, 0, 0, 8, 0, 1, 1, 0x12, 0, 3, 0, 0, 0, 1, 0, orientation, 0, 0, 0, 0, 0, 0];

    private static byte[] Segment(byte marker, byte[] data) => [0xFF, marker, 0, (byte)(data.Length + 2), .. data];

    private static byte[] PngChunk(string type, byte[] data)
    {
        byte[] named = [.. Encoding.ASCII.GetBytes(type), .. data];
        var crc = uint.MaxValue;
        foreach (var value in named)
        {
            crc ^= value; for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc >> 1) ^ (0xEDB88320 & (0 - (crc & 1)));
            }
        }
        var check = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(check, ~crc);
        return [0, 0, 0, (byte)data.Length, .. named, .. check];
    }

    private static byte[] RiffChunk(string type, byte[] data) => [.. Encoding.ASCII.GetBytes(type), (byte)data.Length, 0, 0, 0, .. data, .. new byte[data.Length % 2]];
    private static byte[] Riff(byte[] chunks) => [.. "RIFF"u8, (byte)(chunks.Length + 4), 0, 0, 0, .. "WEBP"u8, .. chunks];
}
