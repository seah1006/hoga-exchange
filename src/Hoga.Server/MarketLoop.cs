using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Hoga.Server.Operations;
using System.Threading.Channels;
using Hoga.Engine;
using Hoga.Bots;
using Hoga.Journal;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;

namespace Hoga.Server;

internal sealed class MarketOptions
{
    public bool Bots { get; set; } = true;
    public long BotSeed { get; set; } = 42; // 임의 지정
    public double BotIntensity { get; set; } = 1.0;
    public string? DailyResetLocalTime { get; set; } = "05:00"; // Asia/Seoul, 임의 지정

    internal static bool TryParseResetTime(string? value, out TimeOnly localTime) =>
        TimeOnly.TryParseExact(value, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out localTime);
    public long InitialCash { get; set; } = 10_000_000; // 임의 지정
    public long InitialShares { get; set; } = 1_000; // 임의 지정
    public long BasePrice { get; set; } = 10_000;
    public int Speed { get; set; } = 1;
    public int RequestTimeoutMs { get; set; } = 5000;
    public bool AllowMissingRoundMetadata { get; set; }
    public string JournalPath { get; set; } = "data/journal/market.jsonl";

    // 서버 입력 한도(임의 지정, KRX 규칙 아님). 엔진·저널에 닿기 전에 막아 호가 합계 오버플로를 차단한다(REVIEW-5 P0-1).
    public long MaxOrderQuantity { get; set; } = 1_000_000;
}

internal sealed class MarketUnavailableException(Exception? inner = null)
    : Exception("The market loop is unavailable.", inner);

internal sealed partial class MarketLoop(
    IOptions<MarketOptions> configuration, IWebHostEnvironment environment, TimeProvider time,
    IHubContext<MarketHub> hub, ILogger<MarketLoop> logger, IServiceScopeFactory scopes, MarketMetrics metrics,
    IRoundBackupTrigger backup) : BackgroundService
{
    private static readonly TimeSpan Cadence = TimeSpan.FromMilliseconds(100);
    private readonly Channel<IRequest> _requests = Channel.CreateBounded<IRequest>(new BoundedChannelOptions(1024)
    {
        SingleReader = true, FullMode = BoundedChannelFullMode.Wait, AllowSynchronousContinuations = false
    });

    // Only ExecuteAsync and work run by it access the engine, journal, and projections.
    private readonly ConcurrentDictionary<string, Subscription> _subscriptions = new(StringComparer.Ordinal);
    private MatchingEngine _engine = null!;
    private MarketProjection _projection = null!;
    private JournalWriter? _writer;
    private JournalHeader _header = null!;
    private string _path = null!;
    private long _seq, _timeAtStart, _timeOrigin, _lastBroadcast;
    private bool _restored, _snapshotPending, _broadcastStarted;
    private CancellationToken _stopping;
    private readonly SemaphoreSlim _expiredRead = new(1); // 임의 지정: cap concurrent journal scans.
    private LiveBots? _bots;
    private long _nextBotTick;
    private bool _botBatchQueued;
    private long _generation;
    private TimeOnly? _resetTime;
    private DateTimeOffset? _nextDailyReset;
    private TimeZoneInfo? _seoul;

    internal Task<long> Health(CancellationToken ct) => Read(() => _seq, ct);

    internal Task<bool> Reset(CancellationToken ct) => Invoke(() => ResetMarket("Admin", time.GetUtcNow()), ct);

    internal Task SelectScenario(Scenario scenario, CancellationToken ct) => Invoke(async () =>
    {
        if (_bots is not null)
        {
            var checkpoint = CheckpointBots(LogicalNow(), scenario);
            await ApplyBotTransition(checkpoint, ApplyLiveBotCommand);
        }
        return true;
    }, ct);

    internal Task<T> Read<T>(Func<T> work, CancellationToken ct) =>
        Invoke(() => ValueTask.FromResult(work()), ct, readOnly: true);

    internal Task<object> Place(string owner, Side side, long price, long quantity, CancellationToken ct) => InvokeOrder<object>(async () =>
    {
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
    }, ct);

    internal Task<object?> Cancel(string owner, string id, CancellationToken ct) => InvokeOrder<object?>(async () =>
    {
        if (!_projection.OwnsOrder(id, owner)) return (object?)null;
        var events = await Process(new CancelOrder(id, checked(_seq + 1), LogicalNow()));
        var failure = events.OfType<OrderRejected>().SingleOrDefault();
        return (object?)new { orderId = id, cancelled = failure is null, reason = failure?.Reason.ToString() };
    }, ct);

    internal async Task<(object? Result, bool Expired)> ExplainOrder(string owner, string id, CancellationToken ct)
    {
        var (result, seq, generation) = await Read(() =>
        {
            var prefix = OrderIdPrefix;
            var candidate = id.StartsWith(prefix, StringComparison.Ordinal) &&
                long.TryParse(id.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var sequence) &&
                _projection.MayHaveExpired(sequence) && id == OrderId(sequence) ? sequence : 0;
            return (_projection.OwnsOrder(id, owner) ? _projection.Explain(_engine, id) : null, candidate, _generation);
        }, ct);
        if (result is not null || seq == 0) return (result, false);
        // No unbounded tombstones: verify against disk outside the market loop.
        await _expiredRead.WaitAsync(ct);
        try
        {
            if (generation != _generation) return (null, false);
            var expired = await Task.Run(() => JournalReader.Read(_path).Commands
                .TakeWhile(c => { ct.ThrowIfCancellationRequested(); return c.Sequence <= seq; })
                .Any(c => c.Sequence == seq && c is PlaceLimitOrder p && p.OrderId == id && p.AccountId == owner), ct);
            return (null, expired);
        }
        finally { _expiredRead.Release(); }
    }

    internal Task<object> Hash(CancellationToken ct) => Read<object>(() => new
    {
        seq = _seq, stateHash = _engine.ComputeStateHash(), ledgerHash = _ledger.Hash(), restoredFromJournal = _restored
    }, ct);

    internal async Task<bool> Subscribe(string id, string? owner, string? stamp, CancellationToken ct, Action? abort = null)
    {
        var subscription = new Subscription();
        var registered = false;
        try
        {
            var initial = await Invoke(async () =>
            {
                if (owner is not null)
                {
                    using var scope = scopes.CreateScope();
                    var users = scope.ServiceProvider.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<Member>>();
                    if (await users.FindByIdAsync(owner) is not { } member || member.SecurityStamp != stamp || _withdrawn.Contains(owner))
                        owner = null;
                }
                ct.ThrowIfCancellationRequested();
                var history = _projection.Candles.Select(p => ("candle", p))
                    .Concat(_projection.Trades.Select(p => ("trade", p)))
                    .Append(("bookSnapshot", _projection.Snapshot(_engine, _seq))).ToList();
                if (owner is not null) history.Add(("accountUpdate", AccountView(owner)));
                // Both the copied initial state and registration share the market's single-writer boundary.
                if (!_subscriptions.TryAdd(id, subscription)) throw new InvalidOperationException("Duplicate market subscription.");
                if (subscription.Closed) _subscriptions.TryRemove(new KeyValuePair<string, Subscription>(id, subscription));
                else if (owner is not null) _online[id] = owner;
                return history;
            }, ct, readOnly: true);
            registered = true;
            _ = Deliver(id, subscription, initial, ct, abort);
            return await subscription.Initial.Task.WaitAsync(ct);
        }
        finally
        {
            if (!registered)
            {
                subscription.Close();
                _subscriptions.TryRemove(new KeyValuePair<string, Subscription>(id, subscription));
            }
        }
    }

    internal async Task Disconnect(string id)
    {
        if (_subscriptions.TryRemove(id, out var subscription)) subscription.Close();
        await Unsubscribe(id);
    }

    private async Task Deliver(string id, Subscription subscription, List<(string Name, object Payload)> initial,
        CancellationToken ct, Action? abort)
    {
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(_stopping, ct);
        try
        {
            var client = hub.Clients.Client(id);
            using (var send = Deadline())
                foreach (var (name, payload) in initial) await Send(name, payload, send.Token);
            subscription.Initial.TrySetResult(true);
            await foreach (var (name, payload) in subscription.Pending.Reader.ReadAllAsync(lifetime.Token))
            {
                if (subscription.Closed) break;
                using var send = Deadline();
                await Send(name, payload, send.Token);
            }

            CancellationTokenSource Deadline()
            {
                var send = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
                send.CancelAfter(TimeSpan.FromSeconds(1));
                return send;
            }
            Task Send(string name, object payload, CancellationToken token) =>
                client.SendAsync(name, payload, token).WaitAsync(token);
        }
        catch (Exception ex)
        {
            if (!lifetime.IsCancellationRequested)
            {
                logger.LogWarning("Market subscription delivery failed ({FailureType})", ex.GetType().Name);
                abort?.Invoke();
            }
        }
        finally
        {
            subscription.Initial.TrySetResult(false);
            _subscriptions.TryRemove(new KeyValuePair<string, Subscription>(id, subscription));
            subscription.Close();
        }
    }

    private sealed class Subscription
    {
        internal TaskCompletionSource<bool> Initial { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal Channel<(string Name, object Payload)> Pending { get; } =
            Channel.CreateBounded<(string, object)>(new BoundedChannelOptions(256) // 임의 지정: pending live messages per connection.
            {
                SingleReader = true, FullMode = BoundedChannelFullMode.Wait, AllowSynchronousContinuations = false
            });

        private int _closed;
        internal bool Closed => Volatile.Read(ref _closed) != 0;
        internal void Close()
        {
            Interlocked.Exchange(ref _closed, 1);
            Pending.Writer.TryComplete();
        }

        internal void Enqueue(string name, object payload)
        {
            if (!Closed && !Pending.Writer.TryWrite((name, payload)))
                Pending.Writer.TryComplete(new InvalidOperationException("Market delivery queue full."));
        }
    }

    internal Task Crash(CancellationToken ct) => Invoke(async () =>
    {
        var before = _engine.ComputeStateHash();
        var beforeLedger = _ledger.Hash();
        _writer!.Dispose();
        _writer = null;
        _engine = null!;
        _projection = null!;
        _bots = CreateBots();
        await Restore(ReadBotCheckpoint());
        var after = _engine.ComputeStateHash();
        logger.LogInformation("Crash simulation: seq={Sequence}, before={BeforeHash}, after={AfterHash}", _seq, before, after);
        if (!StringComparer.Ordinal.Equals(before, after) || beforeLedger != _ledger.Hash()) throw new InvalidDataException("Crash recovery hash mismatch.");
        return true;
    }, ct);

    private async Task<T> InvokeOrder<T>(Func<ValueTask<T>> work, CancellationToken ct)
    {
        var generation = Volatile.Read(ref _generation);
        var response = await Invoke<(bool Stale, T Result)>(async () => generation == _generation
            ? (false, await work())
            : (true, default!), ct);
        if (response.Stale)
            throw new MarketUnavailableException(new InvalidOperationException("The market generation changed before processing."));
        return response.Result;
    }

    private async Task<T> Invoke<T>(Func<ValueTask<T>> work, CancellationToken ct, bool readOnly = false, bool waitForCompletion = false)
    {
        ct.ThrowIfCancellationRequested();
        var request = new Request<T>(work, readOnly);
        if (waitForCompletion)
        {
            try { await _requests.Writer.WriteAsync(request, ct); }
            catch (ChannelClosedException ex) { throw new MarketUnavailableException(ex); }
            return await request.Completion.Task;
        }
        if (!_requests.Writer.TryWrite(request)) throw new MarketUnavailableException();
        try { return await request.Completion.Task.WaitAsync(TimeSpan.FromMilliseconds(configuration.Value.RequestTimeoutMs), ct); }
        catch (Exception ex) when (ex is TimeoutException or OperationCanceledException)
        {
            request.SkipIfQueued();
            throw;
        }
    }

    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            _path = Path.GetFullPath(configuration.Value.JournalPath, environment.ContentRootPath);
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            _header = JournalHeader.Create(configuration.Value.BasePrice, new TickSizeTable());
            _bots = CreateBots();
            BotCheckpoint? checkpoint = null;
            if (File.Exists(_path))
            {
                _header = _header with { MarketGeneration = JournalReader.Read(_path).Header.MarketGeneration };
                checkpoint = ReadBotCheckpoint();
                await Restore(checkpoint);
            }
            else StartEmpty(time.GetUtcNow());
            RestartClock(checkpoint);
            if (MarketOptions.TryParseResetTime(configuration.Value.DailyResetLocalTime, out var localTime))
            {
                _seoul = TimeZoneInfo.FindSystemTimeZoneById("Asia/Seoul");
                _resetTime = localTime;
                ScheduleDailyReset(time.GetUtcNow());
            }
            await base.StartAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            _writer?.Dispose();
            logger.LogCritical("Market startup refused ({FailureType}): check journal, matching .round, and ledger invariants", ex.GetType().Name);
            throw;
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _stopping = stoppingToken;
        metrics.ObserveQueue(() => _requests.Reader.Count);
        try
        {
            using var timer = new PeriodicTimer(Cadence, time);
            var tick = timer.WaitForNextTickAsync(stoppingToken).AsTask();
            var ready = _requests.Reader.WaitToReadAsync(stoppingToken).AsTask();
            while (!stoppingToken.IsCancellationRequested)
            {
                await Task.WhenAny(tick, ready);
                if (tick.IsCompleted)
                {
                    if (!await tick) break;
                    await OnTick();
                    tick = timer.WaitForNextTickAsync(stoppingToken).AsTask();
                }
                if (ready.IsCompleted)
                {
                    if (!await ready) break;
                    if (_requests.Reader.TryRead(out var request)) await request.Run();
                    ready = _requests.Reader.WaitToReadAsync(stoppingToken).AsTask();
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
        catch (Exception ex)
        {
            logger.LogCritical("Market loop stopped unexpectedly ({FailureType})", ex.GetType().Name);
            throw;
        }
        finally
        {
            _requests.Writer.TryComplete();
            while (_requests.Reader.TryRead(out var request)) request.Fail(new MarketUnavailableException());
            _writer?.Dispose();
        }
    }

    private LiveBots? CreateBots() => configuration.Value.Bots
        ? new(configuration.Value.BotSeed, configuration.Value.BasePrice, configuration.Value.BotIntensity) : null;

    private string OrderIdPrefix => _header.MarketGeneration is { } generation ? $"o-{generation:N}-" : "o-";
    private string OrderId(long sequence) => OrderIdPrefix + sequence.ToString(CultureInfo.InvariantCulture);

    private void StartEmpty(DateTimeOffset now)
    {
        _header = _header with { MarketGeneration = Guid.NewGuid() };
        LoadRound(now);
        _writer = new JournalWriter(_path, _header);
        _engine = _header.CreateEngine();
        _projection = new();
        _seq = 0;
        RefreshRanking(now);
        _restored = _snapshotPending = _broadcastStarted = false;
        logger.LogInformation("Market started: restoredFromJournal=false, seq=0");
    }

    private void RestartClock(BotCheckpoint? checkpoint = null)
    {
        _timeAtStart = Math.Max(_projection.LogicalTimeMs, checkpoint?.At ?? 0);
        _timeOrigin = time.GetTimestamp();
        _nextBotTick = checkpoint is null ? (_timeAtStart / LiveBots.TickMs + 1) * LiveBots.TickMs
            : checkpoint.NextTick + (checkpoint.Selection is null ? LiveBots.TickMs : 0);
    }

    private void ScheduleDailyReset(DateTimeOffset now)
    {
        var local = TimeZoneInfo.ConvertTime(now, _seoul!);
        var target = local.Date + _resetTime!.Value.ToTimeSpan();
        if (target <= local.DateTime) target = target.AddDays(1);
        _nextDailyReset = TimeZoneInfo.ConvertTimeToUtc(target, _seoul!);
    }

    private async ValueTask<bool> ResetMarket(string reason, DateTimeOffset now)
    {
        // The expired-order reader opens the live journal outside this queue. Drain that single reader
        // before rotating (Windows disallows renaming a file with its read handle open).
        await _expiredRead.WaitAsync(_stopping);
        try
        {
            if (!await SaveRound(now)) return false;
            var previousRoundPath = RoundPath;
            var directory = Path.GetDirectoryName(_path)!;
            var journalName = Path.GetFileName(_path);
            // Preserve default archives (including operations backups); custom names have a separate namespace.
            var archivePrefix = journalName == "market.jsonl" ? "market-" : journalName + ".archive-";
            var archiveTime = TimeZoneInfo.ConvertTime(now, _seoul ?? TimeZoneInfo.FindSystemTimeZoneById("Asia/Seoul"));
            string archive;
            do
            {
                archive = Path.Combine(directory, archivePrefix + archiveTime.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".jsonl");
                archiveTime = archiveTime.AddSeconds(1); // Same-second admin resets must never overwrite an archive.
            }
            while (File.Exists(archive));
            _writer!.Dispose();
            _writer = null;
            try { File.Move(_path, archive); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning("Market reset cancelled: could not archive the current journal ({FailureType})", ex.GetType().Name);
                _writer = JournalWriter.OpenExisting(_path, _header);
                if (_writer.LastSequence != _seq)
                    throw new InvalidDataException("Journal sequence changed during failed rotation.");
                return false;
            }
            Interlocked.Increment(ref _generation);
            StartEmpty(now);
            try { File.Delete(previousRoundPath); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { logger.LogWarning("Could not prune previous round metadata"); }
            _bots = CreateBots();
            RestartClock();
            foreach (var old in Directory.EnumerateFiles(directory, archivePrefix + "????????-??????.jsonl")
                .Where(p => p != _path && p != archive)
                .Where(p => Path.GetFileName(p).StartsWith(archivePrefix, StringComparison.Ordinal) &&
                    DateTime.TryParseExact(Path.GetFileName(p).AsSpan(archivePrefix.Length), "yyyyMMdd-HHmmss'.jsonl'",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                .OrderDescending(StringComparer.Ordinal).Skip(1)) // 임의 지정: retain this archive plus the latest previous one.
            {
                try { File.Delete(old); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                { logger.LogWarning("Could not prune old market journal ({FailureType})", ex.GetType().Name); }
            }
        }
        finally { _expiredRead.Release(); }
        backup.AfterReset(time.GetUtcNow());
        await Broadcast("marketReset", new { symbol = "HOGA", atUtc = now.UtcDateTime, reason });
        foreach (var id in _online.Values.Distinct(StringComparer.Ordinal)) QueueAccount(id);
        _snapshotPending = true;
        await PublishSnapshotIfDue();
        return true;
    }

    private sealed record BotCheckpoint(Guid? Generation, long Sequence, long At, long NextTick,
        Scenario? Selection, long Seed, double Intensity, LiveBots.State State);

    private string BotStatePath => _path + ".bots";

    private BotCheckpoint? ReadBotCheckpoint()
    {
        if (_bots is null || !File.Exists(BotStatePath)) return null;
        var checkpoint = JsonSerializer.Deserialize<BotCheckpoint>(File.ReadAllBytes(BotStatePath))
            ?? throw new InvalidDataException("Missing bot checkpoint.");
        if (checkpoint.Generation != _header.MarketGeneration) return null;
        if (checkpoint.Seed != configuration.Value.BotSeed || checkpoint.Intensity != configuration.Value.BotIntensity)
            throw new InvalidDataException("Bot seed or intensity differs from the current round checkpoint.");
        return checkpoint;
    }

    private BotCheckpoint CheckpointBots(long at, Scenario? selection)
    {
        // Record intent and the pre-transition strategy state before any journal append.
        // A process crash leaves either the previous checkpoint or this complete checkpoint.
        var state = new BotCheckpoint(_header.MarketGeneration, _seq, at, _nextBotTick,
            selection, configuration.Value.BotSeed, configuration.Value.BotIntensity, _bots!.Capture());
        var temp = BotStatePath + ".tmp";
        using (var file = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(file, state);
            file.Flush(flushToDisk: true);
        }
        File.Move(temp, BotStatePath, overwrite: true);
        return state;
    }

    private async Task Restore(BotCheckpoint? checkpoint)
    {
        LoadRound(time.GetUtcNow(), restoring: true);
        _writer = JournalWriter.OpenExisting(_path, _header);
        _engine = _header.CreateEngine();
        _projection = new();
        using var commands = JournalReader.Read(_path, expectedHeader: _header).Commands.GetEnumerator();
        var hasCommand = commands.MoveNext();
        if (checkpoint is not null)
        {
            if (checkpoint.Sequence < 0 || checkpoint.Sequence > _writer.LastSequence)
                throw new InvalidDataException("Bot checkpoint is outside the active journal.");
            while (hasCommand && commands.Current.Sequence <= checkpoint.Sequence) ReplayNext();
            _bots!.Restore(checkpoint.State);
            // Re-run the single saved tick/selection at its original journal boundary. Its recorded prefix
            // must match exactly; after EOF only the missing suffix is durably appended.
            await ApplyBotTransition(checkpoint, expected =>
            {
                if (hasCommand)
                {
                    if (expected != commands.Current)
                        throw new InvalidDataException("Bot checkpoint does not match the active journal.");
                    ReplayNext();
                }
                else
                {
                    _writer.Append(expected);
                    Replay(expected);
                }
                return Task.CompletedTask;
            });
        }
        while (hasCommand) ReplayNext();
        _ledger.VerifyOpenHolds();
        _restored = true;
        RefreshRanking(time.GetUtcNow());
        logger.LogInformation("Market restored: restoredFromJournal=true, seq={Sequence}, hash={Hash}", _seq, _engine.ComputeStateHash());

        void ReplayNext()
        {
            Replay(commands.Current);
            hasCommand = commands.MoveNext();
        }
        void Replay(OrderCommand command)
        {
            var events = _engine.Process(command);
            _seq = command.Sequence;
            _bots?.Observe(command, events);
            _projection.Apply(command, events, publish: false);
            _ledger.Apply(command, events);
        }
    }

    private long LogicalNow() => checked(_timeAtStart + (long)time.GetElapsedTime(_timeOrigin).TotalMilliseconds * configuration.Value.Speed);

    private async Task OnTick()
    {
        if (_nextDailyReset is { } due && time.GetUtcNow() is var now && now >= due)
        {
            if (await ResetMarket("Daily", now))
            {
                ScheduleDailyReset(now);
            }
            else _nextDailyReset = now.AddMinutes(5); // 임의 지정: avoid hammering a failing filesystem.
        }
        if (time.GetElapsedTime(_lastRanking) >= TimeSpan.FromSeconds(10)) RefreshRanking(time.GetUtcNow());
        // Continuous matching does not require periodic input. Avoid idle writes and sequence/hash churn.
        if (_projection.Vi is not null)
            await Process(new AdvanceTime(checked(_seq + 1), LogicalNow()));
        if (_bots is not null && !_botBatchQueued && _nextBotTick <= LogicalNow())
            _botBatchQueued = _requests.Writer.TryWrite(new BotBatch(RunBotTicks));
        await PublishSnapshotIfDue();
    }

    private async Task RunBotTicks()
    {
        _botBatchQueued = false;
        var now = LogicalNow();
        // At most one bounded batch is queued; yield to REST after each batch.
        for (var i = 0; i < 20 && _nextBotTick <= now && !_stopping.IsCancellationRequested; i++)
        {
            var tick = _nextBotTick;
            // Even idle active scenarios need a durable clock; coalesce idle ticks while catching up.
            var lastInBatch = i == 19 || tick + LiveBots.TickMs > now;
            if (_bots!.ChangesOnTick(tick) || lastInBatch && _bots.CurrentScenario != Scenario.Calm)
            {
                var checkpoint = CheckpointBots(tick, selection: null);
                await ApplyBotTransition(checkpoint, ApplyLiveBotCommand);
            }
            _nextBotTick += LiveBots.TickMs;
        }
    }

    private ValueTask ApplyBotTransition(BotCheckpoint checkpoint, Func<OrderCommand, Task> apply)
    {
        var at = checkpoint.At;
        Task Cancel(string id) => apply(new CancelOrder(id, checked(_seq + 1), Math.Max(at, _projection.LogicalTimeMs)));
        Task Place(string account, Side side, long price, long quantity)
        {
            var next = checked(_seq + 1);
            return apply(new PlaceLimitOrder(OrderId(next), side, price, quantity,
                "bot:" + account, next, Math.Max(at, _projection.LogicalTimeMs)));
        }
        return checkpoint.Selection is { } scenario ? _bots!.Select(scenario, at, Cancel)
            : _bots!.Step(at, _engine, Cancel, Place);
    }

    private async Task ApplyLiveBotCommand(OrderCommand command) => await Process(command);

    private async Task<IReadOnlyList<EngineEvent>> Process(OrderCommand command)
    {
        var phaseStarted = Stopwatch.GetTimestamp();
        _writer!.Append(command);
        metrics.JournalElapsed(phaseStarted);
        phaseStarted = Stopwatch.GetTimestamp();
        var events = _engine.Process(command);
        metrics.EngineElapsed(phaseStarted);
        metrics.Observe(command, events);
        _seq = command.Sequence;
        _bots?.Observe(command, events);
        var messages = _projection.Apply(command, events, publish: true);
        var accounts = _ledger.Apply(command, events);
        if (events.Any(e => e is not OrderRejected) || command is AdvanceTime) _snapshotPending = true;
        foreach (var (name, payload) in messages) await Broadcast(name, payload);
        foreach (var id in accounts) QueueAccount(id);
        await PublishSnapshotIfDue();
        return events;
    }

    private async Task PublishSnapshotIfDue()
    {
        if (!_snapshotPending || (_broadcastStarted && time.GetElapsedTime(_lastBroadcast) < Cadence)) return;
        _snapshotPending = false;
        _lastBroadcast = time.GetTimestamp();
        _broadcastStarted = true;
        await Broadcast("bookSnapshot", _projection.Snapshot(_engine, _seq));
    }

    private Task Broadcast(string name, object payload)
    {
        foreach (var (_, subscription) in _subscriptions) subscription.Enqueue(name, payload);
        return Task.CompletedTask;
    }

    private void QueueAccount(string owner)
    {
        object? payload = null;
        foreach (var (id, account) in _online)
            if (account == owner && _subscriptions.TryGetValue(id, out var subscription))
                subscription.Enqueue("accountUpdate", payload ??= AccountView(owner));
    }

    private interface IRequest
    {
        Task Run();
        void Fail(Exception ex);
    }

    private sealed class BotBatch(Func<Task> run) : IRequest
    {
        public Task Run() => run();
        public void Fail(Exception ex) { }
    }

    private sealed class Request<T>(Func<ValueTask<T>> work, bool readOnly) : IRequest
    {
        private int _claimed;
        public TaskCompletionSource<T> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public void SkipIfQueued() => Interlocked.CompareExchange(ref _claimed, 1, 0);
        public void Fail(Exception ex)
        {
            if (Interlocked.CompareExchange(ref _claimed, 1, 0) == 0) Completion.TrySetException(ex);
        }
        public async Task Run()
        {
            if (Interlocked.CompareExchange(ref _claimed, 1, 0) != 0) return;
            try { Completion.TrySetResult(await work()); }
            catch (Exception ex)
            {
                Completion.TrySetException(new MarketUnavailableException(ex));
                if (readOnly) return;
                // An input may have reached disk; never continue against partially applied state.
                throw;
            }
        }
    }
}
