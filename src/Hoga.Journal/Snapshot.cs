using System.Text.Json;
using Hoga.Engine;

namespace Hoga.Journal;

// Format names/version are 임의 지정. Snapshot state is versioned as a whole.
internal sealed record SnapshotFile(int FormatVersion, long Seq, string StateHash, EngineState State);
public sealed record SnapshotWarning(string Path, string Reason);
public sealed record SnapshotOptions(string Directory, int EveryCommands);
public static class SnapshotStore
{
    public static string Save(string directory, MatchingEngine engine)
    {
        Directory.CreateDirectory(directory);
        var state = engine.ExportState();
        var record = new SnapshotFile(1, state.LastSequence, engine.ComputeStateHash(), state);
        var destination = Path.Combine(directory, $"snapshot-{state.LastSequence:D20}.json");
        var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, record, JournalFormat.Json);
                stream.Flush(true);
            }
            File.Move(temporary, destination, overwrite: true);
            return destination;
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    internal static IEnumerable<(string Path, SnapshotFile File, MatchingEngine Engine)> Candidates(
        string directory, JournalHeader header, Func<string, ITickSizeRule>? resolveRule, List<SnapshotWarning> warnings)
    {
        if (!Directory.Exists(directory)) yield break;
        foreach (var path in Directory.EnumerateFiles(directory, "snapshot-*.json").OrderDescending(StringComparer.Ordinal))
        {
            SnapshotFile file;
            MatchingEngine engine;
            try
            {
                using var input = File.OpenRead(path);
                file = JsonSerializer.Deserialize<SnapshotFile>(input, JournalFormat.Json) ?? throw new InvalidDataException("Null snapshot.");
                if (file.FormatVersion != 1 || file.Seq != file.State.LastSequence || file.Seq < 0 ||
                    file.State.BasePrice != header.BasePrice || file.State.TickSizeRuleId != header.TickSizeRuleId ||
                    file.State.Options != (header.Options ?? new EngineOptions()))
                    throw new InvalidDataException("Snapshot format, sequence or configuration mismatch.");
                var rule = resolveRule is null ? new TickSizeTable() : resolveRule(header.TickSizeRuleId);
                engine = MatchingEngine.ImportState(file.State, rule);
                if (engine.ComputeStateHash() != file.StateHash) throw new InvalidDataException("Snapshot state hash mismatch.");
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or JsonException or ArgumentException or InvalidOperationException or NullReferenceException)
            { warnings.Add(new(path, ex.Message)); continue; }
            yield return (path, file, engine);
        }
    }
}
