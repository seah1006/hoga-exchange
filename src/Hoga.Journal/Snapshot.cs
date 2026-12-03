using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Hoga.Engine;

namespace Hoga.Journal;

public sealed record SnapshotWarning(string Path, string Reason);

internal sealed record JournalBinding(string HeaderHash, string LineChecksum, string PrefixHash)
{
    internal static JournalBinding Start(string line, string checksum)
    {
        var hash = Hash(line);
        return new(hash, checksum, hash);
    }

    internal JournalBinding Next(string line, string checksum) =>
        new(HeaderHash, checksum, Hash(PrefixHash + "\n" + line));

    internal static string Hash(string value) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}

internal static class SnapshotStore
{
    private const int Version = 1;
    private const string Suffix = ".snapshot.json";
    private sealed record Envelope(JsonElement Payload, string Checksum);
    internal sealed record Snapshot(int FormatVersion, long Seq, JournalBinding Binding, EngineState State);

    internal static string PathFor(string directory, long seq, JournalBinding binding) =>
        Path.Combine(directory, $"{seq.ToString("D20", CultureInfo.InvariantCulture)}-{binding.PrefixHash}{Suffix}");

    internal static void Save(string directory, JournalBinding binding, EngineState state)
    {
        Directory.CreateDirectory(directory);
        var path = PathFor(directory, state.LastSequence, binding);
        var temporary = path + $".{Guid.NewGuid():N}.tmp";
        try
        {
            var payload = JsonSerializer.SerializeToElement(new Snapshot(Version, state.LastSequence, binding, state), JournalFormat.Json);
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, new Envelope(payload, JournalBinding.Hash(payload.GetRawText())), JournalFormat.Json);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }

    internal static IEnumerable<string> Paths(string directory) =>
        Directory.GetFiles(directory, "*" + Suffix).OrderDescending(StringComparer.Ordinal);

    internal static Snapshot Load(string path)
    {
        using var stream = File.OpenRead(path);
        var envelope = JsonSerializer.Deserialize<Envelope>(stream, JournalFormat.Json)
            ?? throw new InvalidDataException("Null snapshot envelope.");
        if (envelope.Payload.ValueKind != JsonValueKind.Object ||
            envelope.Checksum != JournalBinding.Hash(envelope.Payload.GetRawText()))
            throw new InvalidDataException("Snapshot checksum mismatch.");
        var snapshot = envelope.Payload.Deserialize<Snapshot>(JournalFormat.Json)
            ?? throw new InvalidDataException("Null snapshot payload.");
        if (snapshot.FormatVersion != Version)
            throw new InvalidDataException($"Unsupported snapshot format version: {snapshot.FormatVersion}.");
        if (snapshot.Seq < 1 || snapshot.State is null || snapshot.State.LastSequence != snapshot.Seq ||
            snapshot.Binding is null || !ValidHex(snapshot.Binding.HeaderHash, 64) ||
            !ValidHex(snapshot.Binding.PrefixHash, 64) || !ValidHex(snapshot.Binding.LineChecksum, 16) ||
            !StringComparer.Ordinal.Equals(Path.GetFileName(path), Path.GetFileName(PathFor("", snapshot.Seq, snapshot.Binding))))
            throw new InvalidDataException("Inconsistent snapshot sequence, binding or file name.");
        return snapshot;
    }

    private static bool ValidHex(string? text, int length) => text?.Length == length &&
        text.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
}
