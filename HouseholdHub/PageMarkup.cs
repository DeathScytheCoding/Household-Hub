using System.Net;
using System.Text;

/// <summary>
/// Renders the small Markdown subset used by knowledge pages. All page text is HTML-encoded and only the tags
/// written here are emitted, so a page cannot add its own HTML, scripts, or link schemes. Images can only be files that belong to the page.
/// </summary>
public static class PageMarkup
{
    /// <param name="source"></param>
    /// <param name="imageUrl">Returns the address of an image on this page, or null when the page has no such image.</param>
    public static string ToHtml(string source, Func<Guid, string?>? imageUrl = null)
    {
        var lines = source.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var html = new StringBuilder();
        var i = 0;
        while (i < lines.Length)
        {
            var line = lines[i].Trim();
            if (line.Length == 0) { i++; continue; }
            if (line.StartsWith("```", StringComparison.Ordinal))
            {
                var code = new List<string>();
                for (i++; i < lines.Length && !lines[i].Trim().StartsWith("```", StringComparison.Ordinal); i++)
                {
                    code.Add(lines[i]);
                }

                i++;
                html.Append("<pre><code>").Append(E(string.Join('\n', code))).Append("</code></pre>");
                continue;
            }
            var level = HeadingLevel(line);
            if (level > 0)
            {
                // The page title is the h1, so page headings start at h2.
                html.Append($"<h{level + 1}>").Append(Inline(line[(level + 1)..].Trim(), imageUrl)).Append($"</h{level + 1}>");
                i++;
                continue;
            }
            if (line is "---" or "***") { html.Append("<hr>"); i++; continue; }
            if (line[0] == '>')
            {
                var quoted = new List<string>();
                for (; i < lines.Length && lines[i].TrimStart().StartsWith('>'); i++)
                {
                    quoted.Add(lines[i].Trim()[1..].Trim());
                }

                html.Append("<blockquote><p>").Append(string.Join("<br>", quoted.Select(q => Inline(q, imageUrl)))).Append("</p></blockquote>");
                continue;
            }
            if (TryListItem(line, out var ordered, out var number, out _))
            {
                html.Append(ordered ? number == 1 ? "<ol>" : $"<ol start='{number}'>" : "<ul>");
                while (i < lines.Length)
                {
                    // One blank line between items keeps them in the same list.
                    var next = lines[i].Trim().Length == 0 && i + 1 < lines.Length ? i + 1 : i;
                    if (!TryListItem(lines[next].Trim(), out var sameKind, out _, out var text) || sameKind != ordered)
                    {
                        break;
                    }

                    html.Append("<li>").Append(Inline(text, imageUrl)).Append("</li>");
                    i = next + 1;
                }
                html.Append(ordered ? "</ol>" : "</ul>");
                continue;
            }
            var paragraph = new List<string>();
            for (; i < lines.Length && !StartsBlock(lines[i].Trim()); i++)
            {
                paragraph.Add(lines[i].Trim());
            }

            html.Append("<p>").Append(string.Join("<br>", paragraph.Select(p => Inline(p, imageUrl)))).Append("</p>");
        }
        return html.ToString();
    }

    private static bool StartsBlock(string line) => line.Length == 0 || line[0] == '>' || line is "---" or "***" ||
        line.StartsWith("```", StringComparison.Ordinal) || HeadingLevel(line) > 0 || TryListItem(line, out _, out _, out _);

    private static int HeadingLevel(string line)
    {
        var level = 0;
        while (level < line.Length && line[level] == '#')
        {
            level++;
        }

        return level is >= 1 and <= 3 && level < line.Length && line[level] == ' ' ? level : 0;
    }

    private static bool TryListItem(string line, out bool ordered, out int number, out string text)
    {
        ordered = false; number = 0; text = "";
        if (line.Length > 2 && line[0] is '-' or '*' && line[1] == ' ') { text = line[2..].Trim(); return true; }
        var digits = 0;
        while (digits < line.Length && digits < 4 && char.IsAsciiDigit(line[digits]))
        {
            digits++;
        }

        if (digits == 0 || line.Length < digits + 3 || line[digits] is not ('.' or ')') || line[digits + 1] != ' ')
        {
            return false;
        }

        ordered = true; number = int.Parse(line[..digits], System.Globalization.CultureInfo.InvariantCulture); text = line[(digits + 2)..].Trim();
        return true;
    }

    private static string Inline(string text, Func<Guid, string?>? imageUrl, bool links = true)
    {
        var html = new StringBuilder();
        var plain = 0;
        var i = 0;
        // Append unformatted text up to the marker, then the formatted piece, and continue after it.
        void Emit(string piece, int next) { html.Append(E(text[plain..i])).Append(piece); i = plain = next; }
        while (i < text.Length)
        {
            if (text[i] == '`' && Close("`", i + 1, out var end))
            {
                Emit($"<code>{E(text[(i + 1)..end])}</code>", end + 1);
            }
            else if (At("**", i) && Close("**", i + 2, out end))
            {
                Emit($"<strong>{Inline(text[(i + 2)..end], imageUrl, links)}</strong>", end + 2);
            }
            else if (text[i] == '*' && !At("**", i) && i + 1 < text.Length && text[i + 1] != ' ' && Close("*", i + 1, out end))
            {
                Emit($"<em>{Inline(text[(i + 1)..end], imageUrl, links)}</em>", end + 1);
            }
            else if (At("![", i) && Close("](", i + 2, out var altEnd) && CloseUrl(altEnd + 2, out end) && At("file:", altEnd + 2) && Guid.TryParseExact(text[(altEnd + 7)..end], "D", out var file))
            {
                Emit(imageUrl?.Invoke(file) is { } url ? $"<img src='{E(url)}' alt='{E(text[(i + 2)..altEnd])}' loading='lazy'>" : $"<em>Image not available: {E(text[(i + 2)..altEnd])}</em>", end + 1);
            }
            else if (links && text[i] == '[' && Close("](", i + 1, out var middle) && CloseUrl(middle + 2, out end) && SafeUrl(text[(middle + 2)..end], out var href))
            {
                Emit($"<a href='{E(href)}' target='_blank' rel='noopener noreferrer'>{Inline(text[(i + 1)..middle], imageUrl, links: false)}</a>", end + 1);
            }
            else if (links && text[i] == 'h' && (At("https://", i) || At("http://", i)) && (i == 0 || !char.IsLetterOrDigit(text[i - 1])))
            {
                end = i;
                while (end < text.Length && !char.IsWhiteSpace(text[end]) && text[end] is not ('<' or '>' or '"' or '*' or '`'))
                {
                    end++;
                }

                while (end > i && text[end - 1] is '.' or ',' or ';' or ':' or '!' or '?' or ')' or '\'')
                {
                    end--;
                }

                if (SafeUrl(text[i..end], out href))
                {
                    Emit($"<a href='{E(href)}' target='_blank' rel='noopener noreferrer'>{E(text[i..end])}</a>", end);
                }
                else
                {
                    i++;
                }
            }
            else
            {
                i++;
            }
        }
        return html.Append(E(text[plain..])).ToString();

        bool At(string marker, int index) => string.CompareOrdinal(text, index, marker, 0, marker.Length) == 0;
        bool Close(string marker, int from, out int index) => (index = from < text.Length ? text.IndexOf(marker, from, StringComparison.Ordinal) : -1) > from;
        // Allow balanced parentheses inside an address, as in a Wikipedia link.
        bool CloseUrl(int from, out int index)
        {
            var depth = 0;
            for (index = from; index < text.Length && !char.IsWhiteSpace(text[index]); index++)
            {
                if (text[index] == '(')
                {
                    depth++;
                }
                else if (text[index] == ')' && depth-- == 0)
                {
                    return index > from;
                }
            }
            return false;
        }
    }

    private static bool SafeUrl(string value, out string href)
    {
        href = value;
        return Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
            (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeMailto);
    }

    private static string E(string value) => WebUtility.HtmlEncode(value);
}
