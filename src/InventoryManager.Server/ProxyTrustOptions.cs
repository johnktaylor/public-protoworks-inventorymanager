using System.Globalization;
using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.Builder;

namespace InventoryManager.Server;

/// <summary>
/// Opt-in reverse-proxy trust configuration for <c>X-Forwarded-For</c> and
/// <c>X-Forwarded-Proto</c>. Only connections arriving from a listed proxy IP
/// or CIDR network have their forwarded headers applied; headers from every
/// other peer are ignored so untrusted clients cannot spoof their IP address
/// for rate limiting or spoof HTTPS for cookies and HSTS.
/// </summary>
public sealed class ProxyTrustOptions : IEquatable<ProxyTrustOptions>
{
    public const int DefaultForwardLimit = 1;
    public const int MinForwardLimit = 1;
    public const int MaxForwardLimit = 10;

    private static readonly byte[] _ipv4MappedPrefixBytes = IPAddress.Any.MapToIPv6().GetAddressBytes();

    public ProxyTrustOptions(
        IReadOnlyList<IPAddress> knownProxies,
        IReadOnlyList<IPNetwork> knownNetworks,
        int forwardLimit = DefaultForwardLimit)
    {
        ArgumentNullException.ThrowIfNull(knownProxies);
        ArgumentNullException.ThrowIfNull(knownNetworks);

        if (forwardLimit is < MinForwardLimit or > MaxForwardLimit)
        {
            throw new ArgumentOutOfRangeException(
                nameof(forwardLimit),
                $"Proxy hop limit must be between {MinForwardLimit} and {MaxForwardLimit}.");
        }

        List<IPAddress> normalizedProxies = [];
        foreach (IPAddress proxy in knownProxies)
        {
            ArgumentNullException.ThrowIfNull(proxy);
            IPAddress normalized = NormalizeAddress(proxy);

            if (normalized.Equals(IPAddress.Any) || normalized.Equals(IPAddress.IPv6Any))
            {
                throw new ArgumentException(
                    $"Unspecified address '{proxy}' cannot be trusted as a proxy.",
                    nameof(knownProxies));
            }

            if (!normalizedProxies.Contains(normalized))
            {
                normalizedProxies.Add(normalized);
            }
        }

        List<IPNetwork> normalizedNetworks = [];
        foreach (IPNetwork rawNetwork in knownNetworks)
        {
            IPNetwork network = NormalizeNetwork(rawNetwork);
            if (network.PrefixLength <= 0 || SpansAllIPv4MappedAddresses(network))
            {
                throw new ArgumentException(
                    $"Wildcard network '{rawNetwork}' cannot be trusted as a proxy.",
                    nameof(knownNetworks));
            }

            if (!normalizedNetworks.Contains(network))
            {
                normalizedNetworks.Add(network);
            }
        }

        if (normalizedProxies.Count == 0 && normalizedNetworks.Count == 0)
        {
            throw new ArgumentException(
                "At least one trusted proxy IP address or CIDR network must be specified.");
        }

        KnownProxies = normalizedProxies.AsReadOnly();
        KnownNetworks = normalizedNetworks.AsReadOnly();
        ForwardLimit = forwardLimit;
    }

    public IReadOnlyList<IPAddress> KnownProxies { get; }

    public IReadOnlyList<IPNetwork> KnownNetworks { get; }

    public int ForwardLimit { get; }

    /// <summary>Trusts loopback reverse proxies (<c>127.0.0.1</c> and <c>::1</c>).</summary>
    public static ProxyTrustOptions Loopback(int forwardLimit = DefaultForwardLimit) =>
        new([IPAddress.Loopback, IPAddress.IPv6Loopback], [], forwardLimit);

    /// <summary>
    /// Parses a sequence of proxy entries. Each entry may be <c>loopback</c>, a
    /// single IPv4/IPv6 address, or a CIDR range (e.g. <c>172.17.0.0/16</c>).
    /// Comma-separated values within a single entry are also accepted.
    /// </summary>
    public static ProxyTrustOptions Parse(
        IEnumerable<string> entries,
        int forwardLimit = DefaultForwardLimit)
    {
        ArgumentNullException.ThrowIfNull(entries);

        List<IPAddress> proxies = [];
        List<IPNetwork> networks = [];

        foreach (string rawEntry in entries)
        {
            if (string.IsNullOrWhiteSpace(rawEntry))
            {
                throw new ArgumentException("Trusted proxy value cannot be empty.");
            }

            string[] tokens = rawEntry.Split(',', StringSplitOptions.TrimEntries);
            foreach (string token in tokens)
            {
                if (string.IsNullOrEmpty(token))
                {
                    throw new ArgumentException(
                        $"Trusted proxy value '{rawEntry}' contains an empty item.");
                }

                if (string.Equals(token, "loopback", StringComparison.OrdinalIgnoreCase))
                {
                    proxies.Add(IPAddress.Loopback);
                    proxies.Add(IPAddress.IPv6Loopback);
                    continue;
                }

                if (token.Contains('/', StringComparison.Ordinal))
                {
                    string[] parts = token.Split('/');
                    if (parts.Length != 2 ||
                        !IPAddress.TryParse(parts[0], out IPAddress? rawAddress) ||
                        !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int prefixLength))
                    {
                        throw new ArgumentException(
                            $"Invalid trusted proxy CIDR network '{token}'. Use canonical CIDR notation (for example, 172.17.0.0/16).");
                    }

                    int maxPrefixLength = rawAddress.AddressFamily == AddressFamily.InterNetwork ? 32 : 128;
                    if (prefixLength > maxPrefixLength)
                    {
                        throw new ArgumentException(
                            $"Invalid trusted proxy CIDR network '{token}'. Use canonical CIDR notation (for example, 172.17.0.0/16).");
                    }

                    if (prefixLength <= 0)
                    {
                        throw new ArgumentException(
                            $"Wildcard network '{token}' cannot be trusted as a proxy. Specify an explicit proxy IP or subnet.");
                    }

                    if (HasNonZeroHostBits(rawAddress, prefixLength))
                    {
                        throw new ArgumentException(
                            $"Invalid trusted proxy CIDR network '{token}'. Host bits must be zero (for example, 192.168.1.0/24).");
                    }

                    IPNetwork network = NormalizeNetwork(new IPNetwork(rawAddress, prefixLength));
                    if (network.PrefixLength <= 0 || SpansAllIPv4MappedAddresses(network))
                    {
                        throw new ArgumentException(
                            $"Wildcard network '{token}' cannot be trusted as a proxy. Specify an explicit proxy IP or subnet.");
                    }

                    networks.Add(network);
                    continue;
                }

                if (!IPAddress.TryParse(token, out IPAddress? address))
                {
                    throw new ArgumentException(
                        $"Invalid trusted proxy address '{token}'. Specify 'loopback', an IP address, or a CIDR network.");
                }

                IPAddress normalized = NormalizeAddress(address);
                if (normalized.Equals(IPAddress.Any) || normalized.Equals(IPAddress.IPv6Any))
                {
                    throw new ArgumentException(
                        $"Unspecified address '{token}' cannot be trusted as a proxy. Specify an explicit proxy IP or subnet.");
                }

                proxies.Add(normalized);
            }
        }

        return new ProxyTrustOptions(proxies, networks, forwardLimit);
    }

    internal ForwardedHeadersOptions ToForwardedHeadersOptions()
    {
        ForwardedHeadersOptions options = new()
        {
            ForwardedHeaders =
                Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedFor |
                Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedProto,
            ForwardLimit = ForwardLimit,
        };

        // ASP.NET Core seeds loopback by default; clear both collections so
        // only the explicitly configured proxies and networks are trusted.
        options.KnownProxies.Clear();
        options.KnownIPNetworks.Clear();

        foreach (IPAddress proxy in KnownProxies)
        {
            options.KnownProxies.Add(proxy);
        }

        foreach (IPNetwork network in KnownNetworks)
        {
            options.KnownIPNetworks.Add(network);
        }

        return options;
    }

    public bool Equals(ProxyTrustOptions? other)
    {
        if (ReferenceEquals(this, other))
        {
            return true;
        }

        if (other is null || ForwardLimit != other.ForwardLimit)
        {
            return false;
        }

        return KnownProxies.Count == other.KnownProxies.Count &&
               KnownNetworks.Count == other.KnownNetworks.Count &&
               KnownProxies.All(other.KnownProxies.Contains) &&
               KnownNetworks.All(other.KnownNetworks.Contains);
    }

    public override bool Equals(object? obj) => Equals(obj as ProxyTrustOptions);

    public override int GetHashCode()
    {
        int proxiesHash = 0;
        foreach (IPAddress proxy in KnownProxies)
        {
            proxiesHash ^= proxy.GetHashCode();
        }

        int networksHash = 0;
        foreach (IPNetwork network in KnownNetworks)
        {
            networksHash ^= network.GetHashCode();
        }

        return HashCode.Combine(
            ForwardLimit,
            KnownProxies.Count,
            KnownNetworks.Count,
            proxiesHash,
            networksHash);
    }

    public string FormatSummary()
    {
        IEnumerable<string> items = KnownProxies
            .Select(address => address.ToString())
            .Concat(KnownNetworks.Select(network => network.ToString()));

        return $"{string.Join(", ", items)} (max hops: {ForwardLimit})";
    }

    private static IPAddress NormalizeAddress(IPAddress address) =>
        address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;

    private static IPNetwork NormalizeNetwork(IPNetwork network) =>
        network.BaseAddress.IsIPv4MappedToIPv6 && network.PrefixLength >= 96
            ? new IPNetwork(network.BaseAddress.MapToIPv4(), network.PrefixLength - 96)
            : network;

    private static bool SpansAllIPv4MappedAddresses(IPNetwork network)
    {
        if (network.BaseAddress.AddressFamily != AddressFamily.InterNetworkV6 ||
            network.PrefixLength > 96)
        {
            return false;
        }

        // Compare prefix bits directly because IPNetwork.Contains treats
        // IPv4-mapped IPv6 addresses specially and does not match them against
        // broader IPv6 prefixes such as ::/80.
        byte[] networkBytes = network.BaseAddress.GetAddressBytes();
        int fullBytes = network.PrefixLength / 8;
        int remainingBits = network.PrefixLength % 8;

        for (int index = 0; index < fullBytes; index++)
        {
            if (networkBytes[index] != _ipv4MappedPrefixBytes[index])
            {
                return false;
            }
        }

        if (remainingBits > 0)
        {
            byte prefixMask = (byte)(0xFF << (8 - remainingBits));
            if ((networkBytes[fullBytes] & prefixMask) != (_ipv4MappedPrefixBytes[fullBytes] & prefixMask))
            {
                return false;
            }
        }

        return true;
    }

    private static bool HasNonZeroHostBits(IPAddress address, int prefixLength)
    {
        byte[] bytes = address.GetAddressBytes();
        int fullBytes = prefixLength / 8;
        int remainingBits = prefixLength % 8;

        if (fullBytes < bytes.Length && remainingBits > 0)
        {
            byte hostMask = (byte)(0xFF >> remainingBits);
            if ((bytes[fullBytes] & hostMask) != 0)
            {
                return true;
            }

            fullBytes++;
        }

        for (int index = fullBytes; index < bytes.Length; index++)
        {
            if (bytes[index] != 0)
            {
                return true;
            }
        }

        return false;
    }
}
