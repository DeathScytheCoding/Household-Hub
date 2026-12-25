public static class PageFileTypeChecks
{
    public static void Run()
    {
        Type([0xFF, 0xD8, 0xFF, 0xE0], "image/jpeg");
        Type([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0], "image/png");
        Type("GIF89a"u8, "image/gif");
        Type("RIFF\0\0\0\0WEBPVP8 "u8, "image/webp");
        Type("%PDF-1.7"u8, "application/pdf");
        Type("RIFF\0\0\0\0WAVE"u8, null);
        Type("<svg xmlns="u8, null);
        Type("<!doctype html>"u8, null);
        Type("PK\x03\x04"u8, null);
        Type([], null);

        Name("Manual.PDF", "application/pdf", "Manual.PDF");
        Name("photo.jpeg", "image/jpeg", "photo.jpeg");
        Name("page.html", "application/pdf", "page.html.pdf");
        Name("../../etc/pass\0wd.png", "image/png", "passwd.png");
        Name(@"C:\Users\me\filter.webp", "image/webp", "filter.webp");
        Name("a\u202Egnp.exe", "image/png", "agnp.exe.png");
        Name(null, "image/gif", "file.gif");
        Name(".png", "image/png", "png.png");
        if (PageFileType.CleanName(new string('x', 500) + ".pdf", "application/pdf") is not { Length: 200 } longName || !longName.EndsWith(".pdf", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Page file check failed: long names keep their extension.");
        }

        Console.WriteLine("PASS: page file types come from their contents and names are cleaned.");
    }

    private static void Type(ReadOnlySpan<byte> header, string? expected)
    {
        var actual = PageFileType.Detect(header);
        if (actual != expected)
        {
            throw new InvalidOperationException($"Page file check failed: expected type {expected ?? "none"} but got {actual ?? "none"}.");
        }
    }

    private static void Name(string? input, string type, string expected)
    {
        var actual = PageFileType.CleanName(input, type);
        if (actual != expected)
        {
            throw new InvalidOperationException($"Page file check failed: expected name {expected} but got {actual}.");
        }
    }
}
