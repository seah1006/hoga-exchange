using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace Hoga.Server.Operations;

internal static class OpsDashboardRegistration
{
    private const string Policy = "ops-dashboard";

    internal static void AddOpsDashboard(this WebApplicationBuilder builder)
    {
        builder.Services.AddSingleton<IOpsDemoState>(sp => sp.GetRequiredService<MarketLoop>());
        builder.Services.AddSingleton<OpsSampler>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<OpsSampler>());
        builder.Services.Configure<RateLimiterOptions>(options => options.AddPolicy(Policy, context =>
        {
            var ip = context.Connection.RemoteIpAddress;
            if (ip?.IsIPv4MappedToIPv6 == true) ip = ip.MapToIPv4();
            return RateLimitPartition.GetFixedWindowLimiter(ip?.ToString() ?? "unknown", _ => new()
            {
                PermitLimit = 120, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 // 임의 지정
            });
        }));
    }

    internal static void MapOpsDashboard(this WebApplication app) => app.MapGet("/api/admin/ops",
        async Task<IResult> (HttpContext context, OpsSampler sampler, CancellationToken stop) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            return await sampler.Latest(stop) is { } summary ? Results.Ok(summary) : Members.Error(503, "ServiceUnavailable");
        }).RequireRateLimiting(Policy).AddEndpointFilter(Members.AdminFilter);
}
