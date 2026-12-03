using Hoga.Engine;
using Xunit.Abstractions;

namespace Hoga.Journal.Tests;

public sealed class SnapshotReplayCrossCheckTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("hoga-replay-crosscheck-").FullName;
    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void TenThousandCommandsMatchDirectReplayAndAuctionSnapshotTail()
    {
        const int count = 10_000;
        const int interval = 137; // 임의 지정
        var tick = new TickSizeTable();
        var options = new EngineOptions(true, true, 43); // 임의 지정
        var header = JournalHeader.Create(10_000, tick, options);
        var direct = new MatchingEngine(10_000, tick, options);
        var rng = new Random(20261203); // 임의 지정 재현 시드
        var journalPath = Path.Combine(_root, "random.jsonl");
        var snapshots = Path.Combine(_root, "snapshots");
        var onlyAuction = Directory.CreateDirectory(Path.Combine(_root, "auction")).FullName;
        var events = new IReadOnlyList<EngineEvent>[count];
        var time = 0L;
        var releases = 0;
        long auctionCheckpoint = 0;
        using (var session = new JournaledEngine(journalPath, header, flushEvery: 100,
            snapshotDir: snapshots, snapshotEvery: interval))
        {
            for (var i = 1; i <= count; i++)
            {
                time += rng.Next(6) == 0 ? 150_001 : rng.Next(1, 50);
                var id = $"order-{i}";
                OrderCommand command = rng.Next(6) switch
                {
                    0 => new AdvanceTime(i, time),
                    1 => new CancelOrder($"order-{rng.Next(1, i + 1)}", i, time),
                    _ => new PlaceLimitOrder(id, rng.Next(2) == 0 ? Side.Buy : Side.Sell,
                        rng.Next(700, 1301) * 10L, rng.Next(1, 24), "a", i, time),
                };
                var expected = events[i - 1] = direct.Process(command);
                releases += expected.Count(e => e is ViReleased);
                Assert.Equal(expected, session.Process(command));
                Assert.Null(session.LastSnapshotWarning);
                if (i % interval == 0 && session.Engine.Phase == TradingPhase.CallAuction)
                    auctionCheckpoint = i;
            }
            Assert.Equal(direct.ComputeStateHash(), session.Engine.ComputeStateHash());
        }
        Assert.True(releases > 1);
        Assert.True(auctionCheckpoint is > 0 and < count);
        var auctionPath = SnapshotStore.Paths(snapshots).Single(path => SnapshotStore.Load(path).Seq == auctionCheckpoint);
        Assert.Equal(TradingPhase.CallAuction, SnapshotStore.Load(auctionPath).State.Phase);
        File.Copy(auctionPath, Path.Combine(onlyAuction, Path.GetFileName(auctionPath)));

        var full = Recovery.Restore(journalPath, observe: (command, observed) => Assert.Equal(events[command.Sequence - 1], observed));
        var latest = Recovery.Restore(journalPath, snapshotDir: snapshots);
        var applied = 0;
        var auction = Recovery.Restore(journalPath, snapshotDir: onlyAuction, observe: (command, observed) =>
        {
            Assert.Equal(auctionCheckpoint + ++applied, command.Sequence);
            Assert.Equal(events[command.Sequence - 1], observed);
        });
        Assert.Equal(count - auctionCheckpoint, applied);
        Assert.Equal(auctionCheckpoint, auction.SnapshotSequence);
        Assert.Equal(count / interval * interval, latest.SnapshotSequence);
        foreach (var result in new[] { full, latest, auction })
        {
            Assert.Empty(result.SnapshotWarnings);
            Assert.Equal(count, result.LastSequence);
            Assert.Equal(direct.ComputeStateHash(), result.StateHash);
            Assert.Equal(direct.ExportState().AuctionGridFallbackCount, result.Engine.ExportState().AuctionGridFallbackCount);
        }
        var next = new AdvanceTime(count + 1, time + 150_001);
        var future = direct.Process(next);
        foreach (var result in new[] { full, latest, auction })
        {
            Assert.Equal(future, result.Engine.Process(next));
            Assert.Equal(direct.ComputeStateHash(), result.Engine.ComputeStateHash());
        }
        Assert.Empty(Directory.GetFiles(snapshots, "*.tmp"));
        output.WriteLine($"단일가 종료 {releases}회, 단일가 중 seq {auctionCheckpoint} 스냅샷 및 꼬리 {applied}명령 일치.");
    }
}
