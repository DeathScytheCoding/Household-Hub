using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.HttpOverrides;

public sealed class TrustedProxySettings
{
    private TrustedProxySettings(IReadOnlyList<IPAddress> addresses, IReadOnlyList<System.Net.IPNetwork> networks)
    {
        Addresses = addresses;
        Networks = networks;
    }

    public IReadOnlyList<IPAddress> Addresses { get; }
    public IReadOnlyList<System.Net.IPNetwork> Networks { get; }
    public bool HasTrustedProxies => Addresses.Count > 0 || Networks.Count > 0;

    public static TrustedProxySettings Parse(string? addresses, string? cidrs)
    {
        var parsedAddresses = Split(addresses).Select(IPAddress.Parse).ToArray();
        var parsedNetworks = Split(cidrs).Select(System.Net.IPNetwork.Parse).ToArray();
        return new TrustedProxySettings(parsedAddresses, parsedNetworks);
    }

    public void Configure(ForwardedHeadersOptions options)
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        options.ForwardLimit = 1;
        options.RequireHeaderSymmetry = true;
        options.KnownProxies.Clear();
        options.KnownIPNetworks.Clear();
        foreach (var address in Addresses) options.KnownProxies.Add(address);
        foreach (var network in Networks) options.KnownIPNetworks.Add(network);
    }

    private static IEnumerable<string> Split(string? value) => string.IsNullOrWhiteSpace(value)
        ? []
        : value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
}
