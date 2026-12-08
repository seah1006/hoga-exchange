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
        var clock = new SeasonRetryClock(fixture.Clock);
        using var app = fixture.WithWebHostBuilder(b => b.ConfigureServices(s =>
        {
            s.AddSingleton<ILoggerProvider>(log);
            s.AddSingleton<TimeProvider>(clock);
        }));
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
        Assert.Equal("Season finalization deferred for 2026-W48 (DbUpdateException)",
            await log.Failed.Task.WaitAsync(timeout.Token));
        var nextGeneration = (await market.Ranking(timeout.Token)).Generation;
        Assert.Equal("2026-W49", (await Get(anonymous, "/api/seasons/current")).GetProperty("season").GetString());

        using var scope = app.Services.CreateScope();
        var results = scope.ServiceProvider.GetRequiredService<MarketDb>();
        var saved = await results.Rounds.Include(r => r.Entries).SingleAsync();
        Assert.Equal(live.Generation, saved.Generation);
        Assert.Equal(20, Assert.Single(saved.Entries).RoundPoints);
        Assert.Empty(await results.SeasonResults.ToArrayAsync());
        await results.Database.ExecuteSqlRawAsync("DROP TRIGGER reject_season");
        fixture.Clock.AddMilliseconds(600_000);
        await clock.FireRetry(timeout.Token);
        while (!await results.SeasonResults.AnyAsync(timeout.Token)) await Task.Delay(10, timeout.Token);
        Assert.Equal(nextGeneration, (await market.Ranking(timeout.Token)).Generation);
        Assert.Equal(1, await results.Rounds.CountAsync(timeout.Token));
        var original = await results.SeasonResults.AsNoTracking().SingleAsync();
        Assert.Equal(("2026-W48", 20, 1, "trader"), (original.Season, original.Points, original.Rank, original.Nickname));
        fixture.Clock.AddMilliseconds(1_000);
        await board.FinalizeEnded(timeout.Token);
        Assert.Equal(original, await results.SeasonResults.AsNoTracking().SingleAsync());

        using var historyResponse = await anonymous.GetAsync("/api/seasons");
        Assert.True(historyResponse.Headers.CacheControl?.NoStore);
        Assert.Equal("2026-W48", Assert.Single((await Json(historyResponse)).EnumerateArray()).GetString());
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

    [Fact]
    public async Task FailedWeekDoesNotRollBackOtherWeeksAndEmptyWeekIsRemembered()
    {
        using var fixture = new MarketFactory(frozen: true, isolateJournal: true);
        var log = new SeasonFailureLog();
        using var app = fixture.WithWebHostBuilder(b => b.ConfigureServices(s => s.AddSingleton<ILoggerProvider>(log)));
        using var client = app.CreateClient();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var board = app.Services.GetRequiredService<SeasonBoard>();
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MarketDb>();
        const string user = "week-fixture";
        var end = fixture.Clock.GetUtcNow().UtcDateTime;
        db.Users.Add(SeasonMember(user));
        db.Rounds.AddRange(
            SeasonRound("empty", "2026-11-01", end.AddDays(-24)),
            SeasonRound("will-fail", "2026-11-08", end.AddDays(-17), (user, 30, 0, 1)),
            SeasonRound("will-succeed", "2026-11-15", end.AddDays(-10), (user, 50, 0, 1)));
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER reject_one_season BEFORE INSERT ON SeasonResults WHEN NEW.Season = '2026-W45'
            BEGIN SELECT RAISE(ABORT, 'season fixture failure'); END;
            """, timeout.Token);
        await db.SaveChangesAsync(timeout.Token);
        await board.FinalizeEnded(timeout.Token);
        Assert.Equal("Season finalization deferred for 2026-W45 (DbUpdateException)",
            await log.Failed.Task.WaitAsync(timeout.Token));
        Assert.Equal("2026-W46", (await db.SeasonResults.AsNoTracking().SingleAsync(timeout.Token)).Season);

        // An artificial retroactive insert would populate the empty week if the worker re-queried it.
        db.Set<RoundEntry>().Add(new RoundEntry("empty", 1, user, user, 0, 20_000_000, 1, 50, 0));
        await db.SaveChangesAsync(timeout.Token);
        await db.Database.ExecuteSqlRawAsync("DROP TRIGGER reject_one_season", timeout.Token);
        await board.FinalizeEnded(timeout.Token);
        Assert.Equal(new[] { "2026-W45", "2026-W46" }, await db.SeasonResults.Select(e => e.Season).Order().ToArrayAsync(timeout.Token));
    }

    private sealed class SeasonRetryClock(TestClock clock) : TimeProvider
    {
        private readonly TaskCompletionSource<Action> _retry = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override DateTimeOffset GetUtcNow() => clock.GetUtcNow();
        public override long GetTimestamp() => clock.GetTimestamp();
        public override long TimestampFrequency => clock.TimestampFrequency;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            if (dueTime != TimeSpan.FromMinutes(10) || period != TimeSpan.FromMinutes(10))
                return clock.CreateTimer(callback, state, dueTime, period);
            _retry.TrySetResult(() => callback(state));
            return base.CreateTimer(callback, state, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }

        internal async Task FireRetry(CancellationToken ct) => (await _retry.Task.WaitAsync(ct))();
    }

    private sealed class SeasonFailureLog : ILoggerProvider, ILogger
    {
        internal TaskCompletionSource<string> Failed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ILogger CreateLogger(string categoryName) => this;
        public void Dispose() { }
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel == LogLevel.Warning;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (logLevel != LogLevel.Warning) return;
            var message = formatter(state, exception);
            if (message.StartsWith("Season finalization deferred for ", StringComparison.Ordinal)) Failed.TrySetResult(message);
        }
    }
}
