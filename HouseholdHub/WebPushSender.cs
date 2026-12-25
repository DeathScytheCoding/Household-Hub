using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

public enum PushOutcome { Accepted, Retry, Expired }
/// <summary><paramref name="Problem"/> is safe to store and show. It never holds the device's address.</summary>
public sealed record PushResult(PushOutcome Outcome, string? Problem = null);
public sealed record PushTarget(string Endpoint, string PublicKey, string AuthSecret);

/// <summary>The server's signing key for Web Push, or nothing when push has not been set up.</summary>
public sealed class PushKey
{
    private readonly byte[] _privateKey;
    public string Subject { get; }
    public string PublicKey { get; }

    private PushKey(string subject, byte[] privateKey)
    {
        using var key = ECDsa.Create();
        key.ImportPkcs8PrivateKey(privateKey, out _);
        if (key.KeySize != 256)
        {
            throw new CryptographicException("The push key must use P-256.");
        }

        (Subject, _privateKey, PublicKey) = (subject, privateKey, WebPushSender.Base64Url(WebPushSender.RawPoint(key.ExportParameters(false).Q)));
    }

    /// <summary>Reads the contact address and private key that scripts/New-PushKey.ps1 wrote, one per line.</summary>
    public static PushKey? Load(string? path, ILogger logger)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        try
        {
            var lines = File.ReadAllLines(path).Select(line => line.Trim()).Where(line => line.Length > 0).ToList();
            if (lines.Count == 0)
            {
                return null;
            }

            if (lines.Count != 2)
            {
                throw new FormatException("Expected two lines.");
            }

            return Create(lines[0], lines[1]);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or CryptographicException)
        {
            // Reminders still work inside the app, so a bad key must not stop it from starting.
            logger.LogError("Push notifications are off because the push key could not be read ({Reason}). Run scripts/New-PushKey.ps1.", ex.GetType().Name);
            return null;
        }
    }

    public static PushKey Create(string subject, string privateKey)
    {
        if (!Uri.TryCreate(subject, UriKind.Absolute, out var contact) || contact.Scheme is not ("mailto" or "https"))
        {
            throw new FormatException("The contact must be a mailto: or https: address.");
        }

        return new(subject, Convert.FromBase64String(privateKey));
    }

    /// <summary>The VAPID header (RFC 8292) that proves to the push service which server is sending.</summary>
    public string Authorization(Uri endpoint, DateTimeOffset now)
    {
        using var key = ECDsa.Create();
        key.ImportPkcs8PrivateKey(_privateKey, out _);
        var claims = JsonSerializer.SerializeToUtf8Bytes(new { aud = endpoint.GetLeftPart(UriPartial.Authority), exp = now.AddHours(12).ToUnixTimeSeconds(), sub = Subject });
        var unsigned = $"{WebPushSender.Base64Url("{\"typ\":\"JWT\",\"alg\":\"ES256\"}"u8)}.{WebPushSender.Base64Url(claims)}";
        var signature = key.SignData(Encoding.ASCII.GetBytes(unsigned), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return $"vapid t={unsigned}.{WebPushSender.Base64Url(signature)}, k={PublicKey}";
    }
}

/// <summary>Sends encrypted Web Push messages (RFC 8030 and RFC 8291).</summary>
public sealed class WebPushSender(PushKey? key, HttpClient http)
{
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    public string? PublicKey => key?.PublicKey;

    /// <summary>Redirects are not followed, because one could lead to an address that was never checked.</summary>
    public static HttpClient CreateClient() => new(new SocketsHttpHandler { AllowAutoRedirect = false, PooledConnectionLifetime = TimeSpan.FromMinutes(5) }) { Timeout = Timeout };

    /// <summary>
    /// A browser reports its own push address, so only the known push services are accepted. Otherwise a member could
    /// make the server send requests to other machines on its network.
    /// </summary>
    public static bool IsPushService(string address) =>
        address.Length <= 2000 && Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort && uri.UserInfo.Length == 0
        && (uri.IdnHost is "fcm.googleapis.com" or "web.push.apple.com" || new[] { ".push.apple.com", ".push.services.mozilla.com", ".notify.windows.com" }.Any(host => uri.IdnHost.EndsWith(host, StringComparison.Ordinal)));

    /// <summary>Whether a message can be encrypted for these keys, including that the public key is a real point on the curve.</summary>
    public static bool ValidKeys(string publicKey, string authSecret)
    {
        try { Encrypt([], Decode(publicKey), Decode(authSecret)); return true; }
        catch (Exception ex) when (ex is FormatException or CryptographicException or PlatformNotSupportedException) { return false; }
    }

    public async Task<PushResult> SendAsync(PushTarget target, object message, Guid topic, TimeSpan keepFor, CancellationToken ct)
    {
        if (key is null)
        {
            return new(PushOutcome.Retry, "Push notifications are not set up on this server.");
        }

        if (!IsPushService(target.Endpoint) || !ValidKeys(target.PublicKey, target.AuthSecret))
        {
            return new(PushOutcome.Expired, "This device's push address is not valid.");
        }

        var endpoint = new Uri(target.Endpoint);
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
        request.Headers.TryAddWithoutValidation("TTL", ((int)Math.Clamp(keepFor.TotalSeconds, 60, 86400)).ToString(System.Globalization.CultureInfo.InvariantCulture));
        request.Headers.TryAddWithoutValidation("Urgency", "high");
        // A retry replaces the first copy if the push service still holds it.
        request.Headers.TryAddWithoutValidation("Topic", topic.ToString("N"));
        request.Headers.TryAddWithoutValidation("Authorization", key.Authorization(endpoint, DateTimeOffset.UtcNow));
        request.Content = new ByteArrayContent(Encrypt(JsonSerializer.SerializeToUtf8Bytes(message), Decode(target.PublicKey), Decode(target.AuthSecret)));
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        request.Content.Headers.ContentEncoding.Add("aes128gcm");
        try
        {
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if (response.IsSuccessStatusCode)
            {
                return new(PushOutcome.Accepted);
            }

            return response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone
                ? new(PushOutcome.Expired, "The device no longer accepts notifications from this server.")
                : new(PushOutcome.Retry, $"The push service answered with HTTP {(int)response.StatusCode}.");
        }
        // HttpClient reports its own timeout as a cancellation, which is not the same as the app shutting down.
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return new(PushOutcome.Retry, "The push service did not answer in time."); }
        catch (Exception ex) when (ex is HttpRequestException or IOException or SocketException) { return new(PushOutcome.Retry, "The push service could not be reached."); }
    }

    public static byte[] Encrypt(ReadOnlySpan<byte> message, byte[] devicePublic, byte[] authSecret)
    {
        using var server = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        return Encrypt(message, devicePublic, authSecret, server, RandomNumberGenerator.GetBytes(16));
    }

    public static byte[] Encrypt(ReadOnlySpan<byte> message, byte[] devicePublic, byte[] authSecret, ECDiffieHellman server, byte[] salt)
    {
        if (devicePublic.Length != 65 || devicePublic[0] != 4 || authSecret.Length != 16)
        {
            throw new CryptographicException("The device's push keys are not valid.");
        }

        using var device = ECDiffieHellman.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = devicePublic[1..33], Y = devicePublic[33..] } });
        var serverPublic = RawPoint(server.ExportParameters(false).Q);
        var shared = server.DeriveRawSecretAgreement(device.PublicKey);
        var secret = HKDF.DeriveKey(HashAlgorithmName.SHA256, shared, 32, authSecret, [.. "WebPush: info\0"u8, .. devicePublic, .. serverPublic]);
        var contentKey = HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, 16, salt, "Content-Encoding: aes128gcm\0"u8.ToArray());
        var nonce = HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, 12, salt, "Content-Encoding: nonce\0"u8.ToArray());
        // The single record ends with the delimiter 2, which marks the last one.
        byte[] record = [.. message, 2];
        var cipher = new byte[record.Length]; var tag = new byte[16];
        using (var aes = new AesGcm(contentKey, tag.Length))
        {
            aes.Encrypt(nonce, record, cipher, tag);
        }

        var recordSize = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(recordSize, 4096);
        return [.. salt, .. recordSize, (byte)serverPublic.Length, .. serverPublic, .. cipher, .. tag];
    }

    public static byte[] RawPoint(ECPoint point) => [4, .. point.X!, .. point.Y!];
    public static byte[] Decode(string value) => Convert.FromBase64String(value.Replace('-', '+').Replace('_', '/') + new string('=', (4 - value.Length % 4) % 4));
    public static string Base64Url(ReadOnlySpan<byte> value) => Convert.ToBase64String(value).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
