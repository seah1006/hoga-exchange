using System.Net;
using System.Text.Json;
using Hoga.Engine;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Hoga.Server.Tests;

public sealed partial class MarketTests
{
    [Theory]
    [InlineData(9_000, 1, true)]
    [InlineData(9_001, 1, false)]
    [InlineData(9_000, 0, false)]
    [InlineData(8_999, -1, false)]
    public void AchievementContrarianUsesDiscountBoundaryAndPositiveClose(long buyPrice, long closeReturn, bool earned)
    {
        var events = new EngineEvent[] { new Trade("buy", "seller", buyPrice, 1, 1) };
        var ledger = new AccountLedger(10_000_000, 1_000, 10_000);
        ledger.Apply(new PlaceLimitOrder("buy", Side.Buy, buyPrice, 1, "u-buyer", 1, 0), events);
        var codes = AchievementRules.Codes(ledger.Signals("u-buyer"), 1, closeReturn).ToArray();
        Assert.Contains("firstFill", codes);
        Assert.Equal(earned, codes.Contains("contrarian"));
        Assert.DoesNotContain("queueFill", codes);
        Assert.DoesNotContain("auctionFill", codes);
        Assert.DoesNotContain("priceLimit", codes);
    }

    [Theory]
    [InlineData(RejectReason.AboveUpperLimit, true)]
    [InlineData(RejectReason.BelowLowerLimit, true)]
    [InlineData(RejectReason.OffTick, false)]
    public void AchievementPriceLimitDoesNotRequireFill(RejectReason reason, bool earned)
    {
        var ledger = new AccountLedger(10_000_000, 1_000, 10_000);
        ledger.Apply(new PlaceLimitOrder("buy", Side.Buy, 13_050, 1, "u-buyer", 1, 0), [new OrderRejected("buy", reason, null)]);
        var codes = AchievementRules.Codes(ledger.Signals("u-buyer"), 0, 0).ToArray();
        Assert.Equal(earned ? new[] { "priceLimit" } : [], codes);
    }

    [Fact]
    public void AchievementSignalsDistinguishRestingAggressorAndAuctionAndReplayDeterministically()
    {
        var buy = new PlaceLimitOrder("buy", Side.Buy, 10_000, 2, "u-buyer", 1, 0);
        var sell = new PlaceLimitOrder("sell", Side.Sell, 10_000, 1, "u-seller", 2, 1);
        var auctionSell = new PlaceLimitOrder("auction-sell", Side.Sell, 10_000, 1, "u-auction", 3, 2);
        var ledger = new AccountLedger(10_000_000, 1_000, 10_000);
        var replay = new AccountLedger(10_000_000, 1_000, 10_000);
        foreach (var copy in new[] { ledger, replay })
        {
            copy.Apply(buy, [new OrderAccepted("buy")]);
            Assert.Empty(AchievementRules.Codes(copy.Signals("u-buyer"), 0, 0));
            copy.Apply(sell, [new Trade("buy", "sell", 10_000, 1, 2)]);
            Assert.Equal(AchievementSignals.Queue, copy.Signals("u-buyer"));
            Assert.Equal(AchievementSignals.None, copy.Signals("u-seller"));
            copy.Apply(auctionSell, [new OrderAccepted("auction-sell")]);
            copy.Apply(new AdvanceTime(4, 3), [new AuctionCompleted(10_000, 1, 3),
                new Trade("buy", "auction-sell", 10_000, 1, 4) { HasAggressor = false }]);
        }
        Assert.Equal(new[] { "firstFill", "auctionFill", "queueFill" }, AchievementRules.Codes(ledger.Signals("u-buyer"), 2, 0));
        Assert.Equal(new[] { "firstFill", "auctionFill" }, AchievementRules.Codes(ledger.Signals("u-auction"), 1, 0));
        Assert.Equal(replay.Signals("u-buyer"), ledger.Signals("u-buyer"));
        Assert.Equal(replay.Hash(), ledger.Hash());
    }

    [Fact]
    public async Task AchievementRecordApisKeepFirstAwardAndExcludeDemoWithdrawnAndLiveRows()
    {
        using var app = new MarketFactory(frozen: true, isolateJournal: true);
        using var client = await TradingClient(app);
        using var guest = app.CreateClient();
        var market = app.Services.GetRequiredService<MarketLoop>();
        var live = await market.Ranking(default);
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MarketDb>();
        var member = await db.Users.SingleAsync();
        var owner = member.Id;
        const string demo = "u-db-demo", virtualDemo = "u-demo-01", removed = "u-removed";
        db.Users.AddRange(SeasonMember(demo, demo: true), SeasonMember(virtualDemo), SeasonMember(removed));
        var end = app.Clock.GetUtcNow().UtcDateTime;
        db.Rounds.AddRange(
            SeasonRound("best", "2026-11-24", end.AddHours(-2), (owner, 22, 5, 3)),
            SeasonRound("newest-but-lower", "2026-11-24", end.AddHours(-1), (owner, 26, 0, 1)),
            SeasonRound(live.Generation, live.Round, end, (owner, 99, 0, 1)));
        db.Achievements.Add(new(owner, "auctionFill", live.Round, end));
        db.SeasonResults.Add(new("2026-W46", owner, member.Nickname, 78, 2, 39, 2, "small", end));
        await db.SaveChangesAsync();
        foreach (var route in new[] { "achievements", "rounds", "seasons" })
        {
            using var response = await guest.GetAsync("/api/me/" + route);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }
        Assert.Empty((await Get(client, "/api/me/achievements")).EnumerateArray());
        var round = Assert.Single((await Get(client, "/api/me/rounds")).EnumerateArray());
        SeasonFields(round, "round", "rank", "returnBp", "roundPoints", "rankBonus", "tradeCount");
        Assert.Equal(22, round.GetProperty("roundPoints").GetInt32());
        Assert.Equal(3, round.GetProperty("tradeCount").GetInt32());
        var season = Assert.Single((await Get(client, "/api/me/seasons")).EnumerateArray());
        SeasonFields(season, "season", "rank", "points", "tier");
        foreach (var id in new[] { owner, demo, virtualDemo, removed })
        {
            var response = JsonSerializer.SerializeToElement(await market.Place(id, Side.Sell, 13_050, 1, default));
            Assert.Equal("AboveUpperLimit", response.GetProperty("reason").GetString());
        }
        Assert.True(await market.Withdraw(removed, default));
        var crash = await market.Crash(default);
        Assert.Equal(crash.Before, crash.After);
        Assert.True(await market.Reset(default));
        var achievement = Assert.Single((await Get(client, "/api/me/achievements")).EnumerateArray());
        SeasonFields(achievement, "code", "round", "achievedAtUtc");
        Assert.Equal("priceLimit", achievement.GetProperty("code").GetString());
        Assert.EndsWith("Z", achievement.GetProperty("achievedAtUtc").GetString());
        Assert.Equal(owner, (await db.Achievements.AsNoTracking().SingleAsync()).MemberId);
        var summary = await Get(client, "/api/me/summary");
        Assert.Equal("priceLimit", Assert.Single(summary.GetProperty("lastRound").GetProperty("newAchievements").EnumerateArray()).GetString());
        _ = await market.Place(owner, Side.Sell, 13_050, 1, default);
        Assert.True(await market.Reset(default));
        Assert.Equal(achievement.GetRawText(), Assert.Single((await Get(client, "/api/me/achievements")).EnumerateArray()).GetRawText());
        Assert.Empty((await Get(client, "/api/me/summary")).GetProperty("lastRound").GetProperty("newAchievements").EnumerateArray());
        Assert.True(await market.Withdraw(owner, default));
        Assert.False(await db.Achievements.AnyAsync());
    }

    [Theory]
    [InlineData(6, -1, "", true)]
    [InlineData(5, -1, "", false)]
    [InlineData(6, 3, "", false)]
    [InlineData(6, -1, "2026-11-20", false)]
    public async Task AchievementStreakRequiresSevenDistinctCalendarDates(int priorDays, int absent, string start, bool earned)
    {
        using var fixture = new MarketFactory(frozen: true, isolateJournal: true);
        using var app = fixture.WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, config) =>
            config.AddInMemoryCollection(new Dictionary<string, string?> { ["Game:SeasonStartRound"] = start })));
        using var client = await TradingClient(app);
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MarketDb>();
        var owner = (await db.Users.SingleAsync()).Id;
        var market = app.Services.GetRequiredService<MarketLoop>();
        var live = await market.Ranking(default);
        Assert.True(SeasonWeek.TryRound(live.Round, out var date));
        var end = fixture.Clock.GetUtcNow().UtcDateTime;
        for (var i = 1; i <= priorDays; i++)
        {
            var round = FormattableString.Invariant($"{date.AddDays(-i):yyyy-MM-dd}");
            db.Rounds.Add(SeasonRound($"past-{i}", round, end.AddDays(-i), (owner, 20, 0, i == absent ? 0 : 1)));
        }
        db.Rounds.Add(SeasonRound("repeated-date", FormattableString.Invariant($"{date.AddDays(-1):yyyy-MM-dd}"), end.AddHours(-1), (owner, 22, 0, 1)));
        await db.SaveChangesAsync();
        await SeasonTrade(market, owner);
        Assert.True(await market.Reset(default));
        Assert.Equal(earned, await db.Achievements.AnyAsync(a => a.Code == "streak7"));
    }

    [Fact]
    public async Task AchievementInsertFailureRollsBackRoundAndCanBeRetried()
    {
        using var app = new MarketFactory(frozen: true, isolateJournal: true);
        using var client = await TradingClient(app);
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MarketDb>();
        var owner = (await db.Users.SingleAsync()).Id;
        var market = app.Services.GetRequiredService<MarketLoop>();
        var prior = await market.Ranking(default);
        await SeasonTrade(market, owner);
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER reject_achievement BEFORE INSERT ON Achievements
            BEGIN SELECT RAISE(ABORT, 'achievement fixture failure'); END;
            """);
        Assert.False(await market.Reset(default));
        Assert.Equal(prior.Generation, (await market.Ranking(default)).Generation);
        Assert.False(await db.Rounds.AnyAsync());
        Assert.False(await db.Achievements.AnyAsync());
        await db.Database.ExecuteSqlRawAsync("DROP TRIGGER reject_achievement");
        Assert.True(await market.Reset(default));
        Assert.Equal(prior.Generation, (await db.Rounds.SingleAsync()).Generation);
        Assert.Equal("firstFill", (await db.Achievements.SingleAsync()).Code);
    }

    [Fact]
    public async Task AchievementHistoryReturnsAtMostThirtyDatesInDateOrder()
    {
        using var app = new MarketFactory(frozen: true, isolateJournal: true);
        using var client = await TradingClient(app);
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MarketDb>();
        var owner = (await db.Users.SingleAsync()).Id;
        var start = new DateOnly(2026, 9, 1);
        for (var day = 0; day < 32; day++)
        {
            var date = FormattableString.Invariant($"{start.AddDays(day):yyyy-MM-dd}");
            db.Rounds.Add(SeasonRound($"record-{day}", date, DateTime.UnixEpoch.AddDays(32 - day), (owner, 20, 0, 1)));
        }
        await db.SaveChangesAsync();
        var rows = (await Get(client, "/api/me/rounds")).EnumerateArray().ToArray();
        Assert.Equal(30, rows.Length);
        Assert.Equal("2026-10-02", rows[0].GetProperty("round").GetString());
        Assert.Equal("2026-09-03", rows[^1].GetProperty("round").GetString());
    }

    [Fact]
    public async Task AchievementMigrationStartsExistingSeasonDatabase()
    {
        using var app = new MarketFactory(frozen: true, isolateJournal: true);
        Directory.CreateDirectory(Path.GetDirectoryName(app.JournalPath)!);
        var options = new DbContextOptionsBuilder<MarketDb>().UseSqlite(new SqliteConnectionStringBuilder
        {
            DataSource = app.JournalPath + ".db", Pooling = false
        }.ToString()).Options;
        await using (var old = new MarketDb(options))
        {
            await old.GetService<IMigrator>().MigrateAsync("20261209000100_SeasonResults");
            old.SeasonResults.Add(new("2026-W46", "u-previous", "previous", 20, 1, 20, 1, "coin", DateTime.UnixEpoch));
            await old.SaveChangesAsync();
        }
        using var client = app.CreateClient();
        Assert.Equal(0, (await Get(client, "/healthz")).GetProperty("seq").GetInt64());
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MarketDb>();
        Assert.Contains("20261209000200_Achievements", await db.Database.GetAppliedMigrationsAsync());
        Assert.Equal(20, (await db.SeasonResults.SingleAsync()).Points);
        Assert.Empty(await db.Achievements.ToListAsync());
    }
}
