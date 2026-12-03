using System.Text.Json;
using Hoga.Engine;

namespace Hoga.Journal.Tests;

public sealed class HeaderOptionsTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"hoga-header-{Guid.NewGuid():N}.jsonl");
    public void Dispose() => File.Delete(_path);

    [Fact]
    public void OptionsAndGenerationHaveFixedWireBytesAndReplayHash()
    {
        var rule = new TickSizeTable();
        var options = new EngineOptions(false, true, 42); // 임의 지정
        var header = JournalHeader.Create(1000, rule, options) with
        { MarketGeneration = Guid.Parse("11111111-2222-3333-4444-555555555555") }; // 임의 지정
        OrderCommand[] commands = [new PlaceLimitOrder("a", Side.Buy, 990, 5, "account", 1, 0),
            new PlaceLimitOrder("b", Side.Sell, 1010, 3, "account", 2, 1), new CancelOrder("a", 3, 2)];
        var direct = new MatchingEngine(1000, rule, options);
        using (var writer = new JournalWriter(_path, header))
            foreach (var command in commands)
            {
                writer.Append(command);
                direct.Process(command);
            }
        var golden = Path.Combine(AppContext.BaseDirectory, "Golden", "options-v2.jsonl");
        Assert.Equal(File.ReadAllBytes(golden), File.ReadAllBytes(_path));
        Assert.Equal(header, JournalReader.Read(golden).Header);
        var replayed = Recovery.Restore(golden).StateHash;
        Assert.Equal(direct.ComputeStateHash(), replayed);
        Assert.Equal("a2891dc0c774c8b6b733dec9a490e3f919d4972f4ebb1bff33c72c3cfd016401", replayed);
    }

    [Theory]
    [InlineData(999, "", "Unsupported journal format version: 999")]
    [InlineData(1, ",\"options\":null", "Invalid engine options")]
    [InlineData(2, "", "Invalid engine options")]
    [InlineData(2, ",\"options\":{}", "Invalid journal line 1 header")]
    public void MalformedVersionOrOptionsAreRejectedAtRead(int version, string suffix, string message)
    {
        using var payload = JsonDocument.Parse($$"""{"formatVersion":{{version}},"basePrice":1000,"tickSizeRuleId":"test"{{suffix}}}""");
        File.WriteAllText(_path, JournalFormat.Encode(0, "header", payload.RootElement) + "\n");
        Assert.Contains(message, Assert.Throws<InvalidDataException>(() => JournalReader.Read(_path)).Message);
    }
}
