using System.Text.Json;
using System.Threading.Channels;
using Hoga.Engine;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Hoga.Server.Tests;

public sealed partial class MarketTests
{
    [Fact]
    public async Task SlowInitialHistoryDoesNotBlockOtherClientsOrOrdersAndCannotBeOvertaken()
    {
        using var factory = new MarketFactory(frozen: true);
        var hub = new TestHub();
        using var app = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.AddSingleton<IHubContext<MarketHub>>(hub)));
        var loop = app.Services.GetRequiredService<MarketLoop>();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var ct = timeout.Token;
        var slow = loop.Subscribe("slow", null, null, ct);
        try
        {
            await hub.SlowStarted.Task.WaitAsync(ct);
            Assert.True(await loop.Subscribe("fast", null, null, ct));
            var order = JsonSerializer.SerializeToElement(await loop.Place("rest", Side.Buy, 10_000, 1, ct));
            Assert.True(order.GetProperty("accepted").GetBoolean());
            Assert.Equal(("bookSnapshot", 0L), await hub.Fast.Reader.ReadAsync(ct));
            Assert.Equal(("bookSnapshot", 1L), await hub.Fast.Reader.ReadAsync(ct));
            Assert.False(slow.IsCompleted);
            hub.ReleaseSlow.TrySetResult();
            Assert.True(await slow);
            Assert.Equal(("bookSnapshot", 0L), await hub.Slow.Reader.ReadAsync(ct));
            Assert.Equal(("bookSnapshot", 1L), await hub.Slow.Reader.ReadAsync(ct));
        }
        finally
        {
            hub.ReleaseSlow.TrySetResult();
            await loop.Disconnect("fast");
            await loop.Disconnect("slow");
        }
    }

    [Fact]
    public async Task DailyResetRejectsAnOrderAndCancelAlreadyQueuedForTheOldMarket()
    {
        using var app = new MarketFactory(frozen: true, isolateJournal: true, dailyReset: "05:00");
        var loop = app.Services.GetRequiredService<MarketLoop>();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var ct = timeout.Token;
        var original = JsonSerializer.SerializeToElement(await loop.Place("rest", Side.Buy, 10_000, 1, ct));
        var id = original.GetProperty("orderId").GetString()!;
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var blocker = loop.Read(() => { entered.TrySetResult(); release.Wait(ct); return true; }, ct);
        try
        {
            await entered.Task.WaitAsync(ct);
            var order = loop.Place("rest", Side.Buy, 10_000, 1, ct);
            var cancel = loop.Cancel("rest", id, ct);
            app.Clock.AddMilliseconds(1_000);
            // The fake wall clock crosses 05:00 while a real PeriodicTimer cadence can elapse behind the gate.
            await Task.Delay(250, ct);
            release.Set();
            await blocker;
            await Assert.ThrowsAsync<MarketUnavailableException>(() => order);
            await Assert.ThrowsAsync<MarketUnavailableException>(() => cancel);
            Assert.Equal(0, await loop.Health(ct));
            Assert.Single(app.Archives());
            Assert.True(JsonSerializer.SerializeToElement(await loop.Place("rest", Side.Buy, 10_000, 1, ct))
                .GetProperty("accepted").GetBoolean());
        }
        finally { release.Set(); }
    }

    [Fact]
    public async Task ResetPrunesOnlyArchivesForTheConfiguredJournal()
    {
        using var directory = new TempMarketDirectory();
        var path = Path.Combine(directory.Path, "market-a.jsonl");
        var foreign = Path.Combine(directory.Path, "market-b.jsonl.archive-20260101-000000.jsonl");
        var legacy = Path.Combine(directory.Path, "market-20260101-000000.jsonl");
        var invalid = Path.Combine(directory.Path, "market-a.jsonl.archive-20260199-000000.jsonl");
        foreach (var file in new[] { foreign, legacy, invalid }) File.WriteAllText(file, "untouched");
        using var app = new MarketFactory(path, frozen: true);
        var loop = app.Services.GetRequiredService<MarketLoop>();
        for (var i = 0; i < 3; i++) Assert.True(await loop.Reset(default));
        Assert.Equal(3, Directory.GetFiles(directory.Path, "market-a.jsonl.archive-*.jsonl").Length);
        foreach (var file in new[] { foreign, legacy, invalid }) Assert.Equal("untouched", File.ReadAllText(file));
    }

    private sealed class TempMarketDirectory : IDisposable
    {
        internal string Path { get; } = Directory.CreateTempSubdirectory("hoga-market-").FullName;
        public void Dispose()
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            Directory.Delete(Path, recursive: true);
        }
    }

    private sealed class TestHub : IHubContext<MarketHub>, IHubClients
    {
        public TaskCompletionSource SlowStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseSlow { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Channel<(string, long)> Slow { get; } = Channel.CreateUnbounded<(string, long)>();
        public Channel<(string, long)> Fast { get; } = Channel.CreateUnbounded<(string, long)>();
        public IHubClients Clients => this;
        public IGroupManager Groups => throw new NotSupportedException();
        public IClientProxy Client(string id) => new TestClient(this, id == "slow");
        public IClientProxy All => throw new NotSupportedException();
        public IClientProxy AllExcept(IReadOnlyList<string> ids) => throw new NotSupportedException();
        IClientProxy IHubClients<IClientProxy>.Clients(IReadOnlyList<string> ids) => throw new NotSupportedException();
        public IClientProxy Group(string group) => throw new NotSupportedException();
        IClientProxy IHubClients<IClientProxy>.Groups(IReadOnlyList<string> groups) => throw new NotSupportedException();
        public IClientProxy GroupExcept(string group, IReadOnlyList<string> ids) => throw new NotSupportedException();
        public IClientProxy User(string id) => throw new NotSupportedException();
        public IClientProxy Users(IReadOnlyList<string> ids) => throw new NotSupportedException();

        private sealed class TestClient(TestHub hub, bool slow) : IClientProxy
        {
            public async Task SendCoreAsync(string method, object?[] args, CancellationToken ct = default)
            {
                if (slow)
                {
                    hub.SlowStarted.TrySetResult();
                    await hub.ReleaseSlow.Task.WaitAsync(ct);
                }
                var seq = JsonSerializer.SerializeToElement(args[0]).GetProperty("seq").GetInt64();
                await (slow ? hub.Slow : hub.Fast).Writer.WriteAsync((method, seq), ct);
            }
        }
    }
}
