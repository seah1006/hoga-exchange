using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Hoga.Server.Tests;

public sealed partial class MarketTests
{
    [Fact]
    public async Task WeeklyCloseRetriesFailedFinalizationAndAnonymizesFrozenResults()
    {
        using var fixture = new MarketFactory(frozen: true, isolateJournal: true, dailyReset: "05:00");
        fixture.Clock.AddMilliseconds(4 * 86_400_000L); // Sunday round, one second before Monday reset in Seoul.
        var log = new SeasonFailureLog();
        using var app = fixture.WithWebHostBuilder(b => b.ConfigureServices(s => s.AddSingleton<ILoggerProvider>(log)));
        using var client = await TradingClient(app);
        using var anonymous = app.CreateClient();
        var market = app.Services.GetRequiredService<MarketLoop>();
        var board = app.Services.GetRequiredService<SeasonBoard>();
        var live = await market.Ranking(default);
        Assert.Equal("2026-11-29", live.Round);
        string owner;
        using (var setup = app.Services.CreateScope())
        {
            var db = setup.ServiceProvider.GetRequiredService<MarketDb>();
            owner = (await db.Users.SingleAsync()).Id;
            await db.Database.ExecuteSqlRawAsync("""
                CREATE TRIGGER reject_season BEFORE INSERT ON SeasonResults
                BEGIN SELECT RAISE(ABORT, 'season fixture failure'); END;
                """);
        }

        await SeasonTrade(market, owner);
        fixture.Clock.AddMilliseconds(1_000);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await log.Failed.Task.WaitAsync(timeout.Token);
        Assert.Equal("2026-W49", (await Get(anonymous, "/api/seasons/current")).GetProperty("season").GetString());

        using var scope = app.Services.CreateScope();
        var results = scope.ServiceProvider.GetRequiredService<MarketDb>();
        var saved = await results.Rounds.Include(r => r.Entries).SingleAsync();
        Assert.Equal(live.Generation, saved.Generation);
        Assert.Equal(20, Assert.Single(saved.Entries).RoundPoints);
        Assert.Empty(await results.SeasonResults.ToArrayAsync());
        await results.Database.ExecuteSqlRawAsync("DROP TRIGGER reject_season");
        Assert.True(await market.Reset(default));
        while (!await results.SeasonResults.AnyAsync(timeout.Token)) await Task.Delay(10, timeout.Token);
        var original = await results.SeasonResults.AsNoTracking().SingleAsync();
        Assert.Equal(("2026-W48", 20, 1, "trader"), (original.Season, original.Points, original.Rank, original.Nickname));
        fixture.Clock.AddMilliseconds(1_000);
        await board.FinalizeEnded(timeout.Token);
        Assert.Equal(original, await results.SeasonResults.AsNoTracking().SingleAsync());

        var history = await Get(anonymous, "/api/seasons");
        Assert.Equal("2026-W48", Assert.Single(history.EnumerateArray()).GetString());
        var past = await Get(client, "/api/seasons/2026-W48");
        SeasonFields(past, "season", "startsRound", "endsRound", "updatedAtUtc", "entries", "me");
        Assert.Equal(DateTime.SpecifyKind(original.EndedAtUtc, DateTimeKind.Utc), past.GetProperty("updatedAtUtc").GetDateTime());
        Assert.Equal(20, past.GetProperty("me").GetProperty("points").GetInt32());
        Assert.DoesNotContain(owner, past.GetRawText(), StringComparison.Ordinal);
        Assert.True(await market.Withdraw(owner, default));
        past = await Get(anonymous, "/api/seasons/2026-W48");
        Assert.Equal(Members.DeletedNickname, past.GetProperty("entries")[0].GetProperty("nickname").GetString());
        Assert.Equal(JsonValueKind.Null, past.GetProperty("me").ValueKind);
        Assert.Equal(owner, (await results.SeasonResults.AsNoTracking().SingleAsync()).MemberId);
    }

    [Fact]
    public async Task StartupFinalizesOldWeeksWithoutWaitingForARoundSave()
    {
        using var app = new MarketFactory(frozen: true, isolateJournal: true);
        Directory.CreateDirectory(Path.GetDirectoryName(app.JournalPath)!);
        var options = new DbContextOptionsBuilder<MarketDb>().UseSqlite(new SqliteConnectionStringBuilder
        {
            DataSource = app.JournalPath + ".db", Pooling = false
        }.ToString()).Options;
        await using (var db = new MarketDb(options))
        {
            await db.Database.MigrateAsync();
            db.Users.Add(SeasonMember("startup-user"));
            db.Rounds.Add(SeasonRound("ended", "2026-11-22", app.Clock.GetUtcNow().UtcDateTime.AddDays(-3), ("startup-user", 50, 0, 1)));
            await db.SaveChangesAsync();
        }
        using var client = app.CreateClient();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var scope = app.Services.CreateScope();
        var results = scope.ServiceProvider.GetRequiredService<MarketDb>();
        while (!await results.SeasonResults.AnyAsync(timeout.Token)) await Task.Delay(10, timeout.Token);
        Assert.Equal("2026-W47", (await results.SeasonResults.SingleAsync()).Season);
    }

    private sealed class SeasonFailureLog : ILoggerProvider, ILogger
    {
        internal TaskCompletionSource Failed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ILogger CreateLogger(string categoryName) => this;
        public void Dispose() { }
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel == LogLevel.Warning;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning && formatter(state, exception).StartsWith("Season finalization deferred", StringComparison.Ordinal))
                Failed.TrySetResult();
        }
    }
}
