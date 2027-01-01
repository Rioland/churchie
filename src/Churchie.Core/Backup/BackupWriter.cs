using System.IO.Compression;
using System.Text.Json;
using Churchie.Core.Services;

namespace Churchie.Core.Backup;

/// <summary>How far a backup or restore has got, for the status line.</summary>
/// <param name="DoneBytes">Bytes copied so far.</param>
/// <param name="TotalBytes">Bytes to copy in all.</param>
/// <param name="CurrentFile">The file being copied now (just its name).</param>
public sealed record BackupProgress(long DoneBytes, long TotalBytes, string CurrentFile)
{
    /// <summary>0 to 100.</summary>
    public int Percent => TotalBytes <= 0 ? 100 : (int)Math.Min(100, DoneBytes * 100 / TotalBytes);
}

/// <summary>Writes a <see cref="BackupPlan"/> into one backup file.</summary>
public static class BackupWriter
{
    /// <summary>
    /// Kinds of file that are already squeezed (pictures, videos, sound, zips). Zipping them
    /// again takes a long time and saves almost nothing, so they are stored as they are.
    /// </summary>
    private static readonly HashSet<string> AlreadyCompressed = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".m4v", ".mov", ".avi", ".mkv", ".webm", ".wmv", ".mpg", ".mpeg",
        ".jpg", ".jpeg", ".png", ".gif", ".webp", ".mp3", ".flac", ".m4a", ".ogg",
        ".zip", ".gz", ".churchie-backup",
    };

    /// <summary>
    /// Writes the backup. It is written under a temporary name first and only gets its real
    /// name when it is complete, so a backup that was cancelled or failed half-way (a full USB
    /// stick, say) never looks like a good one.
    /// </summary>
    public static void Write(BackupPlan plan, string backupPath, IProgress<BackupProgress>? progress = null,
        CancellationToken cancel = default)
    {
        var temp = backupPath + ".part";
        try
        {
            using (var stream = File.Create(temp))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                plan.Manifest.CreatedAt = DateTime.Now;
                var description = zip.CreateEntry(BackupManifest.EntryName, CompressionLevel.Optimal);
                using (var entryStream = description.Open())
                    JsonSerializer.Serialize(entryStream, plan.Manifest, JsonFile.Options);

                long done = 0;
                var total = plan.TotalBytes;
                var buffer = new byte[1 << 20]; // copy a megabyte at a time
                foreach (var file in plan.Files)
                {
                    cancel.ThrowIfCancellationRequested();
                    progress?.Report(new BackupProgress(done, total, Path.GetFileName(file.SourcePath)));

                    var level = AlreadyCompressed.Contains(Path.GetExtension(file.SourcePath))
                        ? CompressionLevel.NoCompression
                        : CompressionLevel.Optimal;
                    var entry = zip.CreateEntry(file.Entry, level);
                    entry.LastWriteTime = File.GetLastWriteTime(file.SourcePath);

                    using var source = File.OpenRead(file.SourcePath);
                    using var target = entry.Open();
                    int read;
                    while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        cancel.ThrowIfCancellationRequested();
                        target.Write(buffer, 0, read);
                        done += read;
                        progress?.Report(new BackupProgress(done, total, Path.GetFileName(file.SourcePath)));
                    }
                }
            }
            File.Move(temp, backupPath, overwrite: true);
        }
        catch
        {
            try { File.Delete(temp); } catch { /* nothing more we can do */ }
            throw;
        }
    }
}
