namespace Hoga.Server;

internal sealed class ClosingPriceWindow
{
    internal const long WindowMs = 600_000; // 임의 지정: 10분
    private readonly LinkedList<(long TimeMs, long Price, long Quantity)> _trades = new();
    private long _latestMs = long.MinValue;

    internal int Count => _trades.Count;

    internal void Add(long logicalTimeMs, long price, long quantity)
    {
        _latestMs = Math.Max(_latestMs, logicalTimeMs);
        var earliest = (Int128)_latestMs - WindowMs;
        while (_trades.First is { } first && first.Value.TimeMs < earliest)
            _trades.RemoveFirst();
        if (logicalTimeMs < earliest) return;

        // Append the common in-order case; a delayed auction can carry an earlier timestamp.
        var previous = _trades.Last;
        while (previous is not null && previous.Value.TimeMs > logicalTimeMs)
            previous = previous.Previous;
        var trade = (logicalTimeMs, price, quantity);
        if (previous is null) _trades.AddFirst(trade);
        else _trades.AddAfter(previous, trade);
    }

    internal long Vwap(long closeLogicalMs, long fallbackPrice)
    {
        var earliest = (Int128)closeLogicalMs - WindowMs;
        Int128 weightedSum = 0, totalQuantity = 0;
        foreach (var (timeMs, price, quantity) in _trades)
        {
            if (timeMs < earliest) continue;
            if (timeMs > closeLogicalMs) break;
            weightedSum += (Int128)price * quantity;
            totalQuantity += quantity;
        }
        return totalQuantity == 0 ? fallbackPrice : (long)(weightedSum / totalQuantity);
    }
}
