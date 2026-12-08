using System.Globalization;
using System.Text.Json;
using System.Threading.Channels;
using Hoga.Engine;
using Hoga.Journal;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.Configuration;

namespace Hoga.Server.Tests;

public sealed partial class MarketTests
{
    private const string MoodRound = "2026-11-25"; // The round of MarketFactory's frozen clock.
    private static readonly JsonSerializerOptions MoodJson = new(JsonSerializerDefaults.Web);

    [Fact]
    public void MoodsAndNewsAreDeterministicAndUseAllFourMoodsAcrossDates()
    {
        var first = new DateOnly(2026, 1, 1);
        var moods = new HashSet<Mood>();
        var botSeeds = new HashSet<long>();
        Assert.Equal(100, MarketMood.MoodWeights.ToArray().Sum());
        for (var i = 0; i < 365; i++)
        {
            var round = first.AddDays(i).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var today = new MarketMood(42, round);
            var same = new MarketMood(42, round);
            Assert.True(botSeeds.Add(today.BotSeed));
            Assert.Equal(today.BotSeed, same.BotSeed);
            moods.Add(today.Mood);
            Assert.Equal(today.Mood, same.Mood);
            Assert.Empty(today.Snapshot().News);
            today.SkipPast(MarketMood.LastNewsMs);
            same.SkipPast(MarketMood.LastNewsMs);
            var news = today.Snapshot().News;
            Assert.Equal(MarketMood.NewsCount, news.Length);
            Assert.Equal(news, same.Snapshot().News);
            Assert.All(news, item => Assert.InRange(item.AtLogicalMs, MarketMood.FirstNewsMs, MarketMood.LastNewsMs));
            Assert.All(news.Zip(news.Skip(1)), pair =>
                Assert.True(pair.Second.AtLogicalMs - pair.First.AtLogicalMs >= MarketMood.MinGapMs));
        }
        Assert.Equal(Enum.GetValues<Mood>().Length, moods.Count);
    }

    [Fact]
    public async Task BullishAndBearishBiasFairValueAndVolatileMovesByTwenty()
    {
        long bullish = 0, bearish = 0;
        var volatileMoves = new HashSet<long>();
        var engine = new MatchingEngine(10_000, new TickSizeTable());
        for (var seed = 0; seed < 16; seed++)
        {
            var up = new LiveBots(seed, 10_000, mood: Mood.Bullish);
            var down = new LiveBots(seed, 10_000, mood: Mood.Bearish);
            var volatileBot = new LiveBots(seed, 10_000, mood: Mood.Volatile);
            var bots = new[] { up, down, volatileBot };
            for (var i = 1; i <= 250; i++)
            {
                var old = volatileBot.FairValue;
                foreach (var bot in bots)
                    await bot.Step(i * LiveBots.TickMs, engine, _ => Task.CompletedTask, (_, _, _, _) => Task.CompletedTask);
                bullish += up.FairValue;
                bearish += down.FairValue;
                volatileMoves.Add(volatileBot.FairValue - old);
            }
        }
        Assert.True(bullish > 16L * 250 * 10_000);
        Assert.True(bearish < 16L * 250 * 10_000);
        Assert.Equal(new long[] { -20, 0, 20 }, volatileMoves.Order());
    }

    [Theory]
    [InlineData("FatFinger", "FatFinger")]
    [InlineData("PanicSell", "PanicSeller")]
    public async Task NewsFiresExactlyOnceAndIsHistoryAfterBothRecoveries(string kind, string actor)
    {
        using var factory = new MarketFactory(bots: true, frozen: true);
        var (seed, first) = FindFirstNews(kind);
        using (var app = MoodHost(factory, seed))
        using (var client = app.CreateClient())
        {
            await using var hub = MoodConnect(app);
            var stream = ObserveMood(hub);
            await using var otherHub = MoodConnect(app);
            var otherStream = ObserveMood(otherHub);
            await hub.StartAsync();
            await otherHub.StartAsync();
            Assert.Equal("demoState", (await NextMood(otherStream)).Name);
            Assert.Equal("marketMood", (await NextMood(otherStream)).Name);
            Assert.Equal("demoState", (await NextMood(stream)).Name);
            var initial = await NextMood(stream);
            Assert.Equal("marketMood", initial.Name);
            Assert.Empty(initial.Body.GetProperty("news").EnumerateArray());

            factory.Clock.AddMilliseconds(first.AtLogicalMs - 100);
            await WaitUntil(() => JournalReader.Read(factory.JournalPath).Commands.Any(c => c.LogicalTimeMs >= first.AtLogicalMs - 1_000));
            Assert.False(stream.Reader.TryPeek(out _));
            factory.Clock.AddMilliseconds(1_200);
            var news = await NextMood(stream);
            Assert.Equal("marketNews", news.Name);
            Assert.Equal(first, news.Body.Deserialize<MarketNews>(MoodJson));
            var otherNews = await NextMood(otherStream);
            Assert.Equal("marketNews", otherNews.Name);
            Assert.Equal(first, otherNews.Body.Deserialize<MarketNews>(MoodJson));
            await WaitUntil(() => CountMoodOrders(factory.JournalPath, actor) == 1);

            using var crash = await Admin(client, factory.Key, "crash");
            crash.EnsureSuccessStatusCode();
            await using var rejoin = MoodConnect(app);
            AssertHistory(await JoinMood(rejoin), first);
            Assert.False(stream.Reader.TryPeek(out _));
        }

        using (var restarted = MoodHost(factory, seed))
        using (var client = restarted.CreateClient())
        {
            await using var hub = MoodConnect(restarted);
            var stream = ObserveMood(hub);
            await hub.StartAsync();
            Assert.Equal("demoState", (await NextMood(stream)).Name);
            AssertHistory((await NextMood(stream)).Body, first);
            factory.Clock.AddMilliseconds(3_000);
            await WaitUntil(() => JournalReader.Read(factory.JournalPath).Commands.Any(c => c.LogicalTimeMs >= first.AtLogicalMs + 2_000));
            Assert.Equal(1, CountMoodOrders(factory.JournalPath, actor));
            Assert.False(stream.Reader.TryPeek(out _));
        }
    }

    [Fact]
    public async Task NewsDoesNotReplaceAnActiveAdminScenario()
    {
        using var factory = new MarketFactory(bots: true, frozen: true);
        var (seed, first) = FindFirstNews("FatFinger");
        using var app = MoodHost(factory, seed);
        using var client = app.CreateClient();
        await using var hub = MoodConnect(app);
        var stream = ObserveMood(hub);
        await hub.StartAsync();
        Assert.Equal("demoState", (await NextMood(stream)).Name);
        Assert.Equal("marketMood", (await NextMood(stream)).Name);
        factory.Clock.AddMilliseconds(first.AtLogicalMs - 5_000);
        using var selection = await Admin(client, factory.Key, "scenario", "PanicSell");
        selection.EnsureSuccessStatusCode();
        factory.Clock.AddMilliseconds(6_000);
        Assert.Equal("marketNews", (await NextMood(stream)).Name);
        await WaitUntil(() => CountMoodOrders(factory.JournalPath, "PanicSeller") == 1);
        Assert.Equal(0, CountMoodOrders(factory.JournalPath, "FatFinger"));
    }

    [Fact]
    public async Task HeadlineIsBroadcastAtItsTimeWithoutWritingAnIdleMarketJournal()
    {
        using var factory = new MarketFactory(frozen: true);
        var (seed, first) = FindFirstNews("Headline");
        using var app = MoodHost(factory, seed);
        using var client = app.CreateClient();
        await using var hub = MoodConnect(app);
        var stream = ObserveMood(hub);
        await hub.StartAsync();
        Assert.Equal("demoState", (await NextMood(stream)).Name);
        Assert.Equal("marketMood", (await NextMood(stream)).Name);
        factory.Clock.AddMilliseconds(first.AtLogicalMs);
        var news = await NextMood(stream);
        Assert.Equal("marketNews", news.Name);
        Assert.Equal(first, news.Body.Deserialize<MarketNews>(MoodJson));
        Assert.Empty(JournalReader.Read(factory.JournalPath).Commands);
    }

    [Fact]
    public async Task DailyResetBroadcastsTheNewMoodEvenWithoutBots()
    {
        using var factory = new MarketFactory(frozen: true, isolateJournal: true, dailyReset: "05:00");
        using var app = MoodHost(factory, 42);
        using var client = app.CreateClient();
        await using var hub = MoodConnect(app);
        var stream = ObserveMood(hub);
        await hub.StartAsync();
        Assert.Equal("demoState", (await NextMood(stream)).Name);
        Assert.Equal(MoodRound, (await NextMood(stream)).Body.GetProperty("round").GetString());
        factory.Clock.AddMilliseconds(1_000);
        Assert.Equal("marketReset", (await NextMood(stream)).Name);
        var mood = await NextMood(stream);
        Assert.Equal("marketMood", mood.Name);
        Assert.Equal("2026-11-26", mood.Body.GetProperty("round").GetString());
        Assert.Empty(mood.Body.GetProperty("news").EnumerateArray());
    }

    [Fact]
    public async Task DefaultOffSendsNeitherMoodNorNews()
    {
        using var factory = new MarketFactory(frozen: true, isolateJournal: true, bots: true);
        using var client = factory.CreateClient();
        await using var hub = factory.Connect();
        var stream = ObserveMood(hub);
        await hub.StartAsync();
        Assert.Equal("demoState", (await NextMood(stream)).Name);
        factory.Clock.AddMilliseconds(MarketMood.LastNewsMs + 1_000);
        await WaitUntil(() => JournalReader.Read(factory.JournalPath).Commands.Any(c => c.LogicalTimeMs >= MarketMood.LastNewsMs));
        using var reset = await Admin(client, factory.Key, "reset");
        reset.EnsureSuccessStatusCode();
        Assert.Equal("marketReset", (await NextMood(stream)).Name);
        await using var rejoin = factory.Connect();
        var after = ObserveMood(rejoin);
        await rejoin.StartAsync();
        Assert.Equal("demoState", (await NextMood(after)).Name);
        Assert.False(stream.Reader.TryPeek(out _));
    }

    private static (long Seed, MarketNews News) FindFirstNews(string kind)
    {
        for (var seed = 0; seed < 100; seed++)
        {
            var mood = new MarketMood(seed, MoodRound);
            if (mood.TryTakeDue(MarketMood.LastNewsMs, out var first) && first.Message.Kind == kind) return (seed, first.Message);
        }
        throw new InvalidOperationException($"No test seed for {kind}");
    }

    private static int CountMoodOrders(string journalPath, string actor) => JournalReader.Read(journalPath).Commands
        .OfType<PlaceLimitOrder>().Count(order => order.AccountId == "bot:" + actor);

    private static WebApplicationFactory<Program> MoodHost(MarketFactory factory, long seed) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, config) =>
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Game:Moods"] = "true", ["Market:BotSeed"] = seed.ToString(CultureInfo.InvariantCulture)
            })));

    private static HubConnection MoodConnect(WebApplicationFactory<Program> app) => new HubConnectionBuilder()
        .WithUrl(new Uri(app.Server.BaseAddress, "/hubs/market"), options =>
        {
            options.Transports = HttpTransportType.LongPolling;
            options.HttpMessageHandlerFactory = _ => app.Server.CreateHandler();
        }).Build();

    private static Channel<(string Name, JsonElement Body)> ObserveMood(HubConnection hub)
    {
        var stream = Channel.CreateUnbounded<(string, JsonElement)>();
        foreach (var name in new[] { "demoState", "marketMood", "marketNews", "marketReset" })
            hub.On<JsonElement>(name, value => stream.Writer.TryWrite((name, value)));
        return stream;
    }

    private static async Task<(string Name, JsonElement Body)> NextMood(Channel<(string Name, JsonElement Body)> stream)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        return await stream.Reader.ReadAsync(timeout.Token);
    }

    private static async Task<JsonElement> JoinMood(HubConnection hub)
    {
        var stream = ObserveMood(hub);
        await hub.StartAsync();
        Assert.Equal("demoState", (await NextMood(stream)).Name);
        var mood = await NextMood(stream);
        Assert.Equal("marketMood", mood.Name);
        return mood.Body;
    }

    private static void AssertHistory(JsonElement mood, MarketNews first)
    {
        var history = Assert.Single(mood.GetProperty("news").EnumerateArray());
        Assert.Equal(first, history.Deserialize<MarketNews>(MoodJson));
    }
}
