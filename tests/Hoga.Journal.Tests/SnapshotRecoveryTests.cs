using Hoga.Engine;

namespace Hoga.Journal.Tests;

public sealed partial class SnapshotTests
{
    [Fact]
    public void LegacyJournalRecoversFromSnapshotAndReturnsOnlyTailEvents()
    {
        using (var session = new JournaledEngine(JournalPath, Header, snapshotDir: Snapshots, snapshotEvery: 2))
        {
            session.Process(new AdvanceTime(1, 0));
            session.Process(new AdvanceTime(2, 0));
            session.Process(new PlaceLimitOrder("a", Side.Buy, 990, 1, "a", 3, 1));
        }
        var observed = new List<long>();
        var recovered = Recovery.Restore(JournalPath, observe: (command, _) => observed.Add(command.Sequence), snapshotDir: Snapshots);
        Assert.Equal(2, recovered.SnapshotSequence);
        Assert.Equal([3L], observed);
        Assert.Empty(recovered.SnapshotWarnings);
        Assert.Equal(Recovery.Restore(JournalPath).StateHash, recovered.StateHash);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DifferentPrefixOrGenerationRejectsSnapshotEvenWithSameAnchorCommand(bool differentGeneration)
    {
        var other = Path.Combine(_root, "other.jsonl");
        var header = Header with { MarketGeneration = Guid.NewGuid() };
        var otherHeader = differentGeneration ? header with { MarketGeneration = Guid.NewGuid() } : header;
        using (var session = new JournaledEngine(JournalPath, header, snapshotDir: Snapshots, snapshotEvery: 2))
        {
            session.Process(new PlaceLimitOrder("a", Side.Buy, 990, 1, "a", 1, 0));
            session.Process(new AdvanceTime(2, 0));
        }
        using (var writer = new JournalWriter(other, otherHeader))
        {
            writer.Append(new PlaceLimitOrder(differentGeneration ? "a" : "b", Side.Buy, 990, 1, "a", 1, 0));
            writer.Append(new AdvanceTime(2, 0));
        }
        var restored = Recovery.Restore(other, snapshotDir: Snapshots);
        Assert.Null(restored.SnapshotSequence);
        Assert.Contains(differentGeneration ? "header hash" : "prefix hash", Assert.Single(restored.SnapshotWarnings).Reason);
        Assert.Equal(Recovery.Restore(other).StateHash, restored.StateHash);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TailReplayFailureDiscardsCandidateAndFallsBack(bool keepOlder)
    {
        using (var session = new JournaledEngine(JournalPath, Header, snapshotDir: Snapshots, snapshotEvery: 1))
        {
            session.Process(new AdvanceTime(1, 0));
            session.Process(new AdvanceTime(2, 0));
        }
        // Extend with a valid tail via the existing API, without saving another snapshot.
        using (var writer = JournalWriter.OpenExisting(JournalPath, Header))
        {
            writer.Append(new AdvanceTime(3, 0));
            writer.Append(new PlaceLimitOrder("buy", Side.Buy, 1100, 1, "a", 4, long.MaxValue));
        }
        var paths = SnapshotStore.Paths(Snapshots).ToArray();
        if (!keepOlder) File.Delete(paths[1]);
        var newest = SnapshotStore.Load(paths[0]);
        var fake = Header.CreateEngine();
        fake.Process(new PlaceLimitOrder("sell", Side.Sell, 1100, 1, "a", 1, 0));
        fake.Process(new AdvanceTime(2, 0));
        SnapshotStore.Save(Snapshots, newest.Binding, fake.ExportState());
        var observed = new List<long>();
        var restore = Recovery.Restore(JournalPath, observe: (cmd, _) => observed.Add(cmd.Sequence), snapshotDir: Snapshots);
        Assert.Equal(keepOlder ? 1L : (long?)null, restore.SnapshotSequence);
        Assert.Contains("tail replay failed", Assert.Single(restore.SnapshotWarnings).Reason);
        Assert.Equal(keepOlder ? [2L, 3L, 4L] : new[] { 1L, 2L, 3L, 4L }, observed);
        Assert.Equal(Recovery.Restore(JournalPath).StateHash, restore.StateHash);
    }

    [Theory]
    [InlineData("options")]
    [InlineData("filename")]
    [InlineData("hash")]
    [InlineData("json")]
    [InlineData("counter checksum")]
    public void MalformedSnapshotFallsBackToPrevious(string fault)
    {
        using (var session = new JournaledEngine(JournalPath, Header, snapshotDir: Snapshots, snapshotEvery: 1))
        {
            session.Process(new AdvanceTime(1, 0));
            session.Process(new AdvanceTime(2, 0));
        }
        var path = SnapshotStore.Paths(Snapshots).First();
        var value = SnapshotStore.Load(path);
        switch (fault)
        {
            case "options": SnapshotStore.Save(Snapshots, value.Binding, value.State with { Options = new(false) }); break;
            case "hash": SnapshotStore.Save(Snapshots, value.Binding, value.State with { StateHash = "bad" }); break;
            case "filename": File.Move(path, Path.Combine(Snapshots, "999.snapshot.json")); break;
            case "counter checksum": File.WriteAllText(path, File.ReadAllText(path).Replace("\"auctionGridFallbackCount\":0", "\"auctionGridFallbackCount\":1", StringComparison.Ordinal)); break;
            default: File.WriteAllText(path, "{"); break;
        }
        var result = Recovery.Restore(JournalPath, snapshotDir: Snapshots);
        Assert.Equal(1, result.SnapshotSequence);
        Assert.Single(result.SnapshotWarnings);
        Assert.Equal(Recovery.Restore(JournalPath).StateHash, result.StateHash);
    }

    [Fact]
    public void BadPrefixStillThrowsAndUnterminatedTailIsReported()
    {
        using (var session = new JournaledEngine(JournalPath, Header, snapshotDir: Snapshots, snapshotEvery: 1))
            session.Process(new AdvanceTime(1, 0));
        File.AppendAllText(JournalPath, "partial");
        var restored = Recovery.Restore(JournalPath, snapshotDir: Snapshots);
        Assert.Equal(1, restored.SnapshotSequence);
        Assert.Equal(3, Assert.Single(restored.Warnings).LineNumber);
        File.WriteAllText(JournalPath, File.ReadAllText(JournalPath).Replace("\"logicalTimeMs\":0", "\"logicalTimeMs\":9", StringComparison.Ordinal));
        Assert.Contains("Checksum mismatch", Assert.Throws<InvalidDataException>(() =>
            Recovery.Restore(JournalPath, snapshotDir: Snapshots)).Message);
    }

    [Fact]
    public void CandidateAndFullReplayReportGenuineTailEngineFailure()
    {
        using (var session = new JournaledEngine(JournalPath, Header, snapshotDir: Snapshots, snapshotEvery: 1))
            session.Process(new PlaceLimitOrder("sell", Side.Sell, 1100, 1, "a", 1, 0));
        using (var writer = JournalWriter.OpenExisting(JournalPath, Header))
            writer.Append(new PlaceLimitOrder("buy", Side.Buy, 1100, 1, "a", 2, long.MaxValue));
        var failure = Assert.Throws<InvalidDataException>(() => Recovery.Restore(JournalPath, snapshotDir: Snapshots));
        Assert.Contains("seq 2", failure.Message);
        Assert.IsType<OverflowException>(failure.InnerException);
    }
}
