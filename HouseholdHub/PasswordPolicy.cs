// What a new password must satisfy.

/// <summary>
/// Accepts any password of a reasonable length that is not easy to guess. There are no rules about mixing kinds of characters.
/// </summary>
public static class PasswordPolicy
{
    /// <summary>The shortest password that can be chosen.</summary>
    public const int MinLength = 12;

    /// <summary>The longest password that is read.</summary>
    public const int MaxLength = 256;

    private const string ListName = "CommonPasswords.txt";

    private static readonly HashSet<string> Common = ReadCommon();

    /// <summary>Says why a password cannot be used.</summary>
    /// <param name="password">The new password.</param>
    /// <param name="email">The address of the account, if it is known.</param>
    /// <returns>A sentence for the person who chose it, or <c>null</c> when the password can be used.</returns>
    public static string? Problem(string password, string? email)
    {
        if (password.Length < MinLength)
        {
            return $"Choose a password with at least {MinLength} characters.";
        }

        if (password.Length > MaxLength)
        {
            return $"Choose a password with at most {MaxLength} characters.";
        }

        if (string.Equals(password, email, StringComparison.OrdinalIgnoreCase))
        {
            return "Choose a password that is not your email address.";
        }

        if (password.Distinct().Count() == 1 || Common.Contains(password))
        {
            return "That password is too common and easy to guess. Choose another one.";
        }

        return null;
    }

    private static HashSet<string> ReadCommon()
    {
        using var stream = typeof(PasswordPolicy).Assembly.GetManifestResourceStream(ListName)
            ?? throw new InvalidOperationException($"The list {ListName} is missing from the app.");
        using var reader = new StreamReader(stream);
        var passwords = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (reader.ReadLine() is { } line)
        {
            if (line.Length >= MinLength && !line.StartsWith('#'))
            {
                passwords.Add(line);
            }
        }

        return passwords;
    }
}
