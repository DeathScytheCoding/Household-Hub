// Checks that the stylesheet's address follows its content.
public sealed class StylesheetChecks : IDisposable
{
    private readonly string _path = Path.GetTempFileName();

    [Fact]
    public void AddressChangesWithTheStyles()
    {
        File.WriteAllText(_path, "a { color: red; }");
        var before = new Stylesheet(_path);
        File.WriteAllText(_path, "a { color: blue; }");
        var after = new Stylesheet(_path);
        Assert.NotEqual(before.Href, after.Href);
        Assert.StartsWith("/app.css?v=", after.Href, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("0000000000000000")]
    public void OnlyTheCurrentAddressIsKept(string? requested)
    {
        File.WriteAllText(_path, "a { color: red; }");
        var stylesheet = new Stylesheet(_path);
        Assert.Contains("immutable", stylesheet.CacheControlFor(stylesheet.Fingerprint), StringComparison.Ordinal);
        Assert.Equal("no-cache", stylesheet.CacheControlFor(requested));
    }

    public void Dispose() => File.Delete(_path);
}
