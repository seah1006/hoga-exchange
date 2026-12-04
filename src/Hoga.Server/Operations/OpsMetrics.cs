namespace Hoga.Server.Operations;

internal sealed partial class MarketMetrics
{
    private readonly OpsRing<double>[] _recentLatency = [new(1024), new(1024)]; // 임의 지정: 단계별 최근 1,024개

    internal OpsMetrics CaptureOps()
    {
        Dictionary<string, long> rejects;
        long accepted, trades;
        double[] journal, engine;
        lock (_gate)
        {
            accepted = _acceptedCount;
            trades = _tradeCount;
            rejects = _rejections.Where(pair => pair.Value != 0).ToDictionary();
            journal = _recentLatency[0].Snapshot();
            engine = _recentLatency[1].Snapshot();
        }
        return new(accepted, trades, rejects, new(OpsPercentiles.Calculate(journal), OpsPercentiles.Calculate(engine)),
            Volatile.Read(ref _queueLength)(), Interlocked.Read(ref _connections), WorkingSet());
    }
}

internal sealed class OpsRing<T>(int capacity)
{
    private readonly T[] _values = new T[capacity];
    private int _next, _count;

    internal void Add(T value)
    {
        _values[_next] = value;
        _next = (_next + 1) % _values.Length;
        if (_count < _values.Length) _count++;
    }

    internal T[] Snapshot()
    {
        var values = new T[_count];
        var start = (_next + _values.Length - _count) % _values.Length;
        var first = Math.Min(_count, _values.Length - start);
        Array.Copy(_values, start, values, 0, first);
        Array.Copy(_values, 0, values, first, _count - first);
        return values;
    }
}

internal sealed record OpsPercentiles(double P50, double P95, double P99)
{
    // Nearest rank (임의 지정); zero until there are observations.
    internal static OpsPercentiles Calculate(double[] samples)
    {
        if (samples.Length == 0) return new(0, 0, 0);
        Array.Sort(samples);
        double At(double percentile) => samples[(int)Math.Ceiling(samples.Length * percentile) - 1];
        return new(At(.50), At(.95), At(.99));
    }
}

internal sealed record OpsLatency(OpsPercentiles Journal, OpsPercentiles Engine);
internal sealed record OpsMetrics(long Accepted, long Trades, Dictionary<string, long> Rejects, OpsLatency Latency,
    int QueueLength, long Connections, long MemoryBytes)
{
    internal long Rejected => Rejects.Values.Sum();
}
internal sealed record OpsRates(double OrdersPerSec, double TradesPerSec, double RejectsPerSec)
{
    internal static OpsRates Between(OpsMetrics? before, OpsMetrics after, double seconds) => before is null || seconds <= 0
        ? new(0, 0, 0)
        : new((after.Accepted - before.Accepted) / seconds, (after.Trades - before.Trades) / seconds,
            (after.Rejected - before.Rejected) / seconds);
}
