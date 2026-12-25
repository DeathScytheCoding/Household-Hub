using System.Security.Cryptography;
using System.Text;

/// <summary>
/// A one-time code, written to the server log, that the first-administrator form asks for. Without it, anyone who
/// found the site before setup was finished, or during administrator recovery, could make themselves administrator.
/// </summary>
public sealed class SetupCode(ILogger<SetupCode> logger)
{
    private static readonly TimeSpan AnnounceEvery = TimeSpan.FromMinutes(1);
    private readonly Lock _gate = new();
    private string _code = Generate();
    private DateTimeOffset _announcedAt = DateTimeOffset.MinValue;

    private static string Generate() => Convert.ToHexString(RandomNumberGenerator.GetBytes(10));

    /// <summary>Writes the code to the log when the setup form is shown, at most once a minute so visitors cannot fill the log.</summary>
    public void Announce()
    {
        lock (_gate)
        {
            var now = DateTimeOffset.UtcNow;
            if (now - _announcedAt < AnnounceEvery)
            {
                return;
            }

            _announcedAt = now;
            logger.LogWarning("First administrator setup is open. Setup code: {SetupCode}", string.Join('-', _code.Chunk(5).Select(part => new string(part))));
        }
    }

    /// <summary>Accepts the code in either case, with or without its dashes.</summary>
    public bool Matches(string? entered)
    {
        var cleaned = new string((entered ?? "").Where(char.IsAsciiLetterOrDigit).ToArray()).ToUpperInvariant();
        lock (_gate)
        {
            return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(cleaned), Encoding.UTF8.GetBytes(_code));
        }
    }

    /// <summary>Replaces a used code, so an old log entry cannot be used if setup is opened again.</summary>
    public void Replace()
    {
        lock (_gate) { _code = Generate(); _announcedAt = DateTimeOffset.MinValue; }
    }
}
