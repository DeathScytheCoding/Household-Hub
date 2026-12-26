// Sends reminders through the household's own ntfy server (https://docs.ntfy.sh/publish/).
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;

/// <summary>The household's ntfy server, set by an administrator.</summary>
/// <param name="Address">The server's address without a path, such as <c>https://ntfy.example.com</c>.</param>
/// <param name="Token">The access token to publish with, or null when the server needs none.</param>
/// <param name="AppAddress">The address of Household Hub that links in messages open.</param>
public sealed record NtfyServer(string Address, string? Token, string AppAddress);

/// <summary>Publishes messages to a member's ntfy topic.</summary>
/// <param name="http">A client that does not follow redirects. See <see cref="WebPushSender.CreateClient"/>.</param>
public sealed class NtfySender(HttpClient http)
{
    /// <summary>The longest server address and access token that are accepted.</summary>
    public const int MaxLength = 200;

    /// <summary>The longest topic that ntfy accepts.</summary>
    public const int MaxTopicLength = 64;

    /// <summary>
    /// Checks a server address. It may be on the home network and may use HTTP, because only administrators set it.
    /// </summary>
    /// <param name="value">The address as typed.</param>
    /// <param name="address">The address without a final slash, or an empty string when it is not valid.</param>
    /// <returns>Whether the address names a server and nothing else.</returns>
    public static bool TryAddress(string value, out string address)
    {
        address = "";
        if (value.Length > MaxLength || !Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)
            || uri.UserInfo.Length > 0 || uri.PathAndQuery != "/" || uri.Fragment.Length > 0)
        {
            return false;
        }

        address = uri.GetLeftPart(UriPartial.Authority);
        return true;
    }

    /// <summary>Checks a topic by the same rule as ntfy, which also keeps it from being an address.</summary>
    /// <param name="value">The topic as typed.</param>
    /// <returns>Whether ntfy accepts it.</returns>
    public static bool IsTopic(string value) =>
        value.Length is > 0 and <= MaxTopicLength
        && value.All(letter => char.IsAsciiLetterOrDigit(letter) || letter is '-' or '_');

    /// <summary>Checks that a token can be sent in a header.</summary>
    /// <param name="value">The token as typed.</param>
    /// <returns>Whether it holds only visible characters.</returns>
    public static bool IsToken(string value) =>
        value.Length is > 0 and <= MaxLength && value.All(letter => letter is > ' ' and <= '~');

    /// <summary>Publishes one message.</summary>
    /// <param name="server">The household's server, or null when none is set.</param>
    /// <param name="topic">The member's topic.</param>
    /// <param name="title">The title. It must not name an item, because anyone can read a lock screen.</param>
    /// <param name="text">The text, with the same rule.</param>
    /// <param name="path">The address inside the app that the message opens.</param>
    /// <param name="id">The message's id. A retry with the same id replaces the first copy.</param>
    /// <param name="ct">Stops the request when the app shuts down.</param>
    /// <returns>Accepted, or a problem to show to the member and a request to try again.</returns>
    public async Task<PushResult> SendAsync(
        NtfyServer? server, string topic, string title, string text, string path, Guid id, CancellationToken ct)
    {
        if (server is null)
        {
            return Failed("The household has no ntfy server.");
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, server.Address)
        {
            Content = JsonContent.Create(
                new { topic, title, message = text, click = server.AppAddress + path, sequence_id = id.ToString("N") }),
        };
        if (server.Token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", server.Token);
        }

        try
        {
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            return response.IsSuccessStatusCode ? new(PushOutcome.Accepted) : Failed(Describe(response.StatusCode));
        }
        // HttpClient reports its own timeout as a cancellation, which is not the same as the app shutting down.
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return Failed("The ntfy server did not answer in time.");
        }
        catch (HttpRequestException ex) when (ex.HttpRequestError == HttpRequestError.SecureConnectionError)
        {
            return Failed("The ntfy server's HTTPS certificate is not trusted.");
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or SocketException)
        {
            return Failed("The ntfy server could not be reached.");
        }
    }

    private static string Describe(HttpStatusCode status) => status switch
    {
        HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
            "The ntfy server refused access. Its access token may be wrong or may not allow this topic.",
        >= HttpStatusCode.MultipleChoices and < HttpStatusCode.BadRequest =>
            "The ntfy server sent the request to another address. An administrator should enter its final address.",
        _ => $"The ntfy server answered with HTTP {(int)status}.",
    };

    private static PushResult Failed(string problem) => new(PushOutcome.Retry, problem);
}
