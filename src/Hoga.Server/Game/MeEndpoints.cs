using Microsoft.EntityFrameworkCore;

namespace Hoga.Server;

internal static class MeEndpoints
{
    internal static void MapMe(this WebApplication app)
    {
        var me = app.MapGroup("/api/me");
        me.MapGet("/achievements", async (HttpContext c, MarketDb db, MarketLoop market) =>
        {
            if (!Authorized(c, out var id)) return Members.Error(401, "Unauthorized");
            var generation = (await market.Ranking(c.RequestAborted)).Generation;
            var rows = await db.Achievements.AsNoTracking().Where(a => a.MemberId == id &&
                    !db.Rounds.Any(r => r.Generation == generation && r.Round == a.Round && r.EndedAtUtc == a.AchievedAtUtc))
                .OrderBy(a => a.AchievedAtUtc).ThenBy(a => a.Code)
                .Select(a => new { a.Code, a.Round, a.AchievedAtUtc }).ToArrayAsync(c.RequestAborted);
            return Results.Ok(rows.Select(a => new { a.Code, a.Round, AchievedAtUtc = DateTime.SpecifyKind(a.AchievedAtUtc, DateTimeKind.Utc) }));
        });
        me.MapGet("/rounds", async (HttpContext c, MarketDb db, MarketLoop market) =>
        {
            if (!Authorized(c, out var id)) return Members.Error(401, "Unauthorized");
            var generation = (await market.Ranking(c.RequestAborted)).Generation;
            var owned = from round in db.Rounds.AsNoTracking()
                        where round.Generation != generation
                        from entry in round.Entries
                        where entry.MemberId == id
                        select new { round.Round, round.EndedAtUtc, round.Generation, entry.Rank, entry.ReturnBp,
                            entry.RoundPoints, entry.RankBonus, entry.TradeCount };
            var recent = owned.Select(r => r.Round).Distinct().OrderDescending().Take(HistoryLimit);
            var rows = await owned.Where(r => recent.Contains(r.Round)).OrderByDescending(r => r.Round)
                .ThenByDescending(r => r.RoundPoints + r.RankBonus).ThenByDescending(r => r.EndedAtUtc)
                .ThenByDescending(r => r.Generation).ToArrayAsync(c.RequestAborted);
            return Results.Ok(rows.DistinctBy(r => r.Round)
                .Select(r => new { r.Round, r.Rank, r.ReturnBp, r.RoundPoints, r.RankBonus, r.TradeCount }));
        });
        me.MapGet("/seasons", async (HttpContext c, MarketDb db) =>
        {
            if (!Authorized(c, out var id)) return Members.Error(401, "Unauthorized");
            return Results.Ok(await db.SeasonResults.AsNoTracking().Where(r => r.MemberId == id).OrderByDescending(r => r.Season)
                .Select(r => new { r.Season, r.Rank, r.Points, r.Tier }).ToArrayAsync(c.RequestAborted));
        });
    }

    private const int HistoryLimit = 30; // 임의 지정: TASK-G04

    private static bool Authorized(HttpContext c, out string id)
    {
        c.Response.Headers.CacheControl = "no-store";
        id = Members.Id(c) ?? "";
        return id.Length != 0;
    }
}
