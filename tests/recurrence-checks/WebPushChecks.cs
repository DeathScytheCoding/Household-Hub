using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Xunit;

public sealed class WebPushChecks
{
    private const string DeviceKey = "BCVxsr7N_eNgVRqvHtD0zTZsEc6-VV-JvLexhqUzORcxaOzi6-AYWXvTBHm4bjyPjs7Vd8pZGH6SRpkNtoIAiw4";
    private const string DeviceSecret = "BTBZMqHH6r4Tts7J_aSIgg";
    private static readonly PushTarget Target = new("https://web.push.apple.com/private-address", DeviceKey, DeviceSecret);

    private sealed class Service(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => answer(request, ct);
    }

    private static PushKey NewKey(out ECDsa key)
    {
        key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return PushKey.Create("mailto:owner@example.test", Convert.ToBase64String(key.ExportPkcs8PrivateKey()));
    }

    private static Task<PushResult> Send(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> answer, PushTarget? target = null, CancellationToken ct = default) =>
        new WebPushSender(NewKey(out _), new HttpClient(new Service(answer)) { Timeout = TimeSpan.FromMilliseconds(200) }).SendAsync(target ?? Target, new { title = "Test" }, Guid.NewGuid(), TimeSpan.FromHours(1), ct);

    [Fact]
    public void EncryptionMatchesTheRfc8291Example()
    {
        var serverPublic = WebPushSender.Decode("BP4z9KsN6nGRTbVYI_c7VJSPQTBtkgcy27mlmlMoZIIgDll6e3vCYLocInmYWAmS6TlzAC8wEqKK6PBru3jl7A8");
        using var server = ECDiffieHellman.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, D = WebPushSender.Decode("yfWPiYE-n46HLnH0KqZOF1fJJU3MYrct3AELtAQ-oRw"), Q = new ECPoint { X = serverPublic[1..33], Y = serverPublic[33..] } });
        var encrypted = WebPushSender.Encrypt("When I grow up, I want to be a watermelon"u8, WebPushSender.Decode(DeviceKey), WebPushSender.Decode(DeviceSecret), server, WebPushSender.Decode("DGv6ra1nlYgDCS1FRnbzlw"));
        Assert.Equal("DGv6ra1nlYgDCS1FRnbzlwAAEABBBP4z9KsN6nGRTbVYI_c7VJSPQTBtkgcy27mlmlMoZIIgDll6e3vCYLocInmYWAmS6TlzAC8wEqKK6PBru3jl7A_yl95bQpu6cVPTpK4Mqgkf1CXztLVBSt2Ks3oZwbuwXPXLWyouBWLVWGNWQexSgSxsj_Qulcy4a-fN", WebPushSender.Base64Url(encrypted));
    }

    [Fact]
    public void AuthorizationIsSignedForThePushServiceOnly()
    {
        var push = NewKey(out var key); var now = DateTimeOffset.UtcNow;
        var parts = push.Authorization(new Uri("https://updates.push.services.mozilla.com/wpush/v2/token"), now)["vapid t=".Length..].Split(", k=");
        var token = parts[0].Split('.');
        Assert.Equal(push.PublicKey, parts[1]);
        Assert.True(key.VerifyData(Encoding.ASCII.GetBytes($"{token[0]}.{token[1]}"), WebPushSender.Decode(token[2]), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
        using var claims = JsonDocument.Parse(WebPushSender.Decode(token[1]));
        Assert.Equal("https://updates.push.services.mozilla.com", claims.RootElement.GetProperty("aud").GetString());
        Assert.Equal("mailto:owner@example.test", claims.RootElement.GetProperty("sub").GetString());
        Assert.InRange(claims.RootElement.GetProperty("exp").GetInt64(), now.ToUnixTimeSeconds() + 1, now.AddHours(24).ToUnixTimeSeconds());
    }

    [Theory]
    [InlineData("https://web.push.apple.com/abc", true)]
    [InlineData("https://fcm.googleapis.com/fcm/send/abc", true)]
    [InlineData("https://updates.push.services.mozilla.com/wpush/v2/abc", true)]
    [InlineData("https://wns2-par02p.notify.windows.com/w/?token=abc", true)]
    [InlineData("http://web.push.apple.com/abc", false)]
    [InlineData("https://web.push.apple.com:8443/abc", false)]
    [InlineData("https://user@web.push.apple.com/abc", false)]
    [InlineData("https://web.push.apple.com@192.168.1.10/abc", false)]
    [InlineData("https://localhost/abc", false)]
    [InlineData("https://127.0.0.1/abc", false)]
    [InlineData("https://[::1]/abc", false)]
    [InlineData("https://192.168.1.10/abc", false)]
    [InlineData("https://db:5432/", false)]
    [InlineData("https://web.push.apple.com.example.test/abc", false)]
    [InlineData("https://evilpush.apple.com/abc", false)]
    [InlineData("https://notfcm.googleapis.com/abc", false)]
    [InlineData("https://fcm.googleapis.com.example.test/abc", false)]
    [InlineData("https://xn--pple-43d.push.example.test/abc", false)]
    [InlineData("file:///etc/passwd", false)]
    [InlineData("", false)]
    public void OnlyKnownPushServicesAreAccepted(string address, bool accepted) => Assert.Equal(accepted, WebPushSender.IsPushService(address));

    [Fact]
    public void KeysThatCannotBeUsedAreRejected()
    {
        Assert.True(WebPushSender.ValidKeys(DeviceKey, DeviceSecret));
        Assert.False(WebPushSender.ValidKeys(DeviceKey, "c2hvcnQ"));
        Assert.False(WebPushSender.ValidKeys("not base64!", DeviceSecret));
        // The right shape, but not a point on the curve.
        Assert.False(WebPushSender.ValidKeys(WebPushSender.Base64Url([4, .. new byte[64]]), DeviceSecret));
    }

    [Fact]
    public async Task TheAddressIsCheckedAgainBeforeSending()
    {
        var called = false;
        var result = await Send((_, _) => { called = true; return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Created)); }, Target with { Endpoint = "https://192.168.1.10/abc" });
        Assert.Equal(PushOutcome.Expired, result.Outcome);
        Assert.False(called);
    }

    [Theory]
    [InlineData(HttpStatusCode.Created, PushOutcome.Accepted)]
    [InlineData(HttpStatusCode.NotFound, PushOutcome.Expired)]
    [InlineData(HttpStatusCode.Gone, PushOutcome.Expired)]
    [InlineData(HttpStatusCode.TooManyRequests, PushOutcome.Retry)]
    [InlineData(HttpStatusCode.ServiceUnavailable, PushOutcome.Retry)]
    [InlineData(HttpStatusCode.Redirect, PushOutcome.Retry)]
    public async Task AnswersDecideWhatHappensNext(HttpStatusCode status, PushOutcome outcome) =>
        Assert.Equal(outcome, (await Send((_, _) => Task.FromResult(new HttpResponseMessage(status)))).Outcome);

    [Fact]
    public async Task ATimeoutIsRetriedInsteadOfThrown()
    {
        var result = await Send(async (_, ct) => { await Task.Delay(TimeSpan.FromSeconds(30), ct); throw new InvalidOperationException("unreachable"); });
        Assert.Equal(PushOutcome.Retry, result.Outcome);
        Assert.Contains("in time", result.Problem);
    }

    [Fact]
    public async Task StoppingTheAppIsNotTreatedAsATimeout()
    {
        using var stop = new CancellationTokenSource(20);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Send(async (_, ct) => { await Task.Delay(TimeSpan.FromSeconds(30), ct); throw new InvalidOperationException("unreachable"); }, ct: stop.Token));
    }

    [Fact]
    public async Task ConnectionProblemsDoNotRevealTheAddress()
    {
        var result = await Send((request, _) => throw new HttpRequestException($"Failed to reach {request.RequestUri}"));
        Assert.Equal(PushOutcome.Retry, result.Outcome);
        Assert.DoesNotContain("private-address", result.Problem);
    }
}
