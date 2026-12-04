using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Hoga.Server.Operations;

internal interface IOpsDemoState
{
    (int Speed, int Participants) Read();
}

internal sealed class ConfiguredOpsDemoState(IOptions<MarketOptions> options) : IOpsDemoState
{
    public (int Speed, int Participants) Read() => (options.Value.Speed, 0);
}

internal sealed record OpsMarket(long Seq, string StateHash, string LedgerHash, string Round, long JournalBytes,
    bool RestoredFromJournal);
internal sealed record OpsBackup(DateTime? LastCompletedAtUtc, int Files, long LastBytes);
internal sealed record OpsHistory(DateTimeOffset AtUtc, double OrdersPerSec, double TradesPerSec, double JournalP99Ms,
    long MemoryBytes, long Connections);
internal sealed record OpsSummary(DateTimeOffset AtUtc, long UptimeSeconds, int Speed, OpsMarket Market,
    OpsRates Rates, Dictionary<string, long> Rejects, OpsLatency LatencyMs, int QueueLength, long Connections,
    int Members, int DemoParticipants, long MemoryBytes, OpsBackup Backup, OpsHistory[] History);

internal sealed class OpsSampler(MarketLoop market, MarketMetrics metrics, BackupService backup,
    IOpsDemoState demo, TimeProvider clock, IServiceScopeFactory scopes, ILogger<OpsSampler> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(5); // 임의 지정
    private static readonly TimeSpan HistoryWindow = TimeSpan.FromMinutes(10); // 임의 지정
    private readonly OpsRing<(long Stamp, OpsHistory Point)> _history = new(120); // 임의 지정
    private readonly long _started = clock.GetTimestamp();
    private readonly TaskCompletionSource _first = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private (long Stamp, OpsMetrics Metrics)? _previous;
    private OpsSummary? _latest;

    internal async Task<OpsSummary?> Latest(CancellationToken stop)
    {
        await _first.Task.WaitAsync(stop);
        return Volatile.Read(ref _latest);
    }

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var timer = new PeriodicTimer(Interval, clock);
        do
        {
            try { Volatile.Write(ref _latest, await Sample(stop)); }
            catch (Exception ex) when (!stop.IsCancellationRequested)
            {
                Volatile.Write(ref _latest, null);
                logger.LogWarning("Failed to sample operations ({FailureType})", ex.GetType().Name);
            }
            finally { _first.TrySetResult(); }
        } while (await timer.WaitForNextTickAsync(stop));
    }

    private async Task<OpsSummary> Sample(CancellationToken stop)
    {
        var now = clock.GetUtcNow();
        var stamp = clock.GetTimestamp();
        var current = metrics.CaptureOps();
        var rates = OpsRates.Between(_previous?.Metrics, current,
            _previous is { } before ? clock.GetElapsedTime(before.Stamp, stamp).TotalSeconds : 0);
        _previous = (stamp, current);
        _history.Add((stamp, new(now, rates.OrdersPerSec, rates.TradesPerSec, current.Latency.Journal.P99,
            current.MemoryBytes, current.Connections)));
        var marketState = await market.ReadOpsMarket(stop);
        using var scope = scopes.CreateScope();
        var members = await scope.ServiceProvider.GetRequiredService<MarketDb>().Users.CountAsync(stop);
        var (speed, participants) = demo.Read();
        return new(now, (long)clock.GetElapsedTime(_started, stamp).TotalSeconds, speed, marketState, rates, current.Rejects,
            current.Latency, current.QueueLength, current.Connections, members, participants, current.MemoryBytes,
            backup.ReadOpsBackup(), _history.Snapshot().Where(entry => clock.GetElapsedTime(entry.Stamp, stamp) < HistoryWindow)
                .Select(entry => entry.Point).ToArray());
    }
}
