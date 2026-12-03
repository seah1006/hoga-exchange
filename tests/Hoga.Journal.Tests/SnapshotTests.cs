using Hoga.Engine;

namespace Hoga.Journal.Tests;

public sealed partial class SnapshotTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("hoga-snapshot-").FullName;
    private string JournalPath => Path.Combine(_root, "journal.jsonl");
    private string Snapshots => Path.Combine(_root, "snapshots");
    private static readonly TickSizeTable Rule = new();
    private static readonly JournalHeader Header = JournalHeader.Create(1000, Rule);
    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void IdenticalSequenceAndJournalPrefixAtomicallyReplaceExistingSnapshot()
    {
        using (var session = new JournaledEngine(JournalPath, Header, snapshotDir: Snapshots, snapshotEvery: 1))
            session.Process(new AdvanceTime(1, 0));
        var path = Assert.Single(SnapshotStore.Paths(Snapshots));
        var valid = SnapshotStore.Load(path);
        File.WriteAllText(path, "old");
        SnapshotStore.Save(Snapshots, valid.Binding, valid.State);
        Assert.Equal(valid.State.StateHash, SnapshotStore.Load(path).State.StateHash);
        Assert.Empty(Directory.GetFiles(Snapshots, "*.tmp"));
    }

    [Fact]
    public void SnapshotIoFailureReportsWarningAndDoesNotFaultSession()
    {
        File.WriteAllText(Snapshots, "not a directory");
        string hash;
        using (var session = new JournaledEngine(JournalPath, Header, flushEvery: 3, snapshotDir: Snapshots, snapshotEvery: 1))
        {
            Assert.IsType<OrderAccepted>(Assert.Single(session.Process(new PlaceLimitOrder("a", Side.Buy, 990, 1, "a", 1, 0))));
            Assert.Contains("seq 1", Assert.IsType<SnapshotWarning>(session.LastSnapshotWarning).Reason);
            File.Delete(Snapshots);
            Assert.Empty(session.Process(new AdvanceTime(2, 0)));
            Assert.Null(session.LastSnapshotWarning);
            hash = session.Engine.ComputeStateHash();
        }
        Assert.Equal(hash, Recovery.Restore(JournalPath).StateHash);
        Assert.Single(SnapshotStore.Paths(Snapshots));
    }
}
