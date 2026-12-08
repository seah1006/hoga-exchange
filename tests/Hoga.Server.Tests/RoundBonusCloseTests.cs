using System.Text.Json;
using System.Threading.Channels;
using Hoga.Engine;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Hoga.Server.Tests;

public sealed partial class MarketTests
{
    [Theory]
    [InlineData(4)]
    [InlineData(5)]
    public async Task DailyCloseAwardsBonusesInEligibleOrderAndExcludesWithdrawnMembers(int participants)
    {
        using var app = new MarketFactory(frozen: true, isolateJournal: true, dailyReset: "05:00");
        using var client = app.CreateClient();
        var loop = app.Services.GetRequiredService<MarketLoop>();
        const string demo = "u-bonus-demo", withdrawn = "u-bonus-withdrawn", inactive = "u-bonus-inactive";
        // Test fixtures in expected saved rank order. Positive shares are bought, negative shares sold.
        (string Id, int Shares, int ReturnBp, int Points, int Bonus)[] fixtures =
        [
            ("u-bonus-a", 600, 160, 28, 15),
            (demo, 450, 145, 0, 0),
            (withdrawn, 400, 140, 0, 0),
            ("u-bonus-b", 300, 130, 26, 10),
            (inactive, 0, 100, 0, 0),
            ("u-bonus-c", -100, 90, 24, 5),
            ("u-bonus-d", -300, 70, 23, 0),
            ("u-bonus-e", -500, 50, 22, 0)
        ];
        var expected = fixtures.Take(participants + 3).ToArray();
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MarketDb>();
            db.Users.AddRange(expected.Select(e => new Member
            {
                Id = e.Id, Nickname = e.Id, NormalizedNickname = e.Id.ToUpperInvariant(),
                IsDemo = e.Id == demo || (e.Id == withdrawn && participants == 4)
            }));
            await db.SaveChangesAsync();
        }

        await using var hub = app.Connect();
        var resets = Channel.CreateUnbounded<JsonElement>();
        hub.On<JsonElement>("marketReset", body => resets.Writer.TryWrite(body));
        await hub.StartAsync();

        foreach (var (owner, shares, _, _, _) in expected)
        {
            if (shares == 0)
            {
                await PlaceAs(owner, Side.Buy, 9_900, 1);
                continue;
            }
            var quantity = Math.Abs(shares);
            await PlaceAs("bot:counterparty", shares > 0 ? Side.Sell : Side.Buy, 10_000, quantity);
            await PlaceAs(owner, shares > 0 ? Side.Buy : Side.Sell, 10_000, quantity);
        }
        Assert.Single(await loop.MemberTrades(withdrawn, default));
        Assert.True(await loop.Withdraw(withdrawn, default));
        var volume = expected.Sum(e => Math.Abs(e.Shares));
        await PlaceAs("bot:price-seller", Side.Sell, 10_400, volume);
        await PlaceAs("bot:price-buyer", Side.Buy, 10_400, volume);
        app.Clock.AddMilliseconds(1_000);
        Assert.Equal("Daily", (await Read(resets)).GetProperty("reason").GetString());

        using var results = app.Services.CreateScope();
        var saved = await results.ServiceProvider.GetRequiredService<MarketDb>().Rounds.Include(r => r.Entries).SingleAsync();
        Assert.Equal(10_200, saved.ValuationPrice);
        var entries = saved.Entries.OrderBy(e => e.Rank).ToArray();
        Assert.Equal(expected.Select(e => e.Id), entries.Select(e => e.MemberId));
        for (var i = 0; i < expected.Length; i++)
        {
            var fixture = expected[i];
            var entry = entries[i];
            Assert.Equal(i + 1, entry.Rank);
            Assert.Equal(fixture.ReturnBp, entry.ReturnBp);
            Assert.Equal(fixture.Shares == 0 ? 0 : 1, entry.TradeCount);
            Assert.Equal(fixture.Points, entry.RoundPoints);
            Assert.Equal(participants == 5 ? fixture.Bonus : 0, entry.RankBonus);
        }
        Assert.Equal(Members.DeletedNickname, Assert.Single(entries, e => e.MemberId == withdrawn).Nickname);

        async Task PlaceAs(string owner, Side side, long price, long quantity)
        {
            var reply = await loop.Place(owner, side, price, quantity, default);
            Assert.True(JsonSerializer.SerializeToElement(reply).GetProperty("accepted").GetBoolean());
        }
    }
}
