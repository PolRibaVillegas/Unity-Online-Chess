using System.Net;
using System.Net.Sockets;

namespace Chess.Server.Networking;

/// <summary>
/// The network address of a client. Behind a proxy on this machine it is the one the proxy reports,
/// because <see cref="ServerApp"/> reads the forwarded headers first.
/// </summary>
public static class ClientAddress
{
    private const int NetworkBytes = 8;

    /// <summary>The address as text, for logs and emails.</summary>
    public static string Text(IPAddress? address) => address == null ? "unknown" : Plain(address).ToString();

    /// <summary>
    /// What limits per address count by. One home usually gets a whole /64 block of IPv6 addresses and
    /// can use any of them, so the block counts as one address.
    /// </summary>
    public static string LimitKey(IPAddress? address)
    {
        if (address == null) return "unknown";

        IPAddress plain = Plain(address);
        if (plain.AddressFamily != AddressFamily.InterNetworkV6) return plain.ToString();

        byte[] bytes = plain.GetAddressBytes();
        Array.Clear(bytes, NetworkBytes, bytes.Length - NetworkBytes);
        return new IPAddress(bytes) + "/64";
    }

    // An IPv4 client can show up as an IPv6 address such as ::ffff:192.0.2.1.
    private static IPAddress Plain(IPAddress address) => address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
}
