using System.Net.Http.Json;
using Hoga.Journal;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Hoga.Server.Tests;

public sealed partial class MarketTests
{
    [Fact]
    public async Task IdempotentOrdersReplayConflictOwnerIsolationAndLegacy()
    {
        using var app = new MarketFactory(frozen: true, isolateJournal: true);
        using var first = app.CreateClient();
        using var second = app.CreateClient();
        await Register(first, "IdemFirst"); await Register(second, "IdemSecond");
        await CsrfHeader(first); await CsrfHeader(second);
        var key = Guid.NewGuid().ToString();
        first.DefaultRequestHeaders.Add("Idempotency-Key", key);
        second.DefaultRequestHeaders.Add("Idempotency-Key", key);
        var body = new { side = "Buy", price = 9900, quantity = 1 };
        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => first.PostAsJsonAsync("/api/orders", body)));
        var json = await responses[0].Content.ReadAsStringAsync();
        foreach (var response in responses) { Assert.True(response.IsSuccessStatusCode); Assert.Equal(json, await response.Content.ReadAsStringAsync()); response.Dispose(); }
        Assert.Single(JournalReader.Read(app.JournalPath).Commands);
        await Code(first.PostAsJsonAsync("/api/orders", new { side = "Buy", price = 9900, quantity = 2 }), 409, "IdempotencyKeyReused");
        await Status(second.PostAsJsonAsync("/api/orders", body), 200);
        first.DefaultRequestHeaders.Remove("Idempotency-Key");
        await Status(first.PostAsJsonAsync("/api/orders", body), 200);
        await Status(first.PostAsJsonAsync("/api/orders", body), 200);
        Assert.Equal(4, JournalReader.Read(app.JournalPath).Commands.Count());
        first.DefaultRequestHeaders.Add("Idempotency-Key", "invalid");
        await Code(first.PostAsJsonAsync("/api/orders", body), 400, "BadRequest");
    }
}

public sealed class OrderIdempotencyTests
{
    [Fact]
    public async Task DisconnectDoesNotCancelSharedCompletionAndConflictDoesNotExecute()
    {
        var store = new OrderIdempotency(TimeProvider.System);
        var key = Guid.NewGuid();
        var finish = new TaskCompletionSource<object>();
        var calls = 0;
        Task<object> Work() { Interlocked.Increment(ref calls); return finish.Task; }
        var first = store.Execute("g", "owner", key, "body", Work);
        using var abort = new CancellationTokenSource(); abort.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first.WaitAsync(abort.Token));
        var retries = Enumerable.Range(0, 20).Select(_ => Task.Run(() => store.Execute("g", "owner", key, "body", Work))).ToArray();
        await Assert.ThrowsAsync<IdempotencyKeyReusedException>(() => store.Execute("g", "owner", key, "different", Work));
        finish.SetResult("original");
        Assert.All(await Task.WhenAll(retries), result => Assert.Equal("original", result));
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task CapacityEvictsOldestCompletedButNeverPendingAndGenerationInvalidates()
    {
        var store = new OrderIdempotency(TimeProvider.System, capacity: 2);
        var a = Guid.NewGuid(); var b = Guid.NewGuid(); var c = Guid.NewGuid();
        Task<object> Value(string text) => Task.FromResult<object>(text);
        await store.Execute("g", "o", a, "b", () => Value("a"));
        var pending = new TaskCompletionSource<object>();
        var retained = store.Execute("g", "o", b, "b", () => pending.Task);
        await store.Execute("g", "o", c, "b", () => Value("c"));
        Assert.Equal("new-a", await store.Execute("g", "o", a, "b", () => Value("new-a")));
        Assert.Same(retained, store.Execute("g", "o", b, "b", () => Value("wrong")));
        pending.SetResult("done"); await retained;
        Assert.Equal("new-generation", await store.Execute("new", "o", b, "b", () => Value("new-generation")));
        var full = new OrderIdempotency(TimeProvider.System, capacity: 1);
        _ = full.Execute("g", "o", a, "b", () => new TaskCompletionSource<object>().Task);
        await Assert.ThrowsAsync<IdempotencyCapacityException>(() => full.Execute("g", "o", b, "b", () => Value("bad")));
    }

    [Fact]
    public async Task ExpiredCompletedKeysCanBeReusedAndFailuresAreReplayed()
    {
        var store = new OrderIdempotency(TimeProvider.System, retention: TimeSpan.Zero);
        var key = Guid.NewGuid();
        await store.Execute("g", "o", key, "b", () => Task.FromResult<object>("first"));
        Assert.Equal("second", await store.Execute("g", "o", key, "b", () => Task.FromResult<object>("second")));
        var failures = new OrderIdempotency(TimeProvider.System);
        var calls = 0;
        Task<object> Fail() { calls++; throw new InvalidOperationException(); }
        await Assert.ThrowsAsync<InvalidOperationException>(() => failures.Execute("g", "o", key, "b", Fail));
        await Assert.ThrowsAsync<InvalidOperationException>(() => failures.Execute("g", "o", key, "b", Fail));
        Assert.Equal(1, calls);
    }
}



