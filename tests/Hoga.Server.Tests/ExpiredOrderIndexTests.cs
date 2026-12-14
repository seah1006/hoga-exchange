using System.Globalization;
using System.Text.Json;
using Hoga.Engine;
using Hoga.Journal;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Hoga.Server.Tests;

public sealed partial class MarketTests
{
    [Fact]
    public async Task ExpiredExplainUsesOnlyTheCurrentGenerationIndexEvenWhenTheJournalCannotBeRead()
    {
        using var directory = new TempMarketDirectory();
        var path = Path.Combine(directory.Path, "market.jsonl");
        var generation = Guid.NewGuid();
        var header = JournalHeader.Create(10_000, new TickSizeTable()) with { MarketGeneration = generation };
        string Id(long sequence) => $"o-{generation:N}-" + sequence.ToString(CultureInfo.InvariantCulture);
        using (var writer = new JournalWriter(path, header, flushEvery: 8192))
        {
            writer.Append(new AdvanceTime(1, 0));
            writer.Append(new PlaceLimitOrder(Id(2), Side.Buy, 10_000, 0, "rest", 2, 0));
            writer.Append(new PlaceLimitOrder("noncanonical", Side.Buy, 10_000, 0, "rest", 3, 0));
            for (var i = 4; i <= MarketProjection.TerminalCapacity + 4; i++)
                writer.Append(new PlaceLimitOrder(Id(i), Side.Buy, 10_000, 0, "rest", i, 0));
        }
        using var app = new MarketFactory(path, frozen: true, allowMissingRound: true);
        var loop = app.Services.GetRequiredService<MarketLoop>();
        Assert.Equal((null, true), await loop.ExplainOrder("rest", Id(2), default));
        Assert.NotNull((await loop.ExplainOrder("rest", Id(5), default)).Result);
        // A new rejection evicts the next terminal order while the loop is live.
        var rejected = JsonSerializer.SerializeToElement(await loop.Place("rest", Side.Buy, 10_000, 0, default));
        Assert.False(rejected.GetProperty("accepted").GetBoolean());
        Assert.Equal(MarketProjection.TerminalCapacity + 5, await loop.Health(default));
        // Windows byte-range locks block reading the journal header on other file handles.
        using (var lockedHeader = OperatingSystem.IsWindows() ? File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite) : null)
        {
            if (OperatingSystem.IsWindows())
            {
                lockedHeader!.Lock(0, 1);
                Assert.Throws<IOException>(() => JournalReader.Read(path));
            }
            Assert.Equal((null, true), await loop.ExplainOrder("rest", Id(5), default));
            Assert.Equal((null, false), await loop.ExplainOrder("other", Id(5), default));
            Assert.Equal((null, false), await loop.ExplainOrder("rest", Id(1), default));
            Assert.Equal((null, false), await loop.ExplainOrder("rest", Id(3), default));
            Assert.Equal((null, false), await loop.ExplainOrder("rest", Id(5).Replace("-5", "-05"), default));
        }
        Assert.True(await loop.Reset(default));
        Assert.Equal((null, false), await loop.ExplainOrder("rest", Id(5), default));
    }
}
