using System.Globalization;

namespace Churchie.Core.Audio;

/// <summary>One saved recording, as shown in the list on the Record tab.</summary>
public sealed record RecordingFile(string Path, string Name, DateTime Modified, long Size, TimeSpan? Duration)
{
    /// <summary>"FLAC", "MP3" or "WAV".</summary>
    public string Format => System.IO.Path.GetExtension(Path).TrimStart('.').ToUpperInvariant();

    /// <summary>True for a .wav or .flac recording that "Make smaller" can turn into an MP3.</summary>
    public bool CanShrink => RecordingShrinker.CanShrink(Path);
}

/// <summary>Names, lists and describes the recordings in the recordings folder.</summary>
public static class RecordingFiles
{
    /// <summary>
    /// New recordings are .flac: the same sound as .wav, in about half the space
    /// (see <see cref="FlacWriter"/>). Recordings made before version 0.5 are .wav.
    /// "Make smaller" turns either into an .mp3 (see <see cref="RecordingShrinker"/>).
    /// </summary>
    public const string Extension = ".flac";

    /// <summary>The kinds of file shown in the recordings list.</summary>
    public static readonly string[] Extensions = { ".flac", ".mp3", ".wav" };

    /// <summary>
    /// A file name for a recording that starts now, e.g. "Recording 2026-11-15 09.30.05.flac".
    /// Year first, so the files sort by date; no ":" because Windows doesn't allow it in names.
    /// </summary>
    public static string NewFileName(DateTime now) =>
        "Recording " + now.ToString("yyyy-MM-dd HH.mm.ss", CultureInfo.InvariantCulture) + Extension;

    /// <summary>A path in <paramref name="folder"/> that doesn't exist yet, so nothing is ever overwritten.</summary>
    public static string NewFilePath(string folder, DateTime now)
    {
        var path = System.IO.Path.Combine(folder, NewFileName(now));
        for (var n = 2; File.Exists(path); n++)
            path = System.IO.Path.Combine(folder, System.IO.Path.GetFileNameWithoutExtension(NewFileName(now)) + $" ({n})" + Extension);
        return path;
    }

    /// <summary>
    /// Renames a recording, keeping it in the same folder and keeping its ending (".flac", ".mp3" or ".wav").
    /// </summary>
    /// <param name="newName">The new name without the ending, e.g. "Sunday sermon".</param>
    /// <returns>The recording's new path.</returns>
    /// <exception cref="ArgumentException">The name is empty or only has characters files can't use.</exception>
    /// <exception cref="IOException">Another recording already has that name.</exception>
    public static string Rename(string path, string newName)
    {
        var safe = Services.Naming.SafeFileName(newName)
                   ?? throw new ArgumentException("Please type a name (letters and numbers work best).");
        var folder = System.IO.Path.GetDirectoryName(path) ?? "";
        var target = System.IO.Path.Combine(folder, safe + System.IO.Path.GetExtension(path));

        if (string.Equals(target, path, StringComparison.Ordinal)) return path; // nothing to do
        // Same name with different capitals (e.g. "sermon" → "Sermon") is fine; anything else that exists is not.
        if (File.Exists(target) && !string.Equals(target, path, StringComparison.OrdinalIgnoreCase))
            throw new IOException($"There is already a recording called \"{safe}\".");

        File.Move(path, target);
        return target;
    }

    /// <summary>True for a file the recordings list shows (.flac, .mp3 or .wav, any capitals).</summary>
    public static bool IsRecording(string path) =>
        Extensions.Contains(System.IO.Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    /// <summary>The recordings in a folder, newest first.</summary>
    public static List<RecordingFile> List(string folder)
    {
        if (!Directory.Exists(folder)) return new List<RecordingFile>();

        return new DirectoryInfo(folder)
            .EnumerateFiles()
            .Where(f => IsRecording(f.Name))
            .OrderByDescending(f => f.LastWriteTime)
            .Select(f => new RecordingFile(f.FullName, System.IO.Path.GetFileNameWithoutExtension(f.Name), f.LastWriteTime, f.Length, ReadDuration(f.FullName)))
            .ToList();
    }

    /// <summary>How long a recording is, or null if that can't be told (e.g. a .flac cut off by a power failure).</summary>
    public static TimeSpan? ReadDuration(string path) =>
        System.IO.Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".flac" => FlacReader.ReadInfo(path)?.Duration,
            ".mp3" => Mp3Info.ReadDuration(path),
            _ => WavInfo.ReadDuration(path),
        };

    /// <summary>"4:05" for short recordings, "1:02:03" once they pass an hour.</summary>
    public static string FormatDuration(TimeSpan time)
    {
        if (time < TimeSpan.Zero) time = TimeSpan.Zero;
        var hours = (int)time.TotalHours;
        return hours > 0
            ? $"{hours}:{time.Minutes:00}:{time.Seconds:00}"
            : $"{time.Minutes}:{time.Seconds:00}";
    }

    /// <summary>"850 KB", "12.4 MB" or "1.20 GB".</summary>
    public static string FormatSize(long bytes)
    {
        const double mb = 1024 * 1024;
        if (bytes < mb) return (bytes / 1024.0).ToString("0", CultureInfo.InvariantCulture) + " KB";
        if (bytes < 1024 * mb) return (bytes / mb).ToString("0.0", CultureInfo.InvariantCulture) + " MB";
        return (bytes / (1024 * mb)).ToString("0.00", CultureInfo.InvariantCulture) + " GB";
    }
}
