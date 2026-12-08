using System.Text.Json;
using System.Threading.Channels;
using Hoga.Engine;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace Hoga.Server.Tests;

public sealed partial class MarketTests
{
    [Fact]
    public async Task DailyClosePersistsReplayedTradeCountsAndUsesVwapInsteadOfLastTrade()
    {
        using var app = new MarketFactory(frozen: true, isolateJournal: true, dailyReset: "05:00");
        using var client = await TradingClient(app);
        var loop = app.Services.GetRequiredService<MarketLoop>();
        string traderId;
        const string dbDemo = "u-db-demo", virtualDemo = "u-demo-01", inactive = "u-inactive";
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MarketDb>();
            traderId = (await db.Users.SingleAsync()).Id;
            db.Users.Add(new Member { Id = dbDemo, Nickname = "db-demo", NormalizedNickname = "DB-DEMO", IsDemo = true });
            await db.SaveChangesAsync();
        }

        await using var hub = app.Connect();
        var resets = Channel.CreateUnbounded<JsonElement>();
        hub.On<JsonElement>("marketReset", body => resets.Writer.TryWrite(body));
        await hub.StartAsync();
        await PlaceAs("bot:seller", Side.Sell, 10_000, 1_000);
        await PlaceAs("bot:buyer", Side.Buy, 10_000, 800);
        await PlaceAs(traderId, Side.Buy, 10_000, 100);
        await PlaceAs(dbDemo, Side.Buy, 10_000, 50);
        await PlaceAs(virtualDemo, Side.Buy, 10_000, 50);
        await PlaceAs(inactive, Side.Buy, 9_900, 1);

        app.Clock.AddMilliseconds(999);
        await PlaceAs("bot:seller", Side.Sell, 10_400, 500);
        await PlaceAs(traderId, Side.Buy, 10_400, 500);
        var account = await loop.Account(traderId, default);
        Assert.Equal(10_400, account.LastPrice);
        Assert.Equal(20_440_000, account.Valuation);
        var crash = await loop.Crash(default);
        Assert.Equal(crash.Before, crash.After);

        app.Clock.AddMilliseconds(1);
        var reset = await Read(resets);
        Assert.Equal("Daily", reset.GetProperty("reason").GetString());

        using var results = app.Services.CreateScope();
        var saved = await results.ServiceProvider.GetRequiredService<MarketDb>().Rounds.Include(r => r.Entries).SingleAsync();
        Assert.Equal(10_133, saved.ValuationPrice); // (10_000 * 1_000 + 10_400 * 500) / 1_500
        Assert.Equal(new[] { dbDemo, virtualDemo, inactive, traderId }, saved.Entries.OrderBy(e => e.Rank).Select(e => e.MemberId));
        var trader = Assert.Single(saved.Entries, e => e.MemberId == traderId);
        Assert.Equal("trader", trader.Nickname);
        Assert.Equal(2, trader.TradeCount);
        Assert.Equal(20_012_800, trader.Valuation);
        Assert.Equal(6, trader.ReturnBp);
        Assert.Equal(20, trader.RoundPoints);
        Assert.Equal(0, trader.RankBonus);
        Assert.All(saved.Entries.Where(e => e.MemberId != traderId), entry =>
        {
            Assert.Equal(entry.MemberId == inactive ? 0 : 1, entry.TradeCount);
            Assert.Equal(0, entry.RoundPoints);
            Assert.Equal(0, entry.RankBonus);
        });
        Assert.Empty((await loop.Ranking(default)).Entries);

        async Task PlaceAs(string owner, Side side, long price, long quantity)
        {
            var reply = await loop.Place(owner, side, price, quantity, default);
            Assert.True(JsonSerializer.SerializeToElement(reply).GetProperty("accepted").GetBoolean());
        }
    }

    [Fact]
    public async Task ServerMigratesExistingRoundsAndEntriesToZeroDefaults()
    {
        using var app = new MarketFactory(frozen: true, isolateJournal: true);
        Directory.CreateDirectory(Path.GetDirectoryName(app.JournalPath)!);
        var options = new DbContextOptionsBuilder<MarketDb>().UseSqlite(new SqliteConnectionStringBuilder
        {
            DataSource = app.JournalPath + ".db", Pooling = false
        }.ToString()).Options;
        await using (var old = new MarketDb(options))
        {
            await old.GetService<IMigrator>().MigrateAsync("20261207000100_DemoMembers");
            await old.Database.ExecuteSqlRawAsync("""
                INSERT INTO Rounds (Generation, Round, EndedAtUtc) VALUES ('legacy-fixture', '2026-11-24', '2026-11-25 20:00:00');
                INSERT INTO RoundEntry (Generation, Rank, MemberId, Nickname, ReturnBp, Valuation)
                VALUES ('legacy-fixture', 1, 'u-legacy', 'legacy', 123, 20000);
                """);
        }

        using var client = app.CreateClient();
        Assert.Equal(0, (await Get(client, "/healthz")).GetProperty("seq").GetInt64());
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MarketDb>();
        Assert.Contains("20261208000100_RoundPoints", await db.Database.GetAppliedMigrationsAsync());
        var round = await db.Rounds.Include(r => r.Entries).SingleAsync();
        Assert.Equal("2026-11-24", round.Round);
        Assert.Equal(0, round.ValuationPrice);
        Assert.Equal(new RoundEntry("legacy-fixture", 1, "u-legacy", "legacy", 123, 20_000, 0, 0, 0), Assert.Single(round.Entries));
        var apiRound = await Get(client, "/api/ranking/2026-11-24");
        Assert.Equal(new[] { "isDemo", "nickname", "rank", "rankBonus", "returnBp", "roundPoints", "valuation" },
            apiRound.GetProperty("entries")[0].EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
    }
}
