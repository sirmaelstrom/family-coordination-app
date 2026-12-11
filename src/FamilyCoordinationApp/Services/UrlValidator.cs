using System.Net;
using System.Net.Sockets;
using FamilyCoordinationApp.Services.AgentAccess;

namespace FamilyCoordinationApp.Services;

public interface IUrlValidator
{
    /// <summary>
    /// Validates URL is safe to fetch (not localhost, private IP, or non-http(s) scheme).
    /// </summary>
    bool IsUrlSafe(string url);

    /// <summary>
    /// Validates URL and returns error message if invalid.
    /// </summary>
    (bool IsValid, string? ErrorMessage) ValidateUrl(string url);
}

public class UrlValidator : IUrlValidator
{
    private static readonly HashSet<string> AllowedSchemes = new(StringComparer.OrdinalIgnoreCase) { "http", "https" };
    private const string InternalNetworkError = "URLs pointing to internal networks are not allowed";

    public bool IsUrlSafe(string url)
    {
        return ValidateUrl(url).IsValid;
    }

    public (bool IsValid, string? ErrorMessage) ValidateUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return (false, "URL cannot be empty");

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return (false, "Invalid URL format");

        // Only allow http/https
        if (!AllowedSchemes.Contains(uri.Scheme))
            return (false, $"URL scheme '{uri.Scheme}' is not allowed. Use http or https.");

        if (IsInternalHostname(uri.IdnHost))
            return (false, InternalNetworkError);

        if (uri.HostNameType is UriHostNameType.IPv4 or UriHostNameType.IPv6
            && IPAddress.TryParse(uri.IdnHost.Trim('[', ']'), out var literalAddress))
        {
            return IsPrivateOrLocalAddress(literalAddress)
                ? (false, InternalNetworkError)
                : (true, null);
        }

        // Resolve DNS to check IP addresses
        try
        {
            var addresses = Dns.GetHostAddresses(uri.Host);
            if (addresses.Length == 0)
                return (false, "Could not resolve hostname");

            foreach (var addr in addresses)
            {
                if (IsPrivateOrLocalAddress(addr))
                    return (false, InternalNetworkError);
            }
        }
        catch (SocketException)
        {
            return (false, "Could not resolve hostname");
        }

        return (true, null);
    }

    private static bool IsInternalHostname(string host) =>
        host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
        || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)
        || host.EndsWith(".internal", StringComparison.OrdinalIgnoreCase)
        || host.EndsWith(".local", StringComparison.OrdinalIgnoreCase);

    private static bool IsPrivateOrLocalAddress(IPAddress address) =>
        !SafeRecipeFetcher.IsPublic(address);
}
