using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.HttpOverrides;

var ownerId = Guid.NewGuid();
var strangerId = Guid.NewGuid();
var administrator = new AuthSession("a", "a", "a", "admin@example.test", "administrator", ownerId);
var standardUser = new AuthSession("b", "b", "b", "user@example.test", "standard", strangerId);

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
Console.WriteLine("PASS: administrator, standard-user, ownership, shared-resource, and anonymous authorization checks.");
Console.WriteLine("PASS: forwarded client metadata is consumed only from configured proxy addresses and networks.");
PageMarkupChecks.Run();
PageFileTypeChecks.Run();
RequestGuardChecks.Run();
ImageMetadataChecks.Run();
CalendarScheduleChecks.Run();
RoutineChecks.Run();

static void Require(bool condition, string check)
{
    if (!condition) throw new InvalidOperationException($"Authorization check failed: {check}.");
}
