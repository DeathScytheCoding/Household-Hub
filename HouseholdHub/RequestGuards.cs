using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Net.Http.Headers;
using Npgsql;

/// <summary>Marks a route that reads a multipart upload itself. Every other POST must be a plain form.</summary>
public sealed class FileUploadAttribute : Attribute;

/// <summary>Security headers, error pages, rate limits, and form checks that apply to every route.</summary>
public static class RequestGuards
{
    public const string SignInPolicy = "login";
    public const string UploadPolicy = "upload";
    public const int ReadsPerMinute = 1200;
    public const int WritesPerMinute = 240;
    private const string ErrorMessage = "ErrorMessage";

    public static void ApplySecurityHeaders(HttpContext context)
    {
        if (context.Items["CspNonce"] is not string nonce)
        {
            context.Items["CspNonce"] = nonce = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        }

        var headers = context.Response.Headers;
        // Pages and files hold private data, so a browser may keep none of them. Static files set their own rule.
        headers.CacheControl = "no-store";
        headers["X-Content-Type-Options"] = "nosniff";
        headers["X-Frame-Options"] = "DENY";
        // no-referrer makes browser form POSTs send Origin: null, which fails the origin check.
        headers["Referrer-Policy"] = "same-origin";
        headers["Content-Security-Policy"] = $"default-src 'none'; script-src 'nonce-{nonce}'; style-src 'self' 'nonce-{nonce}'; img-src 'self' data:; manifest-src 'self'; worker-src 'self'; connect-src 'self'; base-uri 'none'; frame-ancestors 'none'; form-action 'self'";
        headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=(), usb=()";
        headers["Cross-Origin-Opener-Policy"] = "same-origin";
        headers["Cross-Origin-Resource-Policy"] = "same-origin";
        // Subdomains are left out because other household services may share the parent domain.
        if (context.Request.IsHttps)
        {
            headers["Strict-Transport-Security"] = "max-age=2592000";
        }
    }

    /// <summary>Gives failures a plain page. Details of unexpected errors go only to the server log.</summary>
    public static void UseSafeErrors(this WebApplication app, PageRenderer html)
    {
        app.Use(async (context, next) =>
        {
            string? reference = null;
            try { await next(); }
            catch (Exception) when (context.RequestAborted.IsCancellationRequested) { return; }
            catch (Exception ex) when (!context.Response.HasStarted)
            {
                var status = StatusFor(ex);
                context.Response.Clear();
                ApplySecurityHeaders(context);
                context.Response.StatusCode = status;
                context.Items.Remove(ErrorMessage);
                if (status >= 500)
                {
                    reference = context.TraceIdentifier;
                    app.Logger.LogError(ex, "Request failed: reference={Reference}, method={Method}, route={Route}, status={Status}", reference, context.Request.Method, context.GetEndpoint()?.DisplayName, status);
                }
            }
            var response = context.Response;
            if (response.HasStarted || response.StatusCode < 400 || response.ContentType is not null || response.ContentLength is not null)
            {
                return;
            }

            var (title, message) = Describe(response.StatusCode);
            var body = $"<p>{WebUtility.HtmlEncode(context.Items[ErrorMessage] as string ?? message)}</p>";
            if (reference is not null)
            {
                body += $"<p>Reference for the server log: <code>{WebUtility.HtmlEncode(reference)}</code></p>";
            }

            await html(context, title, body + "<p><a href='/'>Go to Household Hub</a></p>", response.StatusCode).ExecuteAsync(context);
        });
    }

    /// <summary>Shows a route's own error text on the error page instead of as raw JSON.</summary>
    public static async ValueTask<object?> KeepErrorMessage(EndpointFilterInvocationContext invocation, EndpointFilterDelegate next)
    {
        var result = await next(invocation);
        if (result is not BadRequest<string> { Value: { } message })
        {
            return result;
        }

        invocation.HttpContext.Items[ErrorMessage] = message;
        return Results.StatusCode(StatusCodes.Status400BadRequest);
    }

    public static int StatusFor(Exception ex) => ex switch
    {
        BadHttpRequestException bad => bad.StatusCode,
        InvalidDataException => StatusCodes.Status400BadRequest,
        PostgresException { SqlState: PostgresErrorCodes.CannotConnectNow or PostgresErrorCodes.TooManyConnections or PostgresErrorCodes.AdminShutdown } => StatusCodes.Status503ServiceUnavailable,
        PostgresException => StatusCodes.Status500InternalServerError,
        NpgsqlException => StatusCodes.Status503ServiceUnavailable,
        _ => StatusCodes.Status500InternalServerError
    };

    private static (string Title, string Message) Describe(int status) => status switch
    {
        400 => ("That did not work", "Something in the request was not valid. Go back, check what you entered, and try again."),
        403 => ("Request blocked", "This request did not come from a Household Hub page, so nothing was changed. Open the app and try again."),
        404 => ("Page not found", "This does not exist, or you do not have access to it."),
        405 => ("Page not found", "This address cannot be opened directly."),
        413 => ("Too much to save", "What you sent is larger than Household Hub accepts. Go back, shorten it, and try again."),
        415 => ("That did not work", "Household Hub cannot read this kind of request."),
        429 => ("Too many requests", "Wait a minute, then try again."),
        503 => ("Household Hub is unavailable", "The database is not responding. Your last change may not have been saved. Try again in a minute."),
        >= 500 => ("Something went wrong", "Household Hub hit an unexpected problem. Your last change may not have been saved."),
        _ => ("That did not work", "Household Hub could not complete this request.")
    };

    public static void AddRequestLimits(this IServiceCollection services)
    {
        services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(options => options.ValueCountLimit = 64);
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = (rejected, _) =>
            {
                var context = rejected.HttpContext;
                context.Response.Headers.RetryAfter = "60";
                context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("RequestGuards").LogWarning(
                    "Rate limit reached: client={Client}, method={Method}, route={Route}", ClientKey(context.Connection.RemoteIpAddress), context.Request.Method, context.GetEndpoint()?.DisplayName);
                return ValueTask.CompletedTask;
            };
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
            {
                var write = !HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method);
                return PerMinute((write ? "write " : "read ") + ClientKey(context.Connection.RemoteIpAddress), write ? WritesPerMinute : ReadsPerMinute);
            });
            options.AddPolicy(SignInPolicy, context => PerMinute(ClientKey(context.Connection.RemoteIpAddress) + (context.GetEndpoint()?.DisplayName ?? "unmatched-endpoint"), 10));
            options.AddPolicy(UploadPolicy, context => PerMinute(ClientKey(context.Connection.RemoteIpAddress), 30));
        });
    }

    private static RateLimitPartition<string> PerMinute(string key, int permits) => RateLimitPartition.GetFixedWindowLimiter(key,
        _ => new FixedWindowRateLimiterOptions { PermitLimit = permits, Window = TimeSpan.FromMinutes(1), QueueLimit = 0, AutoReplenishment = true });

    /// <summary>One IPv6 connection usually controls a whole /64, so its addresses share a limit.</summary>
    public static string ClientKey(IPAddress? address)
    {
        if (address is null)
        {
            return "unknown";
        }

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (address.AddressFamily != AddressFamily.InterNetworkV6)
        {
            return address.ToString();
        }

        var bytes = address.GetAddressBytes();
        Array.Clear(bytes, 8, 8);
        return new IPAddress(bytes) + "/64";
    }

    /// <summary>Rejects malformed forms and query strings before a route reads them.</summary>
    public static async Task CheckInput(HttpContext context, RequestDelegate next)
    {
        // PostgreSQL text cannot hold a NUL character.
        if (context.Request.Query.Any(field => field.Value.Any(value => value?.Contains('\0') == true))) { context.Response.StatusCode = 400; return; }
        if (HttpMethods.IsPost(context.Request.Method) && context.GetEndpoint() is { } endpoint && endpoint.Metadata.GetMetadata<FileUploadAttribute>() is null)
        {
            if (!MediaTypeHeaderValue.TryParse(context.Request.ContentType, out var type) || !type.MediaType.Equals("application/x-www-form-urlencoded", StringComparison.OrdinalIgnoreCase)) { context.Response.StatusCode = 415; return; }
            if (!ValidForm(await context.Request.ReadFormAsync(context.RequestAborted))) { context.Response.StatusCode = 400; return; }
        }
        await next(context);
    }

    /// <summary>No Household Hub form sends a field twice. Passwords are only hashed, so any character is safe there.</summary>
    public static bool ValidForm(IFormCollection form) => form.All(field =>
        field.Value.Count == 1 && (field.Key.Contains("password", StringComparison.OrdinalIgnoreCase) || !field.Value.ToString().Contains('\0')));

    /// <summary>Names and titles are one line of ordinary text.</summary>
    public static bool IsSingleLine(string value) => !value.Any(char.IsControl);
}
