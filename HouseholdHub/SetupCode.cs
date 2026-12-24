using System.Security.Cryptography;
using System.Text;

/// <summary>
/// A one-time code, written to the server log, that the first-administrator form asks for. Without it, anyone who
/// found the site before setup was finished, or during administrator recovery, could make themselves administrator.
/// </summary>
public sealed class SetupCode(ILogger<SetupCode> logger)
{
    private static readonly TimeSpan AnnounceEvery = TimeSpan.FromMinutes(1);
    private readonly Lock gate = new();
    private string code = Generate();
    private DateTimeOffset announcedAt = DateTimeOffset.MinValue;

    private static string Generate() => Convert.ToHexString(RandomNumberGenerator.GetBytes(10));

    /// <summary>Writes the code to the log when the setup form is shown, at most once a minute so visitors cannot fill the log.</summary>
    public void Announce()
    {
        lock (gate)
        {
            var now = DateTimeOffset.UtcNow;
            if (now - announcedAt < AnnounceEvery) return;
            announcedAt = now;
            logger.LogWarning("First administrator setup is open. Setup code: {SetupCode}", string.Join('-', code.Chunk(5).Select(part => new string(part))));
        }
    }

    /// <summary>Accepts the code in either case, with or without its dashes.</summary>
    public bool Matches(string? entered)
    {
        var cleaned = new string((entered ?? "").Where(char.IsAsciiLetterOrDigit).ToArray()).ToUpperInvariant();
        lock (gate) return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(cleaned), Encoding.UTF8.GetBytes(code));
    }

    /// <summary>Replaces a used code, so an old log entry cannot be used if setup is opened again.</summary>
    public void Replace()
    {
        lock (gate) { code = Generate(); announcedAt = DateTimeOffset.MinValue; }
    }
}
