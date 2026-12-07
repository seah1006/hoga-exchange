using System.Text.Json;
using System.Text.Json.Serialization;
using Hoga.Server.Operations;
using Microsoft.Extensions.Options;

namespace Hoga.Server;

internal static class DemoEndpoints
{
    internal static void MapDemo(this WebApplication app)
    {
        // Do not register the v0.7 routes when the capability is off; this also returns 404 before auth/body binding.
        if (!app.Services.GetRequiredService<IOptions<MarketOptions>>().Value.DemoTools) return;
        var admin = app.MapGroup("/api/admin").RequireRateLimiting("admin").AddEndpointFilter(Members.AdminFilter);
        admin.MapGet("/demo", (HttpContext context, MarketLoop market) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            return Results.Ok(market.DemoState);
        });
        admin.MapPost("/demo/speed", async Task<IResult> (HttpContext context, MarketLoop market) =>
        {
            var input = await Read<SpeedRequest>(context);
            return input?.Speed is int speed && DemoStateView.Speeds.Contains(speed)
                ? Results.Ok(await market.SetSpeed(speed, context.RequestAborted)) : Results.BadRequest(new { error = "InvalidSpeed", message = "1·10·30 중에서 배속을 선택해 주세요." });
        });
        admin.MapPost("/demo/participants", async Task<IResult> (HttpContext context, MarketLoop market) =>
        {
            var input = await Read<ParticipantsRequest>(context);
            return input?.Enabled is bool enabled
                ? Results.Ok(await market.SetParticipants(enabled, context.RequestAborted)) : Members.Error(400, "BadRequest");
        });
        admin.MapPost("/backup", async Task<IResult> (BackupService backup, TimeProvider time, CancellationToken stop) =>
        {
            var file = await backup.RunOnce(time.GetUtcNow(), stop);
            return file is null ? Members.Error(503, "ServiceUnavailable") :
                Results.Ok(new { ok = true, completedAtUtc = time.GetUtcNow(), files = new[] { file } });
        });
    }

    private static async Task<T?> Read<T>(HttpContext context) where T : class
    {
        if (!context.Request.HasJsonContentType()) return null;
        try { return await context.Request.ReadFromJsonAsync<T>(context.RequestAborted); }
        catch (JsonException) { return null; }
        catch (BadHttpRequestException) { return null; }
    }

    private sealed record SpeedRequest([property: JsonNumberHandling(JsonNumberHandling.Strict)] int? Speed);
    private sealed record ParticipantsRequest(bool? Enabled);
}
