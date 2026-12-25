using System.Globalization;

/// <summary>Recognizes the file types a page accepts from their leading bytes, never from the name or the browser's claim.</summary>
public static class PageFileType
{
    public const int HeaderLength = 12;
    public const string Accept = "image/jpeg,image/png,image/webp,image/gif,application/pdf";
    private const int MaxName = 200;

    public static string? Detect(ReadOnlySpan<byte> header)
    {
        if (header.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]))
        {
            return "image/jpeg";
        }

        if (header.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]))
        {
            return "image/png";
        }

        if (header.StartsWith("GIF87a"u8) || header.StartsWith("GIF89a"u8))
        {
            return "image/gif";
        }

        if (header.Length >= 12 && header.StartsWith("RIFF"u8) && header[8..].StartsWith("WEBP"u8))
        {
            return "image/webp";
        }

        return header.StartsWith("%PDF-"u8) ? "application/pdf" : null;
    }

    public static bool IsImage(string contentType) => contentType.StartsWith("image/", StringComparison.Ordinal);

    /// <summary>Cleans an uploaded name for display and download, and makes its extension match the detected type.</summary>
    public static string CleanName(string? name, string contentType)
    {
        name = (name ?? "").Replace('\\', '/');
        name = name[(name.LastIndexOf('/') + 1)..];
        // Format characters include the direction overrides that can disguise an extension.
        name = string.Concat(name.Where(c => !char.IsControl(c) && char.GetUnicodeCategory(c) != UnicodeCategory.Format)).Trim().Trim('.');
        string[] extensions = contentType switch
        {
            "image/jpeg" => [".jpg", ".jpeg"],
            "image/png" => [".png"],
            "image/gif" => [".gif"],
            "image/webp" => [".webp"],
            _ => [".pdf"]
        };
        var extension = extensions.FirstOrDefault(e => name.EndsWith(e, StringComparison.OrdinalIgnoreCase));
        var stem = extension is null ? name : name[..^extension.Length];
        extension = extension is null ? extensions[0] : name[^extension.Length..];
        if (stem.Length > MaxName - extension.Length)
        {
            stem = stem[..(MaxName - extension.Length)];
        }

        if (stem.Length > 0 && char.IsHighSurrogate(stem[^1]))
        {
            stem = stem[..^1];
        }

        return (stem.Length == 0 ? "file" : stem) + extension;
    }
}
