using Hoga.Bots;
using Hoga.Engine;
using Hoga.Journal;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Hoga.Server.Tests;

public sealed partial class MarketTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    [InlineData(11)]
    public async Task FatFingerContinuesIdenticallyAcrossRestartWithPartialBotTick(int persistedCommands)
    {
        using var directory = new TempMarketDirectory();
        var normal = Path.Combine(directory.Path, "normal.jsonl");
        var recovered = Path.Combine(directory.Path, "recovered.jsonl");
        OrderCommand[] expected;
        using (var app = new MarketFactory(normal, bots: true, frozen: true, intensity: "0.10"))
        {
            var loop = app.Services.GetRequiredService<MarketLoop>();
            await loop.SelectScenario(Scenario.FatFinger, default);
            Assert.Equal(0, await loop.Health(default));
            var checkpointBeforeFire = File.ReadAllBytes(normal + ".bots");
            app.Clock.AddMilliseconds(100);
            await WaitUntil(() => Commands(normal).Length >= 11); // 10 priming maker quotes and one scenario order.
            expected = Commands(normal).Take(11).ToArray();
            Assert.Single(expected.OfType<PlaceLimitOrder>(), order => order.AccountId == "bot:FatFinger");
            var round = Assert.Single(Directory.GetFiles(directory.Path, "normal.jsonl.*.round"));
            File.Copy(round, round.Replace(normal, recovered));
            using var reader = new StreamReader(new FileStream(normal, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
            var lines = reader.ReadToEnd().Split('\n');
            File.WriteAllText(recovered, string.Join('\n', lines.Take(1 + persistedCommands)) + "\n" +
                (persistedCommands == 5 ? "incomplete-tail" : ""));
            File.WriteAllBytes(recovered + ".bots", persistedCommands == 0 ? checkpointBeforeFire : File.ReadAllBytes(normal + ".bots"));
            File.WriteAllText(recovered + ".bots.tmp", "incomplete-checkpoint");
        }
        using var restart = new MarketFactory(recovered, bots: true, frozen: true, intensity: "0.10");
        _ = restart.Services.GetRequiredService<MarketLoop>();
        if (persistedCommands == 0) restart.Clock.AddMilliseconds(100);
        await WaitUntil(() => Commands(recovered).Length >= 11);
        Assert.Equal(expected, Commands(recovered).Take(11));
        restart.Clock.AddMilliseconds(100);
        await WaitUntil(() => Commands(recovered).OfType<AdvanceTime>().Any());
        Assert.Single(Commands(recovered).OfType<PlaceLimitOrder>(), order => order.AccountId == "bot:FatFinger");
    }

    [Fact]
    public async Task PanicRestoresRandomStreamAndPriorOfferAndCancelsAtOriginalExpiry()
    {
        using var directory = new TempMarketDirectory();
        var path = Path.Combine(directory.Path, "market.jsonl");
        PlaceLimitOrder first;
        var reference = new LiveBots(42, 10_000, 0);
        var engine = new MatchingEngine(10_000, new TickSizeTable());
        var quotes = new List<(long Price, long Quantity)>();
        Task Capture(string owner, Side _, long price, long quantity)
        {
            if (owner == "PanicSeller") quotes.Add((price, quantity));
            return Task.CompletedTask;
        }
        await reference.Select(Scenario.PanicSell, 0, _ => Task.CompletedTask);
        await reference.Step(1_000, engine, _ => Task.CompletedTask, Capture);
        await reference.Select(Scenario.PanicSell, 1_000, _ => Task.CompletedTask);
        await reference.Step(2_000, engine, _ => Task.CompletedTask, Capture);
        using (var app = new MarketFactory(path, bots: true, frozen: true, intensity: "0"))
        {
            var loop = app.Services.GetRequiredService<MarketLoop>();
            await loop.SelectScenario(Scenario.PanicSell, default);
            app.Clock.AddMilliseconds(1_000);
            await WaitUntil(() => Commands(path).Length == 1);
            first = Assert.IsType<PlaceLimitOrder>(Assert.Single(Commands(path)));
        }
        using var restart = new MarketFactory(path, bots: true, frozen: true, intensity: "0");
        var resumed = restart.Services.GetRequiredService<MarketLoop>();
        await resumed.SelectScenario(Scenario.PanicSell, default);
        restart.Clock.AddMilliseconds(1_000);
        await WaitUntil(() => Commands(path).Length == 3);
        var commands = Commands(path);
        Assert.Equal(first.OrderId, Assert.IsType<CancelOrder>(commands[1]).OrderId);
        var second = Assert.IsType<PlaceLimitOrder>(commands[2]);
        Assert.Equal(quotes[1], (second.Price, second.Quantity));
        // Jump to expiry after a second restart, checking the live panic remainder is cleaned up.
        restart.Dispose();
        using var expiry = new MarketFactory(path, bots: true, frozen: true, intensity: "0");
        _ = expiry.Services.GetRequiredService<MarketLoop>();
        expiry.Clock.AddMilliseconds(LiveBots.CooldownMs - 1_000);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        while (!Commands(path).OfType<CancelOrder>().Any(c => c.OrderId == second.OrderId))
            await Task.Delay(100, timeout.Token);
        Assert.Equal(181_000, Commands(path).OfType<CancelOrder>().Single(c => c.OrderId == second.OrderId).LogicalTimeMs);
        Assert.Equal(2, Commands(path).OfType<PlaceLimitOrder>().Count(p => p.AccountId == "bot:PanicSeller"));
    }

    private static OrderCommand[] Commands(string path) => JournalReader.Read(path).Commands.ToArray();
}
