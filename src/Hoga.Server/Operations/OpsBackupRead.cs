using System.Globalization;

namespace Hoga.Server.Operations;

internal sealed partial class BackupService
{
    // Only atomically published archives, including files from a previous process.
    internal OpsBackup ReadOpsBackup()
    {
        var directory = Path.GetFullPath(config["Operations:BackupDirectory"] ?? "data/backups", environment.ContentRootPath);
        var count = 0;
        DateTime? last = null;
        long bytes = 0;
        try
        {
            foreach (var file in new DirectoryInfo(directory).EnumerateFiles("hoga-*.zip"))
            {
                if (!DateTime.TryParseExact(file.Name, $"'hoga-'{Stamp}'Z.zip'", CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out _)) continue;
                try
                {
                    var size = file.Length;
                    var completion = file.LastWriteTimeUtc;
                    count++;
                    if (last is null || completion > last)
                    {
                        last = completion;
                        bytes = size;
                    }
                }
                catch (FileNotFoundException) { /* retention raced with enumeration */ }
            }
        }
        catch (DirectoryNotFoundException) { }
        return new(last, count, bytes);
    }
}
