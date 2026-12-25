// Checks the breadcrumbs and the back button.
public sealed class PageTrailChecks
{
    private static readonly Crumb Furnace = new("Furnace <1>", "/pages/1");

    [Fact]
    public void BreadcrumbsLinkEveryPageAboveTheCurrentOne()
    {
        var trail = PageTrail.Breadcrumbs("pages", "Edit & save", [Furnace]);
        var links = System.Text.RegularExpressions.Regex.Matches(trail, "<a href='([^']+)'>([^<]+)</a>");
        Assert.Equal(["/dashboard", "/pages", "/pages/1"], links.Select(link => link.Groups[1].Value));
        Assert.Equal(["Home", "Pages", "Furnace &lt;1&gt;"], links.Select(link => link.Groups[2].Value));
        Assert.Contains("<span aria-current='page'>Edit &amp; save</span>", trail, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("dashboard", "Dashboard", "Home", 0)]
    [InlineData("lists", "Task lists", "Lists", 1)]
    [InlineData(null, "Other", "Other", 1)]
    public void MainPagesHaveOnlyHomeAboveThem(string? section, string title, string current, int links)
    {
        var trail = PageTrail.Breadcrumbs(section, title, null);
        Assert.Contains($"<span aria-current='page'>{current}</span>", trail, StringComparison.Ordinal);
        Assert.Equal(links, trail.Split("<a ").Length - 1);
    }

    [Theory]
    [InlineData("lists")]
    [InlineData("calendar")]
    [InlineData("pages")]
    [InlineData("routines")]
    public void PhonesHideTheBackButtonOnlyDirectlyBelowABottomBarSection(string section)
    {
        Assert.Equal("", PageTrail.BackButton(section, null));
        Assert.Contains($"class='back-button wide-only' href='/{section}'", PageTrail.BackButton(section, []), StringComparison.Ordinal);
        var deeper = PageTrail.BackButton(section, [Furnace]);
        Assert.Contains("class='back-button' href='/pages/1'", deeper, StringComparison.Ordinal);
        Assert.Contains("Back to Furnace &lt;1&gt;", deeper, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("notifications", "/notifications")]
    [InlineData("admin", "/admin/accounts")]
    public void PagesOutsideTheBottomBarLeadBackOnPhones(string section, string address)
    {
        Assert.Contains("class='back-button phone-only' href='/account'", PageTrail.BackButton(section, null), StringComparison.Ordinal);
        Assert.Contains($"class='back-button' href='{address}'", PageTrail.BackButton(section, []), StringComparison.Ordinal);
    }
}
