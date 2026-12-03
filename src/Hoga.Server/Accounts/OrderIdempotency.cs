using Hoga.Engine;

namespace Hoga.Server;

internal sealed class IdempotencyKeyReusedException : Exception;
internal sealed class IdempotencyCapacityException : Exception;

internal sealed class OrderIdempotency(TimeProvider time, int capacity = 10_000, TimeSpan? retention = null)
{
    private sealed record Entry(string Body, long Sequence, TaskCompletionSource<object> Completion)
    {
        internal DateTimeOffset? Finished { get; set; }
    }
    private readonly object _gate = new();
    private readonly Dictionary<(string Owner, Guid Key), Entry> _entries = [];
    private string? _generation;
    private long _sequence;

    internal Task<object> Execute(string generation, string owner, Guid key, string body, Func<Task<object>> work)
    {
        Entry entry;
        lock (_gate)
        {
            if (_generation != generation) { _entries.Clear(); _generation = generation; }
            var now = time.GetUtcNow();
            foreach (var expired in _entries.Where(p => p.Value.Finished is { } at && now - at >= (retention ?? TimeSpan.FromMinutes(10))).Select(p => p.Key).ToArray())
                _entries.Remove(expired);
            if (_entries.TryGetValue((owner, key), out var old))
                return old.Body == body ? old.Completion.Task : Task.FromException<object>(new IdempotencyKeyReusedException());
            while (_entries.Count >= capacity)
            {
                var completed = _entries.Where(p => p.Value.Completion.Task.IsCompleted).OrderBy(p => p.Value.Sequence).FirstOrDefault();
                if (completed.Value is null) return Task.FromException<object>(new IdempotencyCapacityException());
                _entries.Remove(completed.Key);
            }
            entry = new(body, ++_sequence, new(TaskCreationOptions.RunContinuationsAsynchronously));
            _entries.Add((owner, key), entry);
        }
        _ = Complete();
        return entry.Completion.Task;

        async Task Complete()
        {
            try
            {
                var result = await work();
                lock (_gate) { entry.Finished = time.GetUtcNow(); entry.Completion.TrySetResult(result); }
            }
            catch (Exception ex)
            {
                lock (_gate) { entry.Finished = time.GetUtcNow(); entry.Completion.TrySetException(ex); }
            }
        }
    }
}

internal sealed partial class MarketLoop
{
    // Keep completion independent of HTTP cancellation/timeout. Only this loop mutates the engine.
    internal async Task<object> PlaceIdempotent(OrderIdempotency keys, Guid key, string owner, Side side, long price, long quantity)
    {
        var result = await Invoke(async () =>
        {
            try { return await keys.Execute(Generation, owner, key, $"{side}:{price}:{quantity}", async () =>
        {
            // Mirrors Place; this partial extension avoids editing TASK-014's MarketLoop.cs.
            var next = checked(_seq + 1);
            var id = OrderId(next);
            if (_withdrawn.Contains(owner)) return (object)new { orderId = (string?)null, accepted = false, reason = "UnknownOrder", ruleId = (string?)null };
            var command = new PlaceLimitOrder(id, side, price, quantity, owner, next, LogicalNow());
            if (_ledger.Check(command) is { } reason)
                return (object)new { orderId = (string?)null, accepted = false, reason, ruleId = (string?)null };
            var events = await Process(command);
            var failure = events.OfType<OrderRejected>().SingleOrDefault();
            return (object)new { orderId = failure is null ? id : null, accepted = failure is null,
                reason = failure?.Reason.ToString(), ruleId = failure?.RuleId };
        }); }
            catch (IdempotencyKeyReusedException ex) { return (object)ex; }
            catch (IdempotencyCapacityException ex) { return (object)ex; }
        }, CancellationToken.None, waitForCompletion: true);
        if (result is IdempotencyKeyReusedException reused) throw reused;
        if (result is IdempotencyCapacityException) throw new MarketUnavailableException();
        return result;
    }
}


