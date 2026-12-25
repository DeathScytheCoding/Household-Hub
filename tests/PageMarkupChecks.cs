public static class PageMarkupChecks
{
    public static void Run()
    {
        Same("# Filter\n\nTurn it *off*, then **wait**.\nCheck `A-1`.", "<h2>Filter</h2><p>Turn it <em>off</em>, then <strong>wait</strong>.<br>Check <code>A-1</code>.</p>", "headings, paragraphs, and emphasis");
        Same("- one\n- two\n\n3. three\n4. four", "<ul><li>one</li><li>two</li></ul><ol start='3'><li>three</li><li>four</li></ol>", "bulleted and numbered lists");
        Same("> one\n> two\n\n---\n```\n<b>**raw**</b>\n```", "<blockquote><p>one<br>two</p></blockquote><hr><pre><code>&lt;b&gt;**raw**&lt;/b&gt;</code></pre>", "quotes, rules, and code blocks");
        Same("[Manual](https://example.test/a_(b))", "<p><a href='https://example.test/a_(b)' target='_blank' rel='noopener noreferrer'>Manual</a></p>", "web links");
        Same("See https://example.test/x.", "<p>See <a href='https://example.test/x' target='_blank' rel='noopener noreferrer'>https://example.test/x</a>.</p>", "bare web addresses");
        Same("2 * 3 * 4 and **open", "<p>2 * 3 * 4 and **open</p>", "unmatched marks stay as text");
        Same("```\nunclosed", "<pre><code>unclosed</code></pre>", "unclosed code block");

        Same("<script>alert(1)</script>", "<p>&lt;script&gt;alert(1)&lt;/script&gt;</p>", "HTML is encoded");
        foreach (var address in new[] { "javascript:alert(1)", "JaVaScRiPt:alert(1)", "data:text/html,x", "/admin/accounts", "//example.test" })
        {
            Require(!PageMarkup.ToHtml($"[x]({address})").Contains("<a", StringComparison.Ordinal), $"unsafe link address {address} is not rendered");
        }

        Require(!PageMarkup.ToHtml("[x](https://example.test/'onmouseover='alert(1))").Contains("'onmouseover", StringComparison.Ordinal), "link addresses cannot break out of the attribute");

        var image = Guid.Parse("11111111-2222-3333-4444-555555555555");
        string? Url(Guid id) => id == image ? "/i" : null;
        Require(PageMarkup.ToHtml($"![A 'b' <c>](file:{image})", Url) == "<p><img src='/i' alt='A &#39;b&#39; &lt;c&gt;' loading='lazy'></p>", "page images are shown with an encoded description");
        Require(PageMarkup.ToHtml($"![Gone](file:{Guid.Empty})", Url) == "<p><em>Image not available: Gone</em></p>", "images from elsewhere are not shown");
        Require(!PageMarkup.ToHtml("![x](https://example.test/a.png)", Url).Contains("<img", StringComparison.Ordinal), "outside images are not loaded");

        var timer = System.Diagnostics.Stopwatch.StartNew();
        foreach (var unit in new[] { "*", "**a", "[", "[a](", "`", "> ", "- ", "https://", "](", "*a ", "1. ", "![", "![a](file:" })
        {
            PageMarkup.ToHtml(string.Concat(Enumerable.Repeat(unit, 50_000 / unit.Length)));
        }

        Require(timer.Elapsed < TimeSpan.FromSeconds(10), $"repeated marks render quickly (took {timer.Elapsed})");
        Console.WriteLine($"PASS: page formatting, HTML encoding, link safety, and worst-case rendering ({timer.ElapsedMilliseconds} ms).");
    }

    private static void Same(string source, string expected, string check)
    {
        var actual = PageMarkup.ToHtml(source);
        Require(actual == expected, $"{check}: expected {expected} but got {actual}");
    }

    private static void Require(bool condition, string check)
    {
        if (!condition)
        {
            throw new InvalidOperationException($"Page markup check failed: {check}.");
        }
    }
}
