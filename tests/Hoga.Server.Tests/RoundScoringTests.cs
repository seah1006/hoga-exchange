using Hoga.Engine;

namespace Hoga.Server.Tests;

public sealed class RoundScoringTests
{
    [Theory]
    [InlineData(-401, 0)]
    [InlineData(-400, 0)]
    [InlineData(-21, 19)]
    [InlineData(-19, 20)]
    [InlineData(0, 20)]
    [InlineData(19, 20)]
    [InlineData(20, 21)]
    [InlineData(1600, 100)]
    [InlineData(1601, 100)]
    public void RoundPointsUseTruncationAndClamp(long returnBp, int expected)
    {
        var score = Assert.Single(RoundScoring.Calculate([new("u-member", 1, returnBp, 0, 1)], _ => false));
        Assert.Equal(new RoundScoring.Score(expected, 0), score);
    }

    [Theory]
    [InlineData(4)]
    [InlineData(5)]
    public void BonusesCountOnlyEligibleMembersInSavedStandingsOrder(int count)
    {
        var ledger = new AccountLedger(100_000, 10, 10_000);
        var engine = new MatchingEngine(10_000, new TickSizeTable());
        string[] owners = ["u-idle", "u-z", "u-demo-01", "u-a", "u-db-demo", "u-d", "u-c", "u-b"];
        long seq = 0;
        foreach (var owner in owners.Take(count + 3))
        {
            if (owner == "u-idle") Apply(Side.Buy, 9_900, owner);
            else
            {
                Apply(Side.Sell, 10_000, "bot:test");
                Apply(Side.Buy, 10_000, owner);
            }
        }

        var standings = ledger.Standings(10_000);
        Assert.Equal(owners.Take(count + 3), standings.Select(a => a.Id));
        Assert.All(standings, a => Assert.Equal(0, a.ReturnBp));
        var scores = RoundScoring.Calculate(standings, id => MarketLoop.IsDemoOwner(id) || id == "u-db-demo");
        Assert.Equal(count == 5 ? new[] { 0, 15, 0, 10, 0, 5, 0, 0 } : new int[7], scores.Select(s => s.RankBonus));
        Assert.Equal(new[] { 0, 20, 0, 20, 0, 20, 20, 20 }.Take(count + 3), scores.Select(s => s.RoundPoints));

        void Apply(Side side, long price, string owner)
        {
            var command = new PlaceLimitOrder($"o-{++seq}", side, price, 1, owner, seq, seq);
            ledger.Apply(command, engine.Process(command));
        }
    }
}

public sealed class ClosingPriceWindowTests
{
    [Fact]
    public void EmptyOrIdleWindowUsesFallback()
    {
        var window = new ClosingPriceWindow();
        Assert.Equal(10_000, window.Vwap(0, 10_000));
        window.Add(0, 9_000, 1);
        Assert.Equal(10_500, window.Vwap(ClosingPriceWindow.WindowMs + 1, 10_500));
    }

    [Fact]
    public void IncludesBothBoundariesAndExcludesTradesOutsideCloseWindow()
    {
        var window = new ClosingPriceWindow();
        const long close = ClosingPriceWindow.WindowMs + 10;
        window.Add(9, 99, 1);
        window.Add(10, 10, 2);
        window.Add(close, 14, 1);
        Assert.Equal(11, window.Vwap(close, 100));
        window.Add(close + 1, 80, 1);
        window.Add(11, 16, 1);
        Assert.Equal(15, window.Vwap(close, 100));
    }

    [Fact]
    public void LedgerUsesEarlierAuctionTimestampAndIncludesExternalTrades()
    {
        var ledger = new AccountLedger(10_000, 0, 10_000);
        const long auctionAt = 1_000;
        var command = new AdvanceTime(1, auctionAt + ClosingPriceWindow.WindowMs + 1);
        ledger.Apply(command, [new Trade("bot-buy", "bot-sell", 11_000, 100, 1) { HasAggressor = false },
            new AuctionCompleted(11_000, 100, auctionAt)]);
        Assert.Empty(ledger.Standings(10_000));
        Assert.Equal(11_000, ledger.ClosingPrices.Vwap(command.LogicalTimeMs - 1, 10_000));
        Assert.Equal(10_000, ledger.ClosingPrices.Vwap(command.LogicalTimeMs, 10_000));
    }

    [Fact]
    public void VwapUsesWideIntegerProductsAndSumsAndTruncatesFraction()
    {
        const long upperLimit = 13_000;
        var window = new ClosingPriceWindow();
        window.Add(1, upperLimit - 50, long.MaxValue);
        window.Add(2, upperLimit, long.MaxValue - 1);
        Assert.Equal(12_974, window.Vwap(2, 0));
    }

    [Fact]
    public void WindowStorageDoesNotGrowWithElapsedRoundAndAcceptsLateTradesWithinWindow()
    {
        var window = new ClosingPriceWindow();
        var time = 0L;
        for (var i = 0; i < 1_000; i++, time += ClosingPriceWindow.WindowMs + 1)
        {
            window.Add(time, 10_000, 1);
            Assert.Equal(1, window.Count);
        }
        time -= ClosingPriceWindow.WindowMs + 1;
        window.Add(time - ClosingPriceWindow.WindowMs, 12_000, 1);
        window.Add(time - ClosingPriceWindow.WindowMs - 1, 50_000, 1);
        Assert.Equal(2, window.Count);
        Assert.Equal(11_000, window.Vwap(time, 0));
        window.Add(time + 1, 14_000, 1);
        Assert.Equal(2, window.Count);
        Assert.Equal(12_000, window.Vwap(time + 1, 0));
    }
}

public sealed class RoundLedgerTests
{
    [Fact]
    public void TradeCountSurvivesReplayAndExceedsBoundedRecentHistory()
    {
        const int fills = 205;
        var initialCash = 10_000L * fills;
        var ledger = new AccountLedger(initialCash, fills, 10_000);
        var engine = new MatchingEngine(10_000, new TickSizeTable());
        var commands = new List<OrderCommand> { new PlaceLimitOrder("buy", Side.Buy, 10_000, fills, "u-buyer", 1, 1) };
        for (var i = 0; i < fills; i++)
            commands.Add(new PlaceLimitOrder($"sell-{i}", Side.Sell, 10_000, 1, "u-seller", i + 2, i + 2));
        foreach (var command in commands) ledger.Apply(command, engine.Process(command));

        Assert.Equal(200, ledger.Trades("u-buyer").Length);
        Assert.Equal(2, ledger.Standings(10_000).Length);
        Assert.All(ledger.Standings(10_000), a => Assert.Equal(fills, a.TradeCount));
        Assert.Equal(fills, ledger.ClosingPrices.Count); // each market trade enters once, even with two member sides
        var replay = new AccountLedger(initialCash, fills, 10_000);
        var replayEngine = new MatchingEngine(10_000, new TickSizeTable());
        foreach (var command in commands) replay.Apply(command, replayEngine.Process(command));
        Assert.Equal(ledger.Standings(10_000), replay.Standings(10_000));
        Assert.Equal(ledger.Hash(), replay.Hash());
        Assert.Equal(ledger.ClosingPrices.Count, replay.ClosingPrices.Count);
    }
}
