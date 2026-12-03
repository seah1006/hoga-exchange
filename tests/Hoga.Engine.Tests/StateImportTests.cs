using Hoga.Engine;

namespace Hoga.Engine.Tests;

public sealed class StateImportTests
{
    private static readonly TickSizeTable Rule = new();

    [Theory]
    [InlineData("crossed")]
    [InlineData("duplicate sequence")]
    [InlineData("duplicate order")]
    [InlineData("duplicate history")]
    [InlineData("missing history")]
    [InlineData("zero quantity")]
    [InlineData("negative quantity")]
    [InlineData("off tick")]
    [InlineData("undefined side")]
    [InlineData("undefined phase")]
    [InlineData("missing vi")]
    [InlineData("unexpected end")]
    [InlineData("reference")]
    [InlineData("diagnostic count")]
    [InlineData("hash")]
    public void InvalidContinuousStateIsRejectedBeforeItCanBeUsed(string fault)
    {
        var engine = new MatchingEngine(5000, Rule);
        engine.Process(new PlaceLimitOrder("buy", Side.Buy, 4995, 1, "a", 1, 0));
        engine.Process(new PlaceLimitOrder("sell", Side.Sell, 5010, 1, "b", 2, 0));
        var state = engine.ExportState();
        var (buy, sell) = (state.Orders[0], state.Orders[1]);
        var malformed = fault switch
        {
            "crossed" => state with { Orders = [buy with { Price = sell.Price }, sell] },
            "duplicate sequence" => state with { Orders = [buy, sell with { Sequence = 1 }] },
            "duplicate order" => state with { Orders = [buy, sell with { OrderId = "buy" }] },
            "duplicate history" => state with { AcceptedIds = ["buy", "buy"] },
            "missing history" => state with { AcceptedIds = ["sell"] },
            "zero quantity" => state with { Orders = [buy with { Remaining = 0 }, sell] },
            "negative quantity" => state with { Orders = [buy with { Remaining = -1 }, sell] },
            "off tick" => state with { Orders = [buy with { Price = 4996 }, sell] },
            "undefined side" => state with { Orders = [buy with { Side = (Side)99 }, sell] },
            "undefined phase" => state with { Phase = (TradingPhase)99 },
            "missing vi" => state with { Phase = TradingPhase.CallAuction },
            "unexpected end" => state with { ActualEndMs = 1 },
            "reference" => state with { DynamicReferencePrice = engine.UpperLimit + 1 },
            "diagnostic count" => state with { AuctionGridFallbackCount = -1 },
            _ => state with { StateHash = "wrong" },
        };
        var error = Assert.Throws<ArgumentException>(() => MatchingEngine.ImportState(malformed, Rule));
        Assert.Equal(fault == "hash", error.Message.Contains("State hash mismatch", StringComparison.Ordinal));
        Assert.Equal(state.StateHash, MatchingEngine.ImportState(state, Rule).ComputeStateHash());
    }

    [Fact]
    public void CrossedAuctionRoundTripsButInvalidViStateIsRejected()
    {
        var engine = new MatchingEngine(1000, Rule, new(RandomSeed: 44));
        engine.Process(new PlaceLimitOrder("sell", Side.Sell, 1100, 2, "a", 1, -2));
        engine.Process(new PlaceLimitOrder("buy", Side.Buy, 1100, 1, "b", 2, -1));
        var state = engine.ExportState();
        var vi = Assert.IsType<ViTriggered>(state.OngoingVi);
        var restored = MatchingEngine.ImportState(state, Rule);
        var jump = new AdvanceTime(3, state.ActualEndMs);
        Assert.Equal(engine.Process(jump), restored.Process(jump));
        Assert.Equal(engine.ComputeStateHash(), restored.ComputeStateHash());
        foreach (var bad in new[] {
            state with { Options = state.Options with { ViEnabled = false } },
            state with { ActualEndMs = vi.ScheduledEndMs - 1 },
            state with { ActualEndMs = vi.ScheduledEndMs + 30_001 },
            state with { OngoingVi = vi with { Kind = (ViKind)99 } },
            state with { OngoingVi = vi with { ScheduledEndMs = vi.AtMs - 1 } },
            state with { Phase = TradingPhase.Continuous },
        })
            Assert.DoesNotContain("State hash mismatch", Assert.Throws<ArgumentException>(
                () => MatchingEngine.ImportState(bad, Rule)).Message);
    }
}
