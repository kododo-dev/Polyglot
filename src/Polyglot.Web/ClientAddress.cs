using System.Net;
using System.Net.Sockets;

namespace Kododo.Polyglot.Web;

/// <summary>The client address as the sign-in and API rate limits count it.</summary>
public static class ClientAddress
{
    /// <summary>
    /// The partition of <paramref name="address"/>: an IPv4 address on its own (also when it comes as an IPv4-mapped
    /// IPv6 address, <c>::ffff:203.0.113.7</c>), and an IPv6 address by its /64 network, since one client usually
    /// gets a whole /64 and could otherwise pick a new address for every request.
    /// </summary>
    public static string PartitionKey(IPAddress? address)
    {
        if (address is null)
            return "unknown";

        if (address.IsIPv4MappedToIPv6)
            address = address.MapToIPv4();

        if (address.AddressFamily != AddressFamily.InterNetworkV6)
            return address.ToString();

        var bytes = address.GetAddressBytes();
        Array.Clear(bytes, 8, 8);
        return new IPAddress(bytes) + "/64";
    }
}
