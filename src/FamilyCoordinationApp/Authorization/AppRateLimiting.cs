using System.Globalization;
using System.Net;
using System.Security.Claims;
using System.Threading.RateLimiting;
using FamilyCoordinationApp.Endpoints;
using Microsoft.AspNetCore.RateLimiting;

namespace FamilyCoordinationApp.Authorization;

/// <summary>
/// Named ASP.NET Core rate-limiting policies for sensitive endpoints (ARTEX P0-4).
/// Applied alongside the global limiter configured in <see cref="AppRateLimiting"/>.
/// </summary>
public static class RateLimitPolicies
{
    public const string Auth = "auth";
    public const string Invite = "invite";
    public const string RecipeImport = "recipe-import";
    public const string Upload = "upload";
    public const string CalendarFeed = "calendar-feed";
}

/// <summary>
/// Per-minute ceilings for <see cref="AppRateLimiting"/>, bound from the <c>RateLimiting</c> config section.
/// Production defaults balance normal family usage against brute-force and resource/cost abuse.
/// </summary>
public sealed class RateLimitingOptions
{
    public const string SectionName = "RateLimiting";

    public int ApiPerMinute { get; set; } = 120;
    public int PhotoPerMinute { get; set; } = 600;
    public int McpPerMinute { get; set; } = 150;
    public int AuthPerMinute { get; set; } = 20;
    public int InvitePerMinute { get; set; } = 10;
    public int RecipeImportPerMinute { get; set; } = 10;
    public int UploadPerMinute { get; set; } = 20;
    public int CalendarFeedPerMinute { get; set; } = 30;
}

/// <summary>
/// Central ASP.NET Core rate-limiting registration (ARTEX P0-4).
/// <para><b>Client IP trust:</b> IP partitions read ONLY <see cref="ConnectionInfo.RemoteIpAddress"/>, never raw
/// <c>X-Forwarded-For</c>. <c>UseForwardedHeaders</c> runs first with <c>ForwardLimit = 1</c> and
/// <c>KnownIPNetworks</c> limited to Docker bridge networks and loopback (host nginx → container), so spoofed
/// headers from untrusted peers or leftmost client entries are ignored.</para>
/// <para><b>Partitioning:</b> authenticated routes partition by agent token ID or normalized user identity (falling
/// back to client IP), so one caller's burst does not throttle another member or household. Auth and anonymous
/// endpoints partition by client IP.</para>
/// </summary>
public static class AppRateLimiting
{
    public static IServiceCollection AddAppRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        var limits = new RateLimitingOptions();
        configuration.GetSection(RateLimitingOptions.SectionName).Bind(limits);

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = async (context, cancellationToken) =>
            {
                var http = context.HttpContext;
                http.Response.StatusCode = StatusCodes.Status429TooManyRequests;

                var retrySeconds = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter)
                    ? Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds))
                    : 60;
                http.Response.Headers.RetryAfter = retrySeconds.ToString(CultureInfo.InvariantCulture);

                if (!http.Response.HasStarted)
                {
                    // Non-empty JSON body on every surface: /api gets its standard { message } shape, and
                    // non-/api POST endpoints (e.g. /account/login-google) avoid UseStatusCodePagesWithReExecute
                    // re-executing an empty 429 through the GET-only /not-found page into a 405.
                    await http.Response.WriteAsJsonAsync(
                        new { message = ApiStatusMessages.For(StatusCodes.Status429TooManyRequests) },
                        cancellationToken);
                }
            };

            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(httpContext =>
            {
                var path = httpContext.Request.Path;

                if (path.StartsWithSegments("/health"))
                {
                    return RateLimitPartition.GetNoLimiter("health");
                }

                if (path.StartsWithSegments(AgentAccess.McpPrefix))
                {
                    var mcpLimit = Math.Max(limits.McpPerMinute, limits.ApiPerMinute);
                    return FixedWindow($"mcp:{CallerOrIpKey(httpContext)}", mcpLimit);
                }

                if (path.StartsWithSegments(ApiAwareAuthEvents.ApiPrefix))
                {
                    return FixedWindow($"api:{CallerOrIpKey(httpContext)}", limits.ApiPerMinute);
                }

                // One screen can ask for a photo per recipe, so photos never use up the calls the app needs to work.
                if (path.StartsWithSegments(ApiAwareAuthEvents.UploadsPrefix))
                {
                    return FixedWindow($"photo:{CallerOrIpKey(httpContext)}", limits.PhotoPerMinute);
                }

                if (path.StartsWithSegments("/household") || path.StartsWithSegments("/setup"))
                {
                    return FixedWindow($"onboarding:{ClientIpKey(httpContext)}", limits.AuthPerMinute);
                }

                return RateLimitPartition.GetNoLimiter("static-or-shell");
            });

            options.AddPolicy(RateLimitPolicies.Auth, httpContext =>
                FixedWindow($"auth:{ClientIpKey(httpContext)}", limits.AuthPerMinute));

            options.AddPolicy(RateLimitPolicies.Invite, httpContext =>
                FixedWindow($"invite:{CallerOrIpKey(httpContext)}", limits.InvitePerMinute));

            options.AddPolicy(RateLimitPolicies.RecipeImport, httpContext =>
                FixedWindow($"import:{CallerOrIpKey(httpContext)}", limits.RecipeImportPerMinute));

            options.AddPolicy(RateLimitPolicies.Upload, httpContext =>
                FixedWindow($"upload:{CallerOrIpKey(httpContext)}", limits.UploadPerMinute));

            options.AddPolicy(RateLimitPolicies.CalendarFeed, httpContext =>
                FixedWindow($"calendar:{ClientIpKey(httpContext)}", limits.CalendarFeedPerMinute));
        });

        return services;
    }

    private static RateLimitPartition<string> FixedWindow(string partitionKey, int permitLimit) =>
        RateLimitPartition.GetFixedWindowLimiter(partitionKey, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = Math.Max(1, permitLimit),
            Window = TimeSpan.FromMinutes(1),
            QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
            QueueLimit = 0,
            AutoReplenishment = true,
        });

    internal static string CallerOrIpKey(HttpContext context)
    {
        if (AgentAccess.ReadIdentity(context.User) is { } agent)
        {
            return $"agent:{agent.TokenId}";
        }

        if (context.User.Identity?.IsAuthenticated == true)
        {
            var identity = context.User.FindFirstValue(ClaimTypes.Email)
                ?? context.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? context.User.Identity.Name;
            if (!string.IsNullOrWhiteSpace(identity))
            {
                return $"user:{identity.Trim().ToLowerInvariant()}";
            }
        }

        return $"ip:{ClientIpKey(context)}";
    }

    internal static string ClientIpKey(HttpContext context)
    {
        var remoteIp = context.Connection.RemoteIpAddress;
        if (remoteIp is null)
        {
            return "unknown";
        }

        if (remoteIp.IsIPv4MappedToIPv6)
        {
            remoteIp = remoteIp.MapToIPv4();
        }

        return remoteIp.ToString();
    }
}
