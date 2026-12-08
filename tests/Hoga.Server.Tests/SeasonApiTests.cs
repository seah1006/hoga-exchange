using System.Net;
using System.Text.Json;
using System.Net.Http.Json;
using Hoga.Engine;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Hoga.Server.Tests;

public sealed partial class MarketTests
{
    [Fact]
    public async Task SeasonApiFiltersAndCachesAggregateAndReturnsPrivateSummary()
    {
        using var fixture = new MarketFactory(frozen: true, isolateJournal: true);
        fixture.Clock.AddMilliseconds(3 * 86_400_000L); // Saturday in Seoul.
        using var app = fixture.WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, config) =>
            config.AddInMemoryCollection(new Dictionary<string, string?> { ["Game:SeasonStartRound"] = "2026-11-25" })));
        using var client = await TradingClient(app);
        using var anonymous = app.CreateClient();
        var market = app.Services.GetRequiredService<MarketLoop>();
        var board = app.Services.GetRequiredService<SeasonBoard>();
        var live = await market.Ranking(default);
        Assert.Equal("2026-11-28", live.Round);
        string mine;
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MarketDb>();
            mine = (await db.Users.SingleAsync()).Id;
            db.Users.AddRange(SeasonMember("u-demo-01"), SeasonMember("db-demo", demo: true), SeasonMember("no-trade"));
            var end = fixture.Clock.GetUtcNow().UtcDateTime;
            db.Rounds.AddRange(
                SeasonRound("too-old", "2026-11-24", end.AddDays(-3), (mine, 90, 0, 1)),
                SeasonRound("first", "2026-11-25", end.AddDays(-2), (mine, 13, 0, 1), ("u-demo-01", 90, 0, 1),
                    ("db-demo", 90, 0, 1), ("no-trade", 90, 0, 0), ("missing-member", 90, 0, 1)),
                SeasonRound("second", "2026-11-26", end.AddDays(-1), (mine, 29, 5, 1)),
                SeasonRound("retry", "2026-11-26", end.AddHours(-2), (mine, 31, 0, 1)),
                SeasonRound("latest", "2026-11-27", end.AddHours(-1), (mine, 15, 5, 1)),
                SeasonRound(live.Generation, live.Round, end, (mine, 99, 0, 1)));
            await db.SaveChangesAsync();
        }

        var simultaneous = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Get(anonymous, "/api/seasons/current")));
        Assert.Equal(1, board.CurrentLoads);
        var publicBoard = simultaneous[0];
        SeasonFields(publicBoard, "season", "startsRound", "endsRound", "updatedAtUtc", "entries", "me");
        Assert.Equal("2026-W48", publicBoard.GetProperty("season").GetString());
        Assert.Equal(JsonValueKind.Null, publicBoard.GetProperty("me").ValueKind);
        var row = Assert.Single(publicBoard.GetProperty("entries").EnumerateArray());
        SeasonFields(row, "rank", "nickname", "points", "rounds", "bestRound", "tier");
        Assert.Equal(67, row.GetProperty("points").GetInt32());
        Assert.Equal(3, row.GetProperty("rounds").GetInt32());
        Assert.Equal(34, row.GetProperty("bestRound").GetInt32());
        var current = await Get(client, "/api/seasons/current");
        var personal = current.GetProperty("me");
        SeasonFields(personal, "rank", "points", "rounds", "bestRound", "tier", "nextTierAt");
        Assert.Equal(130, personal.GetProperty("nextTierAt").GetInt32());
        Assert.Equal(1, board.CurrentLoads);
        Assert.DoesNotContain(mine, current.GetRawText(), StringComparison.Ordinal);

        using var unauthorized = await anonymous.GetAsync("/api/me/summary");
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
        var summary = await Get(client, "/api/me/summary");
        SeasonFields(summary, "season", "tier", "seasonPoints", "seasonRank", "nextTierAt", "lastRound");
        var last = summary.GetProperty("lastRound");
        SeasonFields(last, "round", "rank", "returnBp", "roundPoints", "rankBonus", "tierBefore", "tierAfter", "newAchievements");
        Assert.Equal("2026-11-27", last.GetProperty("round").GetString());
        Assert.Equal("coin", last.GetProperty("tierBefore").GetString());
        Assert.Equal("small", last.GetProperty("tierAfter").GetString());
        Assert.Equal(5, last.GetProperty("rankBonus").GetInt32());
        Assert.DoesNotContain(mine, summary.GetRawText(), StringComparison.Ordinal);
        Assert.Empty((await Get(anonymous, "/api/seasons")).EnumerateArray());
        foreach (var season in new[] { "2027-W53", "2026-W48", "2026-W01" })
        {
            using var missing = await anonymous.GetAsync("/api/seasons/" + season);
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
            Assert.Equal("NotFound", (await missing.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
        }

        await SeasonTrade(market, mine);
        fixture.Clock.AddMilliseconds(10_000);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (!(await market.Ranking(timeout.Token)).Entries.Any(e => e.Id == mine))
            await Task.Delay(10, timeout.Token);
        var ranking = await Get(client, "/api/ranking");
        SeasonFields(ranking.GetProperty("me"), "rank", "returnBp", "valuation", "isDemo", "roundPoints", "rankBonus");
        Assert.Equal(20, ranking.GetProperty("me").GetProperty("roundPoints").GetInt32());
        Assert.True(await market.Reset(default));
        var refreshed = await Get(client, "/api/seasons/current");
        Assert.Equal(87, refreshed.GetProperty("me").GetProperty("points").GetInt32());
        Assert.Equal(2, board.CurrentLoads);
        Assert.True(await market.Withdraw(mine, default));
        Assert.Empty((await Get(anonymous, "/api/seasons/current")).GetProperty("entries").EnumerateArray());
    }

    [Fact]
    public async Task LastRoundTierBeforeKeepsEarlierGenerationOnSameDate()
    {
        using var app = new MarketFactory(frozen: true, isolateJournal: true);
        using var client = await TradingClient(app);
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MarketDb>();
            var owner = (await db.Users.SingleAsync()).Id;
            var end = app.Clock.GetUtcNow().UtcDateTime;
            db.Rounds.AddRange(
                SeasonRound("earlier-same-day", "2026-11-24", end.AddHours(-2), (owner, 10, 0, 1)),
                SeasonRound("latest-same-day", "2026-11-24", end.AddHours(-1), (owner, 90, 0, 1)),
                SeasonRound("previous-day", "2026-11-23", end.AddDays(-1), (owner, 45, 0, 1)));
            await db.SaveChangesAsync();
        }
        var last = (await Get(client, "/api/me/summary")).GetProperty("lastRound");
        Assert.Equal("2026-11-24", last.GetProperty("round").GetString());
        Assert.Equal("small", last.GetProperty("tierBefore").GetString()); // 45 + 10 = 55, not 45.
        Assert.Equal("mid", last.GetProperty("tierAfter").GetString()); // 45 + max(10, 90) = 135.
    }

    [Fact]
    public void InvalidSeasonStartConfigurationFailsHostStartup()
    {
        using var fixture = new MarketFactory(frozen: true, isolateJournal: true);
        using var app = fixture.WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, config) =>
            config.AddInMemoryCollection(new Dictionary<string, string?> { ["Game:SeasonStartRound"] = "2026-02-30" })));
        var error = Assert.Throws<OptionsValidationException>(() => app.CreateClient());
        Assert.Contains("Game:SeasonStartRound", error.Message, StringComparison.Ordinal);
    }

    private static void SeasonFields(JsonElement body, params string[] names) =>
        Assert.Equal(names.Order(StringComparer.Ordinal), body.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));

    private static Member SeasonMember(string id, bool demo = false) => new()
    {
        Id = id, Nickname = id, NormalizedNickname = id.ToUpperInvariant(), IsDemo = demo
    };

    private static RoundResult SeasonRound(string generation, string round, DateTime endedAt,
        params (string Id, int Points, int Bonus, int Trades)[] rows) => new()
    {
        Generation = generation, Round = round, EndedAtUtc = endedAt, ValuationPrice = 10_000,
        Entries = rows.Select((r, i) => new RoundEntry(generation, i + 1, r.Id, "round-fixture", 0, 20_000_000,
            r.Trades, r.Points, r.Bonus)).ToList()
    };

    private static async Task SeasonTrade(MarketLoop market, string owner)
    {
        var sell = await market.Place("bot:season-seller", Side.Sell, 10_000, 1, default);
        Assert.True(JsonSerializer.SerializeToElement(sell).GetProperty("accepted").GetBoolean());
        var buy = await market.Place(owner, Side.Buy, 10_000, 1, default);
        Assert.True(JsonSerializer.SerializeToElement(buy).GetProperty("accepted").GetBoolean());
    }
}
