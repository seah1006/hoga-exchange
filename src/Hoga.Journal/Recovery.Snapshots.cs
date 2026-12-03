using System.Text.Json;
using Hoga.Engine;

namespace Hoga.Journal;

public static partial class Recovery
{
    private static RecoveryResult RestoreWithSnapshots(string journalPath, string snapshotDir,
        CommandRegistry? registry, JournalHeader? expectedHeader, Func<string, ITickSizeRule>? resolveRule,
        Action<OrderCommand, IReadOnlyList<EngineEvent>>? observe)
    {
        // Keep all candidate attempts on one sealed journal. On Windows this excludes writer/delete sharing.
        using var lease = new FileStream(journalPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        var header = JournalReader.Read(journalPath, registry, expectedHeader).Header;
        var rule = header.ResolveRule(resolveRule);
        var warnings = new List<SnapshotWarning>();
        string[] paths;
        try { paths = SnapshotStore.Paths(snapshotDir).ToArray(); }
        catch (DirectoryNotFoundException) { paths = []; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            warnings.Add(new(snapshotDir, $"Snapshot directory unavailable: {ex.Message}"));
            paths = [];
        }

        foreach (var path in paths)
        {
            SnapshotStore.Snapshot snapshot;
            MatchingEngine engine;
            try
            {
                snapshot = SnapshotStore.Load(path);
                if (snapshot.State.BasePrice != header.BasePrice || snapshot.State.Options != header.EffectiveOptions)
                    throw new InvalidDataException("Snapshot engine configuration differs from journal header.");
                engine = MatchingEngine.ImportState(snapshot.State, rule);
            }
            catch (Exception ex) when (ex is JsonException or InvalidDataException or IOException or
                UnauthorizedAccessException or ArgumentException or InvalidOperationException or ArithmeticException)
            {
                warnings.Add(new(path, ex.Message));
                continue;
            }

            var (result, problem) = ReplayCandidate(journalPath, registry, header, snapshot, engine, null);
            if (result is null)
            {
                warnings.Add(new(path, problem!));
                continue;
            }
            // Don't publish events for an attempt that could later be discarded. Keep memory bounded.
            if (observe is not null)
            {
                engine = MatchingEngine.ImportState(snapshot.State, rule);
                var retry = ReplayCandidate(journalPath, registry, header, snapshot, engine, observe);
                result = retry.Result ?? throw new InvalidDataException(retry.Problem);
            }
            return result with { SnapshotWarnings = warnings.AsReadOnly() };
        }

        return Restore(journalPath, registry, header, _ => rule, observe) with { SnapshotWarnings = warnings.AsReadOnly() };
    }

    private static (RecoveryResult? Result, string? Problem) ReplayCandidate(string path, CommandRegistry? registry,
        JournalHeader header, SnapshotStore.Snapshot snapshot, MatchingEngine engine,
        Action<OrderCommand, IReadOnlyList<EngineEvent>>? observe)
    {
        JournalBinding? headerBinding = null;
        JournalBinding? checkpoint = null;
        var journal = JournalReader.Read(path, registry, header, (seq, binding) =>
        {
            if (seq == 0) headerBinding = binding;
            if (seq == snapshot.Seq) checkpoint = binding;
        });
        if (headerBinding!.HeaderHash != snapshot.Binding.HeaderHash)
            return (null, "Snapshot journal header hash mismatch (different journal or generation).");
        long last = 0;
        foreach (var command in journal.Commands)
        {
            last = command.Sequence;
            if (last < snapshot.Seq) continue;
            if (last == snapshot.Seq)
            {
                if (checkpoint != snapshot.Binding) return (null, "Snapshot journal checkpoint mismatch (line checksum or prefix hash).");
                continue;
            }
            IReadOnlyList<EngineEvent> events;
            try { events = Apply(engine, command); }
            catch (InvalidDataException ex) { return (null, $"Snapshot tail replay failed: {ex.Message}"); }
            observe?.Invoke(command, events);
        }
        if (last < snapshot.Seq)
            return (null, $"Snapshot seq {snapshot.Seq} is ahead of complete journal seq {last}.");
        return (new(engine, last, engine.ComputeStateHash(), journal.Warnings) { SnapshotSequence = snapshot.Seq }, null);
    }
}
