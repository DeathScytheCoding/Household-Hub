// Checks which new passwords are accepted.
public sealed class PasswordPolicyChecks
{
    [Theory]
    [InlineData("tr4ctor-moon")]
    [InlineData("a quiet house on a hill")]
    public void AcceptsTwelveOrMoreUncommonCharacters(string password) =>
        Assert.Null(PasswordPolicy.Problem(password, "someone@example.test"));

    [Theory]
    [InlineData("tr4ctor-moo")]
    [InlineData("")]
    public void RefusesFewerThanTwelveCharacters(string password) =>
        Assert.Contains("at least 12", PasswordPolicy.Problem(password, null), StringComparison.Ordinal);

    [Theory]
    [InlineData("123456789012")]
    [InlineData("QwertyUiop123")]
    [InlineData("zzzzzzzzzzzz")]
    public void RefusesCommonPasswords(string password) =>
        Assert.Contains("too common", PasswordPolicy.Problem(password, null), StringComparison.Ordinal);

    [Fact]
    public void RefusesTheAccountAddress() =>
        Assert.Contains("email", PasswordPolicy.Problem("Someone@Example.test", "someone@example.test"), StringComparison.Ordinal);

    [Fact]
    public void RefusesMoreThanTheLongestPassword() =>
        Assert.NotNull(PasswordPolicy.Problem(string.Concat(Enumerable.Repeat("ab", 129)), null));
}
