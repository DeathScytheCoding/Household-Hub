// Works out where a page sits in the app, for the breadcrumbs and the back button.
using System.Net;

/// <summary>A page above the current one.</summary>
/// <param name="Label">The page's name, as plain text.</param>
/// <param name="Href">The page's address inside the app.</param>
public sealed record Crumb(string Label, string Href);

/// <summary>Builds the breadcrumbs and the back button that every signed-in page shows.</summary>
public static class PageTrail
{
    private const string Arrow = "<span aria-hidden='true'>&larr;</span>";
    private static readonly Crumb Home = new("Home", "/dashboard");
    private static readonly Crumb Account = new("Account", "/account");

    private static readonly Dictionary<string, Crumb> Sections = new()
    {
        ["lists"] = new("Lists", "/lists"),
        ["calendar"] = new("Calendar", "/calendar"),
        ["pages"] = new("Pages", "/pages"),
        ["routines"] = new("Routines", "/routines"),
        ["notifications"] = new("Notifications", "/notifications"),
        ["account"] = Account,
        ["admin"] = new("Household accounts", "/admin/accounts"),
    };

    // The phone bar has no room for these, so on a phone they are reached from the account page.
    private static readonly HashSet<string> UnderAccountOnPhones = ["notifications", "admin"];

    /// <summary>Shows where the page is, with a link to every page above it.</summary>
    /// <param name="section">The navigation key of the page's section, or null outside the sections.</param>
    /// <param name="title">The current page's name, as plain text.</param>
    /// <param name="parents">The pages between the section and this one, or null for the section's own main page.</param>
    /// <returns>The breadcrumbs as HTML.</returns>
    public static string Breadcrumbs(string? section, string title, IReadOnlyList<Crumb>? parents)
    {
        if (section == "dashboard")
        {
            return Trail([], Home.Label);
        }

        if (section is null || !Sections.TryGetValue(section, out var main))
        {
            return Trail([Home], title);
        }

        return parents is null ? Trail([Home], main.Label) : Trail([Home, main, .. parents], title);
    }

    /// <summary>
    /// The button that opens the parent page. Phones leave it out directly below a section in the bottom bar, because
    /// the bar already leads back. An installed app has no back button of its own, so deeper pages always show it.
    /// </summary>
    /// <param name="section">The navigation key of the page's section, or null outside the sections.</param>
    /// <param name="parents">The pages between the section and this one, or null for the section's own main page.</param>
    /// <returns>The button as HTML, or an empty string when the page needs none.</returns>
    public static string BackButton(string? section, IReadOnlyList<Crumb>? parents)
    {
        if (section is null || !Sections.TryGetValue(section, out var main))
        {
            return "";
        }

        var underAccount = UnderAccountOnPhones.Contains(section);
        if (parents is null)
        {
            return underAccount ? Button(Account.Href, "account", " phone-only") : "";
        }

        return parents.Count > 0
            ? Button(parents[^1].Href, parents[^1].Label, "")
            : Button(main.Href, main.Label.ToLowerInvariant(), underAccount ? "" : " wide-only");
    }

    private static string Trail(IReadOnlyList<Crumb> above, string current) =>
        "<nav class='breadcrumbs' aria-label='Breadcrumbs'>"
        + string.Concat(above.Select(crumb =>
            $"<a href='{E(crumb.Href)}'>{E(crumb.Label)}</a><span class='slash' aria-hidden='true'>/</span>"))
        + $"<span aria-current='page'>{E(current)}</span></nav>";

    private static string Button(string href, string label, string where) =>
        $"<a class='back-button{where}' href='{E(href)}'>{Arrow}<span>Back to {E(label)}</span></a>";

    private static string E(string value) => WebUtility.HtmlEncode(value);
}
