using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.Http;

namespace Platform.Shared.Web;

/// <summary>
/// The network a client's requests are counted by — the one key of every limit and lock kept per client: an IPv4 address
/// alone; an IPv6 address by its /64, the prefix one home or device is given, inside which a client takes any address it
/// likes (counted by the full address, it would get a new budget at will); an IPv4 address carried in IPv6 as the IPv4 one.
/// </summary>
public static class ClientNetworks
{
    /// <summary>The prefix length an IPv6 client is counted by.</summary>
    public const int IPv6PrefixLength = 64;

    /// <summary>
    /// The network of <paramref name="address"/> — <c>203.0.113.7</c>, <c>2001:db8:1:2::/64</c> — or null when the
    /// connection names no address (a test server's without one).
    /// </summary>
    public static string? Of(IPAddress? address)
    {
        if (address is null)
        {
            return null;
        }

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        return address.AddressFamily == AddressFamily.InterNetworkV6
            ? new IPNetwork(PrefixOf(address), IPv6PrefixLength).ToString()
            : address.ToString();
    }

    /// <summary>The network of the client that sent <paramref name="http"/>'s request.</summary>
    /// <exception cref="InvalidOperationException">
    /// When the connection names no client address — a host without a network connection, as a test server may be: a limit
    /// or a lock kept per client network would have nothing to count by, and one key shared by every such request would let
    /// them use each other's budget up or lock each other out.
    /// </exception>
    public static string OfRequest(HttpContext http) =>
        Of(http.Connection.RemoteIpAddress)
        ?? throw new InvalidOperationException(
            "The request names no client address: its limits and locks are kept per client network.");

    /// <summary>The address with every bit past the /64 cleared — the network's own address, as <see cref="IPNetwork"/> takes it.</summary>
    private static IPAddress PrefixOf(IPAddress address)
    {
        var bytes = address.GetAddressBytes();
        Array.Clear(bytes, IPv6PrefixLength / 8, bytes.Length - (IPv6PrefixLength / 8));
        return new IPAddress(bytes);
    }
}
