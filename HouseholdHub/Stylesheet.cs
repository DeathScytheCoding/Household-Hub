// The stylesheet's address, which changes whenever the stylesheet does.
using System.Security.Cryptography;

/// <summary>
/// Gives the stylesheet an address that carries a fingerprint of its content. A browser may keep that address for good,
/// because an update that changes the styles also changes the address.
/// </summary>
public sealed class Stylesheet
{
    private const int FingerprintLength = 16;

    /// <summary>Reads the stylesheet once, when the app starts.</summary>
    /// <param name="filePath">The stylesheet on disk.</param>
    /// <exception cref="IOException">The file cannot be read.</exception>
    public Stylesheet(string filePath)
    {
        FilePath = filePath;
        Fingerprint = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(filePath)))[..FingerprintLength];
    }

    /// <summary>Where the stylesheet is on disk.</summary>
    public string FilePath { get; }

    /// <summary>Changes whenever the content of the stylesheet does.</summary>
    public string Fingerprint { get; }

    /// <summary>The address that pages link to.</summary>
    public string Href => $"/app.css?v={Fingerprint}";

    /// <summary>How long a browser may keep what it was sent.</summary>
    /// <param name="requested">The fingerprint in the request, if any.</param>
    /// <returns>A long lifetime for the current address, and otherwise a rule to ask again each time.</returns>
    public string CacheControlFor(string? requested) =>
        requested == Fingerprint ? "public, max-age=31536000, immutable" : "no-cache";
}
