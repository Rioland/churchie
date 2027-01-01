namespace Churchie.Core.Backup;

/// <summary>
/// The description at the top of every backup file (the "backup.json" entry).
///
/// A backup file is an ordinary zip file with a different ending (.churchie-backup):
///   backup.json          this description
///   data/...             a copy of Churchie's data folder: settings, songs, Bibles,
///                        schedules and (if chosen) recordings
///   media/1/Logo.png     copies of pictures and videos that were kept elsewhere on the
///   media/2/Intro.mp4    old computer (Churchie only remembers where those are)
/// </summary>
public sealed class BackupManifest
{
    /// <summary>The name of this description inside the zip file.</summary>
    public const string EntryName = "backup.json";

    /// <summary>
    /// The layout version. A later Churchie that changes the layout raises it, so an older
    /// Churchie can say "this backup is from a newer version" instead of restoring half of it.
    /// </summary>
    public const int CurrentFormat = 1;

    public int Format { get; set; } = CurrentFormat;
    public DateTime CreatedAt { get; set; }
    public string ChurchieVersion { get; set; } = "";

    /// <summary>The computer the backup was made on, to tell backups apart.</summary>
    public string ComputerName { get; set; } = "";

    public int SongCount { get; set; }
    public int MediaCount { get; set; }
    public int RecordingCount { get; set; }
    public bool IncludesRecordings { get; set; }

    /// <summary>The size of everything in the backup before zipping, in bytes.</summary>
    public long TotalBytes { get; set; }

    /// <summary>
    /// Every picture and video Churchie uses, by the path it had on the old computer, and
    /// where its copy is in the backup. Restoring uses this to point Churchie at the copies.
    /// </summary>
    public List<BackupMediaFile> Media { get; set; } = new();
}

/// <summary>One picture or video: where it was, and where its copy is in the backup.</summary>
public sealed class BackupMediaFile
{
    /// <summary>The full path on the old computer, e.g. C:\Users\Pastor\Videos\Intro.mp4.</summary>
    public string OriginalPath { get; set; } = "";

    /// <summary>
    /// The copy's name inside the zip: "media/2/Intro.mp4" for a file from outside the data
    /// folder, or "data/Backgrounds/Sky.jpg" for one that was already inside it.
    /// </summary>
    public string Entry { get; set; } = "";
}
