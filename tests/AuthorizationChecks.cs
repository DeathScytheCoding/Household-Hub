using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Logging;

var ownerId = Guid.NewGuid();
var strangerId = Guid.NewGuid();
var administrator = new AuthSession("a", "a", "a", "admin@example.test", "administrator", ownerId, false);
var standardUser = new AuthSession("b", "b", "b", "user@example.test", "standard", strangerId, false);

Require(HouseholdAuthorization.CanManageHousehold(administrator), "administrator can manage household");
Require(!HouseholdAuthorization.CanManageHousehold(standardUser), "standard user cannot manage household");
Require(!HouseholdAuthorization.CanManageHousehold(null), "anonymous user cannot manage household");
Require(HouseholdAuthorization.CanReadPersonalResource(standardUser, strangerId, false), "owner can read personal resource");
Require(!HouseholdAuthorization.CanReadPersonalResource(standardUser, ownerId, false), "different user cannot read private resource");
Require(HouseholdAuthorization.CanReadPersonalResource(standardUser, ownerId, true), "authenticated user can read shared resource");
Require(!HouseholdAuthorization.CanReadPersonalResource(null, ownerId, true), "anonymous user cannot read shared resource");
var trustedProxySettings = TrustedProxySettings.Parse("192.0.2.10", "198.51.100.0/24");
var forwardedOptions = new ForwardedHeadersOptions();
trustedProxySettings.Configure(forwardedOptions);
Require(forwardedOptions.KnownProxies.SequenceEqual([IPAddress.Parse("192.0.2.10")]), "only the configured proxy IP is trusted");
Require(forwardedOptions.KnownIPNetworks.Count == 1 && forwardedOptions.KnownIPNetworks[0].PrefixLength == 24, "only the configured proxy CIDR is trusted");
Require(forwardedOptions.ForwardLimit == 1 && forwardedOptions.RequireHeaderSymmetry, "forwarded headers are limited to one symmetric hop");
Require(forwardedOptions.ForwardedHeaders == (ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto), "only forwarded client IP and scheme are consumed");
var noProxyOptions = new ForwardedHeadersOptions();
TrustedProxySettings.Parse(null, null).Configure(noProxyOptions);
Require(noProxyOptions.KnownProxies.Count == 0 && noProxyOptions.KnownIPNetworks.Count == 0, "unconfigured forwarding trusts no proxy");
foreach (var wide in new[] { "0.0.0.0/0", "10.0.0.0/8", "::/0", "192.0.2.0/24,0.0.0.0/1" })
{
    Require(Rejects(() => TrustedProxySettings.Parse(null, wide)), $"the proxy range {wide} is too wide to trust");
}

Require(TrustedProxySettings.Parse(null, "172.16.0.0/12,fd00:1:2::/64").Networks.Count == 2, "ordinary Docker ranges are accepted");
var setupLog = new RecordingLogger();
var setupCode = new SetupCode(setupLog);
setupCode.Announce(); setupCode.Announce();
Require(setupLog.Lines.Count == 1, "the setup code is logged at most once a minute");
var shownCode = setupLog.Lines[0][(setupLog.Lines[0].LastIndexOf(' ') + 1)..];
Require(setupCode.Matches(shownCode) && setupCode.Matches($" {shownCode.Replace("-", "").ToLowerInvariant()} "), "the logged setup code is accepted in either case, with or without dashes");
Require(!setupCode.Matches(null) && !setupCode.Matches("") && !setupCode.Matches(shownCode[..^1]) && !setupCode.Matches(shownCode + "0"), "other setup codes are refused");
setupCode.Replace();
Require(!setupCode.Matches(shownCode), "a used setup code stops working");
Console.WriteLine("PASS: administrator, standard-user, ownership, shared-resource, and anonymous authorization checks.");
Console.WriteLine("PASS: forwarded client metadata is consumed only from configured proxy addresses and networks.");
PageMarkupChecks.Run();
PageFileTypeChecks.Run();
RequestGuardChecks.Run();
ImageMetadataChecks.Run();
CalendarScheduleChecks.Run();
RoutineChecks.Run();

static bool Rejects(Action action)
{
    try { action(); return false; }
    catch (InvalidOperationException) { return true; }
}

static void Require(bool condition, string check)
{
    if (!condition)
    {
        throw new InvalidOperationException($"Authorization check failed: {check}.");
    }
}

internal sealed class RecordingLogger : ILogger<SetupCode>
{
    public List<string> Lines { get; } = [];
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel logLevel) => true;
    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => Lines.Add(formatter(state, exception));
}
