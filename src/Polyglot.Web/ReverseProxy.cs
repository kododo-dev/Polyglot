using System.Net;
using Microsoft.AspNetCore.HttpOverrides;

namespace Kododo.Polyglot.Web;

/// <summary>
/// Trusts <c>X-Forwarded-For</c> and <c>X-Forwarded-Proto</c> only from the reverse proxies named in
/// <see cref="PolyglotOptions.TrustedProxies"/>. Without them the headers are ignored, so a client cannot choose the
/// address that the sign-in and API rate limits count.
/// </summary>
public static class ReverseProxy
{
    /// <summary>
    /// Fills <paramref name="options"/> from a comma-separated list of addresses (<c>10.0.0.5</c>) and networks
    /// (<c>172.16.0.0/12</c>). Returns <c>false</c> when the list is empty. Throws for an entry that is neither.
    /// </summary>
    public static bool TryConfigure(ForwardedHeadersOptions options, string? trustedProxies)
    {
        var entries = (trustedProxies ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (entries.Length == 0)
            return false;

        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        // Only the configured proxies, not the loopback defaults: in a container the proxy is never loopback.
        options.KnownProxies.Clear();
        options.KnownIPNetworks.Clear();

        foreach (var entry in entries)
        {
            if (entry.Contains('/'))
            {
                if (!System.Net.IPNetwork.TryParse(entry, out var network))
                    throw new InvalidOperationException($"Polyglot__TrustedProxies: '{entry}' is not a network such as 172.16.0.0/12.");
                options.KnownIPNetworks.Add(network);
            }
            else if (IPAddress.TryParse(entry, out var address))
            {
                options.KnownProxies.Add(address);
            }
            else
            {
                throw new InvalidOperationException($"Polyglot__TrustedProxies: '{entry}' is not an IP address or a network.");
            }
        }

        return true;
    }

    /// <summary>
    /// Whether <paramref name="address"/> is one of the trusted proxies of <paramref name="options"/>, as filled by
    /// <see cref="TryConfigure"/>. An IPv4-mapped IPv6 address counts as its IPv4 address.
    /// </summary>
    public static bool IsTrusted(ForwardedHeadersOptions options, IPAddress? address)
    {
        if (address is null)
            return false;
        if (address.IsIPv4MappedToIPv6)
            address = address.MapToIPv4();

        return options.KnownProxies.Any(p => (p.IsIPv4MappedToIPv6 ? p.MapToIPv4() : p).Equals(address))
            || options.KnownIPNetworks.Any(n => n.Contains(address));
    }
}

/// <summary>
/// Logs a warning, once, when a request carries <c>X-Forwarded-*</c> headers from an address that is not a trusted
/// proxy. Such headers are ignored, so behind a reverse proxy that is not in <see cref="PolyglotOptions.TrustedProxies"/>
/// every client shares the proxy's address in the rate limits.
/// </summary>
public sealed class UntrustedForwardedHeadersWarning(ForwardedHeadersOptions options, bool behindProxy, ILogger logger)
{
    private int _warned;

    public void Check(HttpContext context)
    {
        if (Volatile.Read(ref _warned) != 0)
            return;

        var headers = context.Request.Headers;
        if (!headers.ContainsKey(ForwardedHeadersDefaults.XForwardedForHeaderName)
            && !headers.ContainsKey(ForwardedHeadersDefaults.XForwardedProtoHeaderName)
            && !headers.ContainsKey(ForwardedHeadersDefaults.XForwardedHostHeaderName))
            return;

        var address = context.Connection.RemoteIpAddress;
        if (behindProxy && ReverseProxy.IsTrusted(options, address))
            return;

        if (Interlocked.Exchange(ref _warned, 1) != 0)
            return;

        logger.LogWarning(
            "A request from {Address} carries X-Forwarded-* headers, but that address is not in Polyglot__TrustedProxies, " +
            "so the headers are ignored and the rate limits count the proxy's address for every client. If a reverse proxy " +
            "runs in front of Polyglot, add its address or network to Polyglot__TrustedProxies. This is logged once.",
            address?.ToString() ?? "unknown");
    }
}
