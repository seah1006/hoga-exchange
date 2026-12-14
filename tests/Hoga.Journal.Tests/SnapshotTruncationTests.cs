using Hoga.Engine;

namespace Hoga.Journal.Tests;

public sealed partial class SnapshotTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void JournalTruncatedBeforeSnapshotRejectsAheadCandidate(bool keepOlder)
    {
        // Fixture sequences, prices and IDs are arbitrarily selected (임의 지정).
        using (var session = new JournaledEngine(JournalPath, Header, snapshotDir: Snapshots, snapshotEvery: 1))
        {
            session.Process(new PlaceLimitOrder("buy", Side.Buy, 990, 1, "a", 1, 0));
            session.Process(new AdvanceTime(2, 0));
            session.Process(new PlaceLimitOrder("sell", Side.Sell, 1010, 1, "b", 3, 0));
        }
        var paths = SnapshotStore.Paths(Snapshots).ToArray();
        Assert.Equal(3, SnapshotStore.Load(paths[0]).Seq);
        if (!keepOlder)
            foreach (var path in paths.Skip(1)) File.Delete(path);
        File.WriteAllLines(JournalPath, File.ReadAllLines(JournalPath).Take(3));

        var observed = new List<long>();
        var restored = Recovery.Restore(JournalPath, observe: (cmd, _) => observed.Add(cmd.Sequence), snapshotDir: Snapshots);
        Assert.Equal(keepOlder ? 2L : (long?)null, restored.SnapshotSequence);
        Assert.Contains("Snapshot seq 3 is ahead of complete journal seq 2", Assert.Single(restored.SnapshotWarnings).Reason);
        Assert.Equal(2, restored.LastSequence);
        Assert.Equal(keepOlder ? Array.Empty<long>() : new[] { 1L, 2L }, observed);
        Assert.Equal(Recovery.Restore(JournalPath).StateHash, restored.StateHash);
    }

    [Fact]
    public void TruncatedJournalRewrittenAtSameSequenceRejectsCheckpointAndReplaysFromStart()
    {
        using (var session = new JournaledEngine(JournalPath, Header, snapshotDir: Snapshots, snapshotEvery: 3))
        {
            session.Process(new PlaceLimitOrder("buy", Side.Buy, 990, 1, "a", 1, 0));
            session.Process(new AdvanceTime(2, 0));
            session.Process(new PlaceLimitOrder("old-sell", Side.Sell, 1010, 1, "b", 3, 0));
        }
        var snapshot = SnapshotStore.Load(Assert.Single(SnapshotStore.Paths(Snapshots)));
        var originalPrefix = File.ReadAllLines(JournalPath).Take(3).ToArray();
        File.WriteAllLines(JournalPath, originalPrefix);
        using (var writer = JournalWriter.OpenExisting(JournalPath, Header))
            writer.Append(new PlaceLimitOrder("new-buy", Side.Buy, 980, 2, "c", 3, 0));
        Assert.Equal(originalPrefix, File.ReadAllLines(JournalPath).Take(3));

        var observed = new List<long>();
        var restored = Recovery.Restore(JournalPath, observe: (cmd, _) => observed.Add(cmd.Sequence), snapshotDir: Snapshots);
        Assert.Null(restored.SnapshotSequence);
        Assert.Contains("checkpoint mismatch", Assert.Single(restored.SnapshotWarnings).Reason);
        Assert.Equal(3, restored.LastSequence);
        Assert.Equal(new[] { 1L, 2L, 3L }, observed);
        Assert.Equal(Recovery.Restore(JournalPath).StateHash, restored.StateHash);
        Assert.NotEqual(snapshot.State.StateHash, restored.StateHash);
    }
}
