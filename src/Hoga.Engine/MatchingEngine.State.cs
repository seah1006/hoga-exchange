namespace Hoga.Engine;

// Snapshot transport only: detached collections; no IO or matching-rule changes.
public sealed record EngineOrderState(string OrderId, Side Side, long Price, long Sequence, long Remaining);
public sealed record EngineState(long BasePrice, string TickSizeRuleId, EngineOptions Options,
    long LastSequence, TradingPhase Phase, long DynamicReferencePrice, long StaticReferencePrice,
    ulong RandomState, ViTriggered? OngoingVi, long ActualEndMs, long AuctionGridFallbackCount,
    IReadOnlyList<string> AcceptedIds, IReadOnlyList<EngineOrderState> Orders);

public sealed partial class MatchingEngine
{
    public EngineState ExportState() => new(BasePrice, _tickSizeRule.RuleId, _options, _lastSequence,
        Phase, DynamicReferencePrice, StaticReferencePrice, _rng.State, _ongoingVi, _actualEndMs,
        AuctionGridFallbackCount, _acceptedIds.Order(StringComparer.Ordinal).ToArray(),
        _bids.Concat(_asks).SelectMany(level => level.Value).Select(order =>
            new EngineOrderState(order.Id, order.Side, order.Price, order.Sequence, order.Remaining)).ToArray());

    public static MatchingEngine ImportState(EngineState state, ITickSizeRule tickSizeRule)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(tickSizeRule);
        if (state.TickSizeRuleId != tickSizeRule.RuleId || state.LastSequence < 0 ||
            !Enum.IsDefined(state.Phase) || state.Options is null ||
            (state.Phase == TradingPhase.CallAuction) != (state.OngoingVi is not null) ||
            state.DynamicReferencePrice < 1 || state.StaticReferencePrice < 1 || state.AuctionGridFallbackCount < 0)
            throw new ArgumentException("Invalid engine snapshot state.", nameof(state));
        var engine = new MatchingEngine(state.BasePrice, tickSizeRule, state.Options)
        {
            _lastSequence = state.LastSequence, Phase = state.Phase,
            DynamicReferencePrice = state.DynamicReferencePrice, StaticReferencePrice = state.StaticReferencePrice,
            _rng = new(unchecked((long)state.RandomState)), _ongoingVi = state.OngoingVi,
            _actualEndMs = state.ActualEndMs, AuctionGridFallbackCount = state.AuctionGridFallbackCount,
        };
        foreach (var id in state.AcceptedIds)
            if (string.IsNullOrWhiteSpace(id) || !engine._acceptedIds.Add(id))
                throw new ArgumentException("Invalid accepted ID history.", nameof(state));
        foreach (var order in state.Orders.OrderBy(order => order.Sequence))
        {
            if (order.Side is not (Side.Buy or Side.Sell) || order.Remaining <= 0 ||
                order.Sequence < 1 || order.Sequence > state.LastSequence ||
                !engine._acceptedIds.Contains(order.OrderId) || order.Price < Math.Max(1, engine.LowerLimit) ||
                order.Price > engine.UpperLimit || !tickSizeRule.IsOnTick(order.Price))
                throw new ArgumentException("Invalid resting order.", nameof(state));
            var levels = engine.Levels(order.Side);
            if (!levels.TryGetValue(order.Price, out var queue)) levels.Add(order.Price, queue = new());
            engine._active.Add(order.OrderId, queue.AddLast(new RestingOrder(
                new(order.OrderId, order.Side, order.Price, order.Remaining, string.Empty, order.Sequence, 0), order.Remaining)));
        }
        return engine;
    }
}
