using Churchie.Core.Models;
using Churchie.Core.Services;

namespace Churchie.Core.Backup;

/// <summary>One file that goes into a backup: where it is now, and its name inside the zip.</summary>
public sealed record BackupFile(string SourcePath, string Entry, long Bytes);

/// <summary>
/// Works out what goes into a backup, before anything is written, so the operator can be
/// told how big it will be (and whether to include recordings, which can be large).
///
/// Everything in the data folder goes in (apart from logs and half-written files). Pictures
/// and videos are different: Churchie only remembers where they are (the Media list, the
/// logo, theme backgrounds and picture or video items in schedules), so copies of those
/// files are added too, wherever they are on the computer.
/// </summary>
public sealed class BackupPlan
{
    /// <summary>The ending of backup files.</summary>
    public const string Extension = ".churchie-backup";

    /// <summary>Files in the data folder that are never worth backing up.</summary>
    private static readonly string[] SkippedFileNames = { "video-log.txt", "vlc-log.txt", "crash-log.txt" };

    public List<BackupFile> Files { get; } = new();
    public BackupManifest Manifest { get; } = new();

    /// <summary>Pictures and videos Churchie uses but that couldn't be found (moved or deleted).</summary>
    public List<string> MissingMedia { get; } = new();

    /// <summary>How many recordings there are, and their size, whether or not they go in.</summary>
    public int RecordingCount { get; private set; }
    public long RecordingBytes { get; private set; }

    public long TotalBytes => Files.Sum(f => f.Bytes);

    /// <param name="paths">Where Churchie's data folder is.</param>
    /// <param name="includeRecordings">Whether recordings go in (they can be very large).</param>
    /// <param name="churchieVersion">Written into the backup, e.g. "0.9.1".</param>
    public static BackupPlan Make(AppPaths paths, bool includeRecordings, string churchieVersion)
    {
        var plan = new BackupPlan();
        var root = Path.GetFullPath(paths.Root);
        var recordings = Path.GetFullPath(paths.Recordings);

        // 1. The data folder.
        if (Directory.Exists(root))
        {
            foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            {
                var name = Path.GetFileName(file);
                if (name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) continue; // a save in progress
                if (SkippedFileNames.Contains(name, StringComparer.OrdinalIgnoreCase)) continue;

                var bytes = new FileInfo(file).Length;
                if (BackupPaths.IsInside(file, recordings))
                {
                    plan.RecordingCount++;
                    plan.RecordingBytes += bytes;
                    if (!includeRecordings) continue;
                }
                plan.Files.Add(new BackupFile(file, BackupPaths.DataEntry(root, file), bytes));
            }
        }

        // 2. Pictures and videos, wherever they are.
        var number = 0;
        foreach (var media in MediaInUse(paths))
        {
            if (!File.Exists(media))
            {
                plan.MissingMedia.Add(media);
                continue;
            }

            string entry;
            if (BackupPaths.IsInside(media, root))
            {
                // Already in the data folder, so already in the backup: only note where it is.
                entry = BackupPaths.DataEntry(root, media);
            }
            else
            {
                // A numbered folder for each file, so two files with the same name can't clash.
                number++;
                entry = $"media/{number}/{Path.GetFileName(media)}";
                plan.Files.Add(new BackupFile(media, entry, new FileInfo(media).Length));
            }
            plan.Manifest.Media.Add(new BackupMediaFile { OriginalPath = media, Entry = entry });
        }

        // 3. The description.
        var manifest = plan.Manifest;
        manifest.ChurchieVersion = churchieVersion;
        manifest.ComputerName = Environment.MachineName;
        manifest.SongCount = Directory.Exists(paths.Songs) ? Directory.GetFiles(paths.Songs, "*.json").Length : 0;
        manifest.MediaCount = manifest.Media.Count;
        manifest.IncludesRecordings = includeRecordings;
        manifest.RecordingCount = includeRecordings ? plan.RecordingCount : 0;
        manifest.TotalBytes = plan.TotalBytes;
        return plan;
    }

    /// <summary>
    /// Every picture and video file Churchie remembers, once each: the Media list, the logo,
    /// the two theme backgrounds, and picture or video items in the schedules kept in the
    /// data folder (the current one and any saved in its Schedules folder).
    /// </summary>
    public static List<string> MediaInUse(AppPaths paths)
    {
        var found = new List<string>();
        void Add(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            if (!found.Contains(path, BackupPaths.Comparer)) found.Add(path);
        }

        var settings = SettingsStore.Load(paths.SettingsFile);
        foreach (var file in settings.MediaFiles) Add(file);
        Add(settings.LogoPath);
        Add(settings.SongTheme.BackgroundImage);
        Add(settings.ScriptureTheme.BackgroundImage);

        foreach (var schedule in SchedulesIn(paths.Root))
            foreach (var item in schedule.Items)
                if (item.Kind == ScheduleItemKind.Media) Add(item.MediaPath);

        return found;
    }

    /// <summary>The schedules (.churchie files) in a folder and the folders inside it. Damaged ones are skipped.</summary>
    public static IEnumerable<(string Path, Schedule Schedule)> ScheduleFilesIn(string folder)
    {
        if (!Directory.Exists(folder)) yield break;
        foreach (var file in Directory.EnumerateFiles(folder, "*" + ScheduleStore.Extension, SearchOption.AllDirectories))
        {
            Schedule? schedule = null;
            try { schedule = ScheduleStore.Load(file); }
            catch { /* a damaged schedule is copied as it is, but its pictures can't be found */ }
            if (schedule is not null) yield return (file, schedule);
        }
    }

    private static IEnumerable<Schedule> SchedulesIn(string folder) =>
        ScheduleFilesIn(folder).Select(s => s.Schedule);
}
