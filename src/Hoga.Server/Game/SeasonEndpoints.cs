using Microsoft.EntityFrameworkCore;

namespace Hoga.Server;

internal static class SeasonEndpoints
{
    internal static void MapSeasons(this WebApplication app)
    {
        var seasons = app.MapGroup("/api/seasons");
        seasons.MapGet("", async (HttpContext c, MarketDb db) =>
        {
            c.Response.Headers.CacheControl = "no-store";
            return Results.Ok(await db.SeasonResults.Select(e => e.Season).Distinct().OrderDescending()
                .Take(SeasonRules.HistoryLimit).ToArrayAsync(c.RequestAborted));
        });
        seasons.MapGet("/current", async (HttpContext c, SeasonBoard board) =>
        {
            var snapshot = await board.Current(c.RequestAborted);
            return View(c, snapshot.Week, snapshot.UpdatedAtUtc, snapshot.Entries);
        });
        seasons.MapGet("/{season}", async (string season, HttpContext c, MarketDb db) =>
        {
            if (!SeasonWeek.TryId(season, out var week)) return Members.Error(404, "NotFound");
            var mine = Members.Id(c);
            var rows = await db.SeasonResults.AsNoTracking().Where(e => e.Season == season &&
                (e.Rank <= SeasonRules.BoardLimit || e.MemberId == mine)).OrderBy(e => e.Rank).ToArrayAsync(c.RequestAborted);
            return rows.Length == 0 ? Members.Error(404, "NotFound") :
                View(c, week, DateTime.SpecifyKind(rows[0].EndedAtUtc, DateTimeKind.Utc), rows);
        });
        app.MapGet("/api/me/summary", async (HttpContext c, SeasonBoard board, MarketDb db) =>
        {
            c.Response.Headers.CacheControl = "no-store";
            if (Members.Id(c) is not { } id) return Members.Error(401, "Unauthorized");
            var snapshot = await board.Current(c.RequestAborted);
            var mine = snapshot.Entries.FirstOrDefault(e => e.MemberId == id);
            var points = mine?.Points ?? 0;
            return Results.Ok(new { season = snapshot.Week.Id, tier = Tiers.For(points).Code, seasonPoints = points,
                seasonRank = mine?.Rank, nextTierAt = Tiers.NextAt(points),
                lastRound = await board.LastRound(db, id, snapshot.Generation, c.RequestAborted) });
        });
    }

    private static IResult View(HttpContext c, SeasonWeek week, DateTime updatedAtUtc, SeasonResult[] records)
    {
        c.Response.Headers.CacheControl = "no-store";
        var mine = Members.Id(c) is { } id ? records.FirstOrDefault(e => e.MemberId == id) : null;
        return Results.Ok(new
        {
            season = week.Id, week.StartsRound, week.EndsRound, updatedAtUtc,
            entries = records.Take(SeasonRules.BoardLimit).Select(e => new { e.Rank, e.Nickname, e.Points, e.Rounds, e.BestRound, e.Tier }),
            me = mine is null ? null : new { mine.Rank, mine.Points, mine.Rounds, mine.BestRound, mine.Tier, nextTierAt = Tiers.NextAt(mine.Points) }
        });
    }
}
