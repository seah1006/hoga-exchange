using Hoga.Engine;

namespace Hoga.Engine.Tests;

public sealed class StateImportRejectionTests
{
    private static readonly TickSizeTable Rule = new();

    [Theory]
    [InlineData("rule")]
    [InlineData("history count")]
    [InlineData("blank id")]
    [InlineData("null id")]
    [InlineData("zero sequence")]
    [InlineData("future sequence")]
    [InlineData("below limit")]
    [InlineData("above limit")]
    [InlineData("null hash")]
    [InlineData("base zero")]
    [InlineData("null options")]
    [InlineData("null history")]
    [InlineData("null orders")]
    [InlineData("negative sequence")]
    [InlineData("excess diagnostic count")]
    [InlineData("null order")]
    [InlineData("null order id")]
    public void AdditionalInvalidContinuousStateBranchesAreRejected(string fault)
    {
        // Fixture prices, IDs and seed are arbitrarily selected (임의 지정).
        var engine = new MatchingEngine(5000, Rule);
        engine.Process(new PlaceLimitOrder("buy", Side.Buy, 4995, 1, "a", 1, 0));
        engine.Process(new PlaceLimitOrder("sell", Side.Sell, 5010, 1, "b", 2, 0));
        var state = engine.ExportState();
        var buy = state.Orders[0];
        var sell = state.Orders[1];
        var malformed = fault switch
        {
            "rule" => state with { TickSizeRuleId = "unknown-rule" },
            "history count" => state with { AcceptedIds = ["buy", "sell", "extra"] },
            "blank id" => state with { AcceptedIds = ["buy", " "] },
            "null id" => state with { AcceptedIds = ["buy", null!] },
            "zero sequence" => state with { Orders = [buy with { Sequence = 0 }, sell] },
            "future sequence" => state with { Orders = [buy, sell with { Sequence = 3 }] },
            "below limit" => state with { Orders = [buy with { Price = engine.LowerLimit - 5 }, sell] },
            "above limit" => state with { Orders = [buy, sell with { Price = engine.UpperLimit + 5 }] },
            "null hash" => state with { StateHash = null! },
            "base zero" => state with { BasePrice = 0 },
            "null options" => state with { Options = null! },
            "null history" => state with { AcceptedIds = null! },
            "null orders" => state with { Orders = null! },
            "negative sequence" => state with { LastSequence = -1 },
            "excess diagnostic count" => state with { AuctionGridFallbackCount = 3 },
            "null order" => state with { Orders = [null!, sell] },
            "null order id" => state with { Orders = [buy with { OrderId = null! }, sell] },
            _ => throw new ArgumentOutOfRangeException(nameof(fault)),
        };
        var error = Assert.ThrowsAny<ArgumentException>(() => MatchingEngine.ImportState(malformed, Rule));
        var reason = fault switch
        {
            "blank id" or "null id" => "Missing or duplicate accepted ID",
            "zero sequence" or "future sequence" or "below limit" or "above limit" or "null order" or "null order id" => "Invalid resting order",
            "null hash" => "State hash mismatch",
            "base zero" => "basePrice",
            _ => "Configuration, sequence, phase, collections or diagnostic count",
        };
        Assert.Contains(reason, error.Message);
        Assert.Equal(state.StateHash, MatchingEngine.ImportState(state, Rule).ComputeStateHash());
    }

    [Theory]
    [InlineData("sequence below two")]
    [InlineData("at time overflow")]
    [InlineData("rule")]
    [InlineData("display")]
    [InlineData("static reference")]
    [InlineData("reference outside limits")]
    public void AdditionalInvalidAuctionStateBranchesAreRejectedBeforeHashCheck(string fault)
    {
        var engine = new MatchingEngine(1000, Rule, new(RandomSeed: 44));
        engine.Process(new PlaceLimitOrder("sell", Side.Sell, 1100, 2, "a", 1, -2));
        engine.Process(new PlaceLimitOrder("buy", Side.Buy, 1100, 1, "b", 2, -1));
        var state = engine.ExportState();
        var vi = Assert.IsType<ViTriggered>(state.OngoingVi);
        Assert.Equal(state.StateHash, MatchingEngine.ImportState(state, Rule).ComputeStateHash());
        var malformed = fault switch
        {
            "sequence below two" => state with { LastSequence = 1, AcceptedIds = [], Orders = [] },
            "at time overflow" => state with { OngoingVi = vi with { AtMs = long.MaxValue - 119_999, ScheduledEndMs = long.MaxValue }, ActualEndMs = long.MaxValue },
            "rule" => state with { OngoingVi = vi with { RuleId = "unknown-rule" } },
            "display" => state with { OngoingVi = vi with { TriggerPriceForDisplay = vi.TriggerPriceForDisplay + 1 } },
            "static reference" => state with { OngoingVi = vi with { Kind = ViKind.Static, RuleId = "R-VI-03", ReferencePrice = 990, TriggerPriceForDisplay = 1089 } },
            "reference outside limits" => state with { OngoingVi = vi with { ReferencePrice = engine.UpperLimit + 1 } },
            _ => throw new ArgumentOutOfRangeException(nameof(fault)),
        };
        var error = Assert.Throws<ArgumentException>(() => MatchingEngine.ImportState(malformed, Rule));
        Assert.Contains(fault is "rule" or "display" or "static reference"
            ? "Invalid VI rule or display trigger"
            : "Invalid VI phase, option, kind, reference or timing", error.Message);
    }
}
