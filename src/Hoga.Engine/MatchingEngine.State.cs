namespace Hoga.Engine;

public sealed record EngineOrderState(string OrderId, Side Side, long Price, long Sequence, long Remaining);

public sealed record EngineState(long BasePrice, string TickSizeRuleId, EngineOptions Options,
    long LastSequence, TradingPhase Phase, long DynamicReferencePrice, long StaticReferencePrice,
    ulong RandomState, ViTriggered? OngoingVi, long ActualEndMs, long AuctionGridFallbackCount,
    IReadOnlyList<string> AcceptedIds, IReadOnlyList<EngineOrderState> Orders, string StateHash);

public sealed partial class MatchingEngine
{
    // New persistent engine fields must be considered here and in the journal snapshot version.
    public EngineState ExportState() => new(BasePrice, _tickSizeRule.RuleId, _options, _lastSequence,
        Phase, DynamicReferencePrice, StaticReferencePrice, _rng.State, _ongoingVi, _actualEndMs,
        AuctionGridFallbackCount, _acceptedIds.Order(StringComparer.Ordinal).ToArray(),
        _bids.Concat(_asks).SelectMany(level => level.Value).Select(order =>
            new EngineOrderState(order.Id, order.Side, order.Price, order.Sequence, order.Remaining)).ToArray(),
        ComputeStateHash());

    public static MatchingEngine ImportState(EngineState state, ITickSizeRule tickSizeRule)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(tickSizeRule);
        if (!StringComparer.Ordinal.Equals(state.TickSizeRuleId, tickSizeRule.RuleId) ||
            state.Options is null || state.AcceptedIds is null || state.Orders is null ||
            state.LastSequence < 0 || !Enum.IsDefined(state.Phase) ||
            state.AcceptedIds.Count > state.LastSequence || state.AuctionGridFallbackCount < 0 ||
            state.AuctionGridFallbackCount > state.LastSequence)
            throw InvalidState("Configuration, sequence, phase, collections or diagnostic count.");

        var engine = new MatchingEngine(state.BasePrice, tickSizeRule, state.Options)
        {
            _lastSequence = state.LastSequence,
            Phase = state.Phase,
            DynamicReferencePrice = state.DynamicReferencePrice,
            StaticReferencePrice = state.StaticReferencePrice,
            _rng = new(unchecked((long)state.RandomState)),
            _ongoingVi = state.OngoingVi,
            _actualEndMs = state.ActualEndMs,
            AuctionGridFallbackCount = state.AuctionGridFallbackCount,
        };
        // Base price itself need not be on tick. References initially equal base price.
        if (!engine.ValidReference(state.DynamicReferencePrice) || !engine.ValidReference(state.StaticReferencePrice))
            throw InvalidState("Reference price outside limits or off tick.");
        engine.ValidateViState();

        foreach (var id in state.AcceptedIds)
            if (string.IsNullOrWhiteSpace(id) || !engine._acceptedIds.Add(id))
                throw InvalidState("Missing or duplicate accepted ID.");

        var sequences = new HashSet<long>();
        foreach (var order in state.Orders.OrderBy(order => order?.Sequence))
        {
            if (order is null || !Enum.IsDefined(order.Side) || order.Remaining <= 0 ||
                order.Sequence < 1 || order.Sequence > state.LastSequence || !sequences.Add(order.Sequence) ||
                order.OrderId is null || !engine._acceptedIds.Contains(order.OrderId) ||
                engine._active.ContainsKey(order.OrderId) || !engine.InPriceLimits(order.Price) ||
                !tickSizeRule.IsOnTick(order.Price))
                throw InvalidState("Invalid resting order, duplicate sequence/ID or missing ID history.");
            var levels = engine.Levels(order.Side);
            if (!levels.TryGetValue(order.Price, out var queue)) levels.Add(order.Price, queue = new());
            engine._active.Add(order.OrderId, queue.AddLast(new RestingOrder(
                new(order.OrderId, order.Side, order.Price, order.Remaining, string.Empty, order.Sequence, 0), order.Remaining)));
        }
        if (engine.Phase == TradingPhase.Continuous && engine._bids.Count > 0 && engine._asks.Count > 0 &&
            engine._bids.First().Key >= engine._asks.First().Key)
            throw InvalidState("Crossed continuous book.");
        if (!StringComparer.Ordinal.Equals(state.StateHash, engine.ComputeStateHash()))
            throw InvalidState("State hash mismatch.");
        return engine;
    }

    private bool InPriceLimits(long price) => price >= Math.Max(1, LowerLimit) && price <= UpperLimit;
    private bool ValidReference(long price) => InPriceLimits(price) && (price == BasePrice || _tickSizeRule.IsOnTick(price));

    private void ValidateViState()
    {
        if (Phase == TradingPhase.Continuous)
        {
            if (_ongoingVi is not null || _actualEndMs != 0)
                throw InvalidState("Unexpected VI in continuous phase.");
            return;
        }
        if (!_options.ViEnabled || _ongoingVi is not { } vi || !Enum.IsDefined(vi.Kind) ||
            _lastSequence < 2 || vi.AtMs > long.MaxValue - 120_000 ||
            vi.ScheduledEndMs != vi.AtMs + 120_000 || _actualEndMs < vi.ScheduledEndMs ||
            (Int128)_actualEndMs - vi.ScheduledEndMs > 30_000 || !ValidReference(vi.ReferencePrice))
            throw InvalidState("Invalid VI phase, option, kind, reference or timing.");

        var isStatic = vi.Kind == ViKind.Static;
        var rate = isStatic ? 10 : _options.IsKospi200 ? 3 : 6;
        if (vi.RuleId != (isStatic ? "R-VI-03" : "R-VI-01") ||
            (isStatic && vi.ReferencePrice != StaticReferencePrice) ||
            (vi.TriggerPriceForDisplay != vi.ReferencePrice * (100 - rate) / 100 &&
             vi.TriggerPriceForDisplay != vi.ReferencePrice * (100 + rate) / 100))
            throw InvalidState("Invalid VI rule or display trigger.");
    }

    private static ArgumentException InvalidState(string reason) => new($"Invalid engine snapshot state: {reason}", "state");
}
