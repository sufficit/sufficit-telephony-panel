using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace Sufficit.Telephony.Panel.Hosting;

/// <summary>Per-address ceilings for the endpoints that answer anonymous callers.</summary>
public static class PanelRateLimits
{
    public static IServiceCollection AddPanelRateLimits(this IServiceCollection source) => source.AddRateLimiter(o =>
    {
        o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
        // Pairing is a manual step: a display asks for a code and staff post one pairing. Thirty per minute per
        // address leaves room for a room full of displays behind one NAT and stops code or enrollment guessing.
        o.AddPolicy(DisplayEndpoints.RateLimit, ctx => RateLimitPartition.GetFixedWindowLimiter(
            ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    });
}
