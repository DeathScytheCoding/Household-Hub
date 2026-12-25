// Checks what may be used as an ntfy server, topic, and token, and how failures are described.
using System.Net;

public sealed class NtfySenderChecks
{
    private static readonly NtfyServer Server = new("https://ntfy.example.test", "tk_secret", "https://hub.example.test");

    private sealed class Service(Func<CancellationToken, Task<HttpResponseMessage>> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => answer(ct);
    }

    private static Task<PushResult> Send(NtfyServer? server, Func<CancellationToken, Task<HttpResponseMessage>> answer) =>
        new NtfySender(new HttpClient(new Service(answer)) { Timeout = TimeSpan.FromMilliseconds(200) })
            .SendAsync(server, "topic", "Title", "Text", "/dashboard", Guid.NewGuid(), CancellationToken.None);

    [Theory]
    [InlineData("https://ntfy.example.com", "https://ntfy.example.com")]
    [InlineData("https://ntfy.example.com/", "https://ntfy.example.com")]
    [InlineData("http://192.168.1.20:8080", "http://192.168.1.20:8080")]
    [InlineData("http://ntfy", "http://ntfy")]
    public void AcceptsServersOnTheHomeNetworkAndTheInternet(string typed, string address)
    {
        Assert.True(NtfySender.TryAddress(typed, out var actual));
        Assert.Equal(address, actual);
    }

    [Theory]
    [InlineData("")]
    [InlineData("ntfy.example.com")]
    [InlineData("ftp://ntfy.example.com")]
    [InlineData("file:///etc/passwd")]
    [InlineData("https://user:password@ntfy.example.com")]
    [InlineData("https://ntfy.example.com/topic")]
    [InlineData("https://ntfy.example.com/?a=b")]
    [InlineData("https://ntfy.example.com/#a")]
    public void RefusesAnythingButAServerAddress(string typed) => Assert.False(NtfySender.TryAddress(typed, out _));

    [Theory]
    [InlineData("My-topic_1", true)]
    [InlineData("", false)]
    [InlineData("a/b", false)]
    [InlineData("a b", false)]
    [InlineData("topic\u00e9", false)]
    [InlineData("https://ntfy.example.com/a", false)]
    public void TopicsFollowTheRuleOfNtfy(string topic, bool valid) => Assert.Equal(valid, NtfySender.IsTopic(topic));

    [Fact]
    public void LongTopicsAndTokensThatBreakHeadersAreRefused()
    {
        Assert.True(NtfySender.IsTopic(new string('a', NtfySender.MaxTopicLength)));
        Assert.False(NtfySender.IsTopic(new string('a', NtfySender.MaxTopicLength + 1)));
        Assert.True(NtfySender.IsToken("tk_AgQdq7mVBoFD37zQVN29RhuMzNIz2"));
        Assert.False(NtfySender.IsToken("tk_a\r\nX-Other: b"));
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, "refused access")]
    [InlineData(HttpStatusCode.MovedPermanently, "final address")]
    [InlineData(HttpStatusCode.TooManyRequests, "HTTP 429")]
    public async Task ARefusedMessageIsTriedAgainAndSaysWhy(HttpStatusCode status, string problem)
    {
        var result = await Send(Server, _ => Task.FromResult(new HttpResponseMessage(status)));
        Assert.Equal(PushOutcome.Retry, result.Outcome);
        Assert.Contains(problem, result.Problem, StringComparison.Ordinal);
        Assert.DoesNotContain("tk_secret", result.Problem, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnUnreachableServerIsTriedAgain()
    {
        async Task<HttpResponseMessage> Hang(CancellationToken ct) { await Task.Delay(TimeSpan.FromSeconds(5), ct); return new(); }
        Assert.Contains("in time", (await Send(Server, Hang)).Problem, StringComparison.Ordinal);
        Assert.Contains("could not be reached", (await Send(Server, _ => throw new HttpRequestException())).Problem, StringComparison.Ordinal);
        Assert.Contains("certificate", (await Send(Server, _ => throw new HttpRequestException(HttpRequestError.SecureConnectionError))).Problem, StringComparison.Ordinal);
        Assert.Contains("no ntfy server", (await Send(null, _ => throw new HttpRequestException())).Problem, StringComparison.Ordinal);
    }
}
