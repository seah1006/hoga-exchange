using System.Text.Json.Nodes;
using Hoga.Engine;
using Hoga.Journal;
using Xunit.Abstractions;

namespace Hoga.Journal.Tests;

public sealed class SnapshotTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "hoga-snapshot-" + Guid.NewGuid().ToString("N"));
    private string JournalPath => Path.Combine(_dir, "journal.jsonl");
    private string Snapshots => Path.Combine(_dir, "snapshots");
    private static JournalHeader Header => JournalHeader.Create(10_000, new TickSizeTable(), new(true, true, 43)); // 임의 지정 시드.
    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }
    private JournaledEngine Session(int every = 2)
    {
        Directory.CreateDirectory(_dir);
        return new(JournalPath, Header, flushEvery: 100, snapshots: new(Snapshots, every));
    }
    private static void StartAuction(JournaledEngine session)
    {
        session.Process(new PlaceLimitOrder("sell", Side.Sell, 11_000, 10, "a", 1, 0));
        Assert.Contains(session.Process(new PlaceLimitOrder("buy", Side.Buy, 11_000, 5, "b", 2, 1)), e => e is ViTriggered);
        Assert.Equal(TradingPhase.CallAuction, session.Engine.Phase);
    }
    [Fact]
    public void InAuctionSnapshotRestoresHashAndSameFutureEventsIncludingPrngAndIdHistory()
    {
        using (var session = Session()) StartAuction(session);
        var recovered = Recovery.Restore(JournalPath, Snapshots);
        var full = Recovery.Restore(JournalPath);
        Assert.Equal(2, recovered.SnapshotSequence);
        Assert.Equal(TradingPhase.CallAuction, recovered.Engine.Phase);
        Assert.Equal(full.StateHash, recovered.StateHash);
        OrderCommand[] future = [new AdvanceTime(3, 150_002),
            new PlaceLimitOrder("buy", Side.Buy, 10_000, 2, "b", 4, 150_003),
            new PlaceLimitOrder("low", Side.Sell, 9_000, 3, "a", 5, 150_004),
            new PlaceLimitOrder("cross", Side.Buy, 9_000, 3, "b", 6, 150_005),
            new AdvanceTime(7, 300_006)];
        foreach (var command in future)
        {
            Assert.Equal(full.Engine.Process(command), recovered.Engine.Process(command));
            Assert.Equal(full.Engine.ComputeStateHash(), recovered.Engine.ComputeStateHash());
        }
        Assert.Empty(Directory.GetFiles(Snapshots, "*.tmp"));
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BadLatestSnapshotFallsBackToEarlierOrBeginning(bool removeEarlier)
    {
        using (var session = Session())
        {
            StartAuction(session);
            session.Process(new CancelOrder("sell", 3, 2));
            session.Process(new AdvanceTime(4, 150_002));
            session.Process(new CancelOrder("missing", 5, 150_003));
        }
        var files = Directory.GetFiles(Snapshots).Order(StringComparer.Ordinal).ToArray();
        var node = JsonNode.Parse(File.ReadAllText(files[1]))!;
        node["stateHash"] = "wrong";
        File.WriteAllText(files[1], node.ToJsonString());
        if (removeEarlier) File.Delete(files[0]);
        var result = Recovery.Restore(JournalPath, Snapshots);
        Assert.Equal(removeEarlier ? 0 : 2, result.SnapshotSequence);
        Assert.Contains("hash mismatch", Assert.Single(result.SnapshotWarnings).Reason);
        Assert.Equal(Recovery.Restore(JournalPath).StateHash, result.StateHash);
        Assert.Equal(5, result.LastSequence);
    }
    [Fact]
    public void SnapshotPrefixStillChecksJournalCorruption()
    {
        using (var session = Session()) StartAuction(session);
        File.WriteAllText(JournalPath, File.ReadAllText(JournalPath).Replace("11000", "11010", StringComparison.Ordinal));
        Assert.Throws<InvalidDataException>(() => Recovery.Restore(JournalPath, Snapshots));
    }
    [Fact]
    public void TruncatedTailAndMalformedSnapshotFallBackWithoutHidingWarning()
    {
        using (var session = Session())
        {
            StartAuction(session);
            session.Process(new AdvanceTime(3, 150_002));
        }
        File.WriteAllText(Path.Combine(Snapshots, "snapshot-99999999999999999999.json"), "{broken");
        var bytes = File.ReadAllBytes(JournalPath);
        File.WriteAllBytes(JournalPath, bytes[..^5]);
        var result = Recovery.Restore(JournalPath, Snapshots);
        Assert.Equal(2, result.LastSequence);
        Assert.Equal(2, result.SnapshotSequence);
        Assert.Single(result.Warnings);
        Assert.Single(result.SnapshotWarnings);
        Assert.Equal(Recovery.Restore(JournalPath).StateHash, result.StateHash);
    }
    [Fact]
    public void SnapshotAheadOfTruncatedJournalFallsBack()
    {
        using (var session = Session()) StartAuction(session);
        var bytes = File.ReadAllBytes(JournalPath);
        File.WriteAllBytes(JournalPath, bytes[..^5]);
        var result = Recovery.Restore(JournalPath, Snapshots);
        Assert.Equal(1, result.LastSequence);
        Assert.Equal(0, result.SnapshotSequence);
        Assert.Contains("ahead", Assert.Single(result.SnapshotWarnings).Reason);
        Assert.Equal(Recovery.Restore(JournalPath).StateHash, result.StateHash);
    }
    [Fact]
    public void DetachedStateDoesNotMutateOriginalEngine()
    {
        var engine = Header.CreateEngine();
        engine.Process(new PlaceLimitOrder("a", Side.Buy, 9900, 3, "a", 1, 0));
        var hash = engine.ComputeStateHash();
        var state = engine.ExportState();
        ((EngineOrderState[])state.Orders)[0] = state.Orders[0] with { Remaining = 2 };
        Assert.Equal(hash, engine.ComputeStateHash());
        Assert.NotEqual(hash, MatchingEngine.ImportState(state, new TickSizeTable()).ComputeStateHash());
    }
    [Fact]
    public void RandomTenThousandCommandsWithTimeJumpsReplayAndSnapshotTailMatch()
    {
        var rng = new Random(20261125); // 임의 지정 재현 시드/스냅샷 간격 137.
        var events = new List<EngineEvent>();
        long time = 0;
        string hash;
        using (var session = Session(137))
        {
            StartAuction(session);
            events.AddRange(session.Process(new AdvanceTime(3, 150_002)));
            time = 150_002;
            for (var i = 4; i <= 10_000; i++)
            {
                time += rng.Next(5) == 0 ? 150_001 : 1;
                OrderCommand command = rng.Next(5) switch
                {
                    0 => new AdvanceTime(i, time),
                    1 => new CancelOrder("order-" + rng.Next(4, i + 1), i, time),
                    _ => new PlaceLimitOrder("order-" + i, (Side)rng.Next(2), rng.Next(700, 1301) * 10L,
                        rng.Next(1, 20), "a", i, time),
                };
                events.AddRange(session.Process(command));
            }
            hash = session.Engine.ComputeStateHash();
        }
        var replay = Header.CreateEngine();
        foreach (var command in JournalReader.Read(JournalPath).Commands)
        {
            var actual = replay.Process(command);
            if (command.Sequence >= 3)
            {
                Assert.Equal(events.Take(actual.Count), actual);
                events.RemoveRange(0, actual.Count);
            }
        }
        Assert.Empty(events);
        Assert.Equal(hash, replay.ComputeStateHash());
        var restored = Recovery.Restore(JournalPath, Snapshots);
        Assert.Equal(hash, restored.StateHash);
        Assert.True(restored.SnapshotSequence > 0);
        var next = new AdvanceTime(10_001, time + 150_001);
        Assert.Equal(replay.Process(next), restored.Engine.Process(next));
        Assert.Equal(replay.ComputeStateHash(), restored.Engine.ComputeStateHash());
        Assert.True(ReplayVerifier.Verify(JournalPath).IsMatch);
        var counting = Header.CreateEngine();
        var releases = JournalReader.Read(JournalPath).Commands.Sum(c => counting.Process(c).Count(e => e is ViReleased));
        Assert.True(releases > 1);
        output.WriteLine($"단일가 종료 {releases}회; 10,000 명령 직접 이벤트/해시 및 스냅샷 이후 이벤트 일치");
    }
}
