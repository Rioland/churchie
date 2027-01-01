using System.IO.Compression;
using System.Text.Json;
using Churchie.Core.Models;
using Churchie.Core.Services;

namespace Churchie.Core.Backup;

/// <summary>What a restore brought back, for the message at the end.</summary>
public sealed record RestoreSummary(int SongCount, int MediaCount, int RecordingCount, DateTime BackupDate);

/// <summary>
/// Puts a backup back on a computer, in two steps:
///
/// 1. <see cref="Prepare"/> unpacks the backup into a folder beside the data folder (for
///    example "Churchie.restoring" next to "Churchie"), copies the pictures and videos into
///    its Media folder, and points settings and schedules at those copies.
/// 2. The next time Churchie starts, before it reads anything, <see cref="FinishPendingRestore"/>
///    renames the old data folder to "Churchie (before restore ...)" and the unpacked one to
///    "Churchie".
///
/// Doing the swap at start-up means nothing is replaced while Churchie has the old files open
/// or still holds the old songs and settings in memory (which it would save over the restored
/// ones). And the old data is kept, never deleted, in case the wrong backup was picked.
/// </summary>
public static class BackupRestorer
{
    /// <summary>Written last into the unpacked folder: without it the unpacking didn't finish.</summary>
    private const string ReadyMarker = ".restore-ready";

    /// <summary>A note left in the restored folder, so Churchie can say what happened when it opens.</summary>
    public const string NoteFile = "restored-from-backup.txt";

    /// <summary>Where a backup is unpacked before Churchie next starts.</summary>
    public static string StagingFolder(AppPaths paths) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(paths.Root)) + ".restoring";

    /// <summary>Reads a backup's description, or explains why the file can't be used.</summary>
    public static BackupManifest ReadManifest(string backupPath)
    {
        const string unreadable = "This file can't be read as a Churchie backup. It may be damaged or still copying.";

        ZipArchive zip;
        try
        {
            zip = ZipFile.OpenRead(backupPath);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            throw new InvalidDataException(unreadable, ex); // not a zip file at all, or cut short
        }

        using (zip)
        {
            var entry = zip.GetEntry(BackupManifest.EntryName)
                        ?? throw new InvalidDataException("This file isn't a Churchie backup.");
            BackupManifest? manifest;
            try
            {
                using var stream = entry.Open();
                manifest = JsonSerializer.Deserialize<BackupManifest>(stream, JsonFile.Options);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException)
            {
                throw new InvalidDataException(unreadable, ex);
            }

            if (manifest is null) throw new InvalidDataException("This file isn't a Churchie backup.");
            if (manifest.Format > BackupManifest.CurrentFormat)
                throw new InvalidDataException(
                    $"This backup was made by a newer Churchie ({manifest.ChurchieVersion}). Install the latest Churchie to restore it.");
            return manifest;
        }
    }

    /// <summary>
    /// Step 1: unpacks the backup beside the data folder, ready for Churchie's next start.
    /// Nothing in the current data folder is touched.
    /// </summary>
    public static RestoreSummary Prepare(string backupPath, AppPaths paths, IProgress<BackupProgress>? progress = null,
        CancellationToken cancel = default)
    {
        var manifest = ReadManifest(backupPath);
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(paths.Root));
        // The unpacked folder goes beside the data folder, which needs a folder around it.
        if (Path.GetDirectoryName(root) is null)
            throw new InvalidOperationException(
                "Churchie's data folder is the top of a drive, so a backup can't be restored into it. Use a folder on the drive instead.");
        var staging = StagingFolder(paths);
        if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); // an earlier, unfinished try
        Directory.CreateDirectory(staging);

        try
        {
            // Where each picture or video copy ends up on this computer, by its name in the zip.
            var placed = new Dictionary<string, string>(StringComparer.Ordinal);
            var mediaFolder = Path.Combine(staging, "Media");
            var takenNames = new List<string>();

            using (var zip = ZipFile.OpenRead(backupPath))
            {
                var total = zip.Entries.Sum(e => e.Length);
                long done = 0;
                foreach (var entry in zip.Entries)
                {
                    cancel.ThrowIfCancellationRequested();
                    if (entry.FullName.EndsWith('/')) continue; // a folder, not a file

                    string? target = null;
                    if (entry.FullName.StartsWith("data/", StringComparison.Ordinal))
                    {
                        target = BackupPaths.SafeJoin(staging, entry.FullName["data/".Length..]);
                    }
                    else if (entry.FullName.StartsWith("media/", StringComparison.Ordinal))
                    {
                        Directory.CreateDirectory(mediaFolder);
                        var name = BackupPaths.UniqueFileName(mediaFolder, entry.Name, takenNames);
                        target = Path.Combine(mediaFolder, name);
                        // Its final place: the same file once the staging folder becomes the data folder.
                        placed[entry.FullName] = Path.Combine(root, "Media", name);
                    }
                    if (target is null) continue; // backup.json, or a name that tries to escape the folder

                    progress?.Report(new BackupProgress(done, total, entry.Name));
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    entry.ExtractToFile(target, overwrite: true);
                    done += entry.Length;
                }
                progress?.Report(new BackupProgress(total, total, ""));
            }

            // Old path on the other computer -> path of the copy on this one.
            var moved = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var media in manifest.Media)
            {
                if (media.Entry.StartsWith("data/", StringComparison.Ordinal))
                {
                    var relative = media.Entry["data/".Length..].Split('/', StringSplitOptions.RemoveEmptyEntries);
                    moved[media.OriginalPath] = Path.Combine(new[] { root }.Concat(relative).ToArray());
                }
                else if (placed.TryGetValue(media.Entry, out var copy))
                {
                    moved[media.OriginalPath] = copy;
                }
            }

            RewriteSettings(Path.Combine(staging, "settings.json"), moved);
            foreach (var (file, schedule) in BackupPlan.ScheduleFilesIn(staging))
            {
                RewriteSchedule(schedule, moved);
                ScheduleStore.Save(file, schedule);
            }

            var summary = new RestoreSummary(manifest.SongCount, manifest.MediaCount, manifest.RecordingCount, manifest.CreatedAt);
            File.WriteAllText(Path.Combine(staging, NoteFile),
                $"Restored the backup made on {manifest.CreatedAt:d MMMM yyyy}" +
                (string.IsNullOrEmpty(manifest.ComputerName) ? "" : $" on {manifest.ComputerName}") +
                $": {manifest.SongCount} songs, {manifest.MediaCount} pictures and videos" +
                (manifest.IncludesRecordings ? $", {manifest.RecordingCount} recordings." : "."));
            File.WriteAllText(Path.Combine(staging, ReadyMarker), DateTime.Now.ToString("O"));
            return summary;
        }
        catch
        {
            try { Directory.Delete(staging, recursive: true); } catch { /* try again next time */ }
            throw;
        }
    }

    /// <summary>
    /// Step 2, at start-up before anything is read: if a restore is waiting, the old data
    /// folder is renamed out of the way (kept, not deleted) and the restored one takes its
    /// place. Returns the old folder's new path, or null when there was nothing to do.
    /// </summary>
    public static string? FinishPendingRestore(AppPaths paths)
    {
        var staging = StagingFolder(paths);
        if (!Directory.Exists(staging)) return null;

        // Unpacking stopped half-way (Churchie closed, the disk filled up): throw it away.
        if (!File.Exists(Path.Combine(staging, ReadyMarker)))
        {
            Directory.Delete(staging, recursive: true);
            return null;
        }

        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(paths.Root));
        string? keptAs = null;
        if (Directory.Exists(root))
        {
            keptAs = $"{root} (before restore {DateTime.Now:yyyy-MM-dd HH.mm})";
            for (var n = 2; Directory.Exists(keptAs); n++)
                keptAs = $"{root} (before restore {DateTime.Now:yyyy-MM-dd HH.mm}) {n}";
            Directory.Move(root, keptAs);
        }
        Directory.Move(staging, root);
        File.Delete(Path.Combine(root, ReadyMarker));

        var note = Path.Combine(root, NoteFile);
        if (keptAs is not null && File.Exists(note))
            File.AppendAllText(note, $"\n\nWhat was on this computer before is kept, in case you need it, in:\n{keptAs}");
        return keptAs ?? root;
    }

    /// <summary>
    /// The note a finished restore left, or null. It is removed once read, so Churchie
    /// only mentions the restore the first time it opens afterwards.
    /// </summary>
    public static string? TakeNote(AppPaths paths)
    {
        var note = Path.Combine(paths.Root, NoteFile);
        if (!File.Exists(note)) return null;
        try
        {
            var text = File.ReadAllText(note).Trim();
            File.Delete(note);
            return text;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Points the restored settings at the copied pictures and videos. The projector screen,
    /// the minister's screen and the microphone belonged to the old computer, so they go back
    /// to automatic; everything else (themes, timer, recording level...) stays as it was.
    /// </summary>
    private static void RewriteSettings(string settingsFile, IReadOnlyDictionary<string, string> moved)
    {
        if (!File.Exists(settingsFile)) return;
        var settings = SettingsStore.Load(settingsFile);

        string? Move(string? path) => path is not null && moved.TryGetValue(path, out var copy) ? copy : path;

        settings.MediaFiles = settings.MediaFiles.Select(f => Move(f)!).ToList();
        var names = new Dictionary<string, string>();
        foreach (var (file, name) in settings.MediaNames) names[Move(file)!] = name;
        settings.MediaNames = names;
        settings.LogoPath = Move(settings.LogoPath);
        settings.SongTheme.BackgroundImage = Move(settings.SongTheme.BackgroundImage);
        settings.ScriptureTheme.BackgroundImage = Move(settings.ScriptureTheme.BackgroundImage);

        settings.ProjectorScreen = null;
        settings.MinisterScreen = null;
        settings.RecordingDevice = null;

        SettingsStore.Save(settingsFile, settings);
    }

    /// <summary>Points a restored schedule's picture and video items at the copies.</summary>
    private static void RewriteSchedule(Schedule schedule, IReadOnlyDictionary<string, string> moved)
    {
        foreach (var item in schedule.Items)
            if (item.MediaPath is not null && moved.TryGetValue(item.MediaPath, out var copy))
                item.MediaPath = copy;
    }
}
