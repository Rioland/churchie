using Churchie.Core.Services;

namespace Churchie.Core.Backup;

/// <summary>Small helpers for file paths and names inside backup files.</summary>
public static class BackupPaths
{
    /// <summary>
    /// How two paths are compared: Windows and macOS don't care about capital letters in file
    /// names (C:\Videos\Intro.MP4 and c:\videos\intro.mp4 are the same file), Linux does.
    /// </summary>
    public static StringComparer Comparer { get; } =
        OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;

    private static StringComparison Comparison =>
        OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

    /// <summary>True if <paramref name="path"/> is inside <paramref name="folder"/> (at any depth).</summary>
    public static bool IsInside(string path, string folder)
    {
        var full = Path.GetFullPath(path);
        var start = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar;
        return full.StartsWith(start, Comparison);
    }

    /// <summary>
    /// The name inside the zip of a file from the data folder: "data/" and its place in the
    /// folder, always with "/" between folders (the zip standard, whichever computer made it).
    /// </summary>
    public static string DataEntry(string root, string file) =>
        "data/" + Path.GetRelativePath(root, file).Replace('\\', '/');

    /// <summary>
    /// Where a zip entry like "Songs/abc.json" goes inside <paramref name="folder"/>, or null if
    /// the name tries to climb out of it (like "../../Windows/evil.dll"). A damaged or doctored
    /// backup must never be able to write files elsewhere on the computer.
    /// </summary>
    public static string? SafeJoin(string folder, string relativeEntry)
    {
        var parts = relativeEntry.Split('/', '\\', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return null;
        var full = Path.GetFullPath(Path.Combine(new[] { folder }.Concat(parts).ToArray()));
        return IsInside(full, folder) ? full : null;
    }

    /// <summary>
    /// A file name that can be used on this computer and isn't taken yet in
    /// <paramref name="folder"/>: "Intro.mp4", else "Intro (2).mp4", "Intro (3).mp4"...
    /// Characters Windows doesn't allow in file names are replaced, since a backup made on a
    /// Mac can hold names like "Part 1: Intro.mp4".
    /// </summary>
    /// <param name="taken">Names already used in this folder (so several can be picked before any is written).</param>
    public static string UniqueFileName(string folder, string name, ICollection<string> taken)
    {
        var extension = Path.GetExtension(name);
        var stem = Naming.SafeFileName(Path.GetFileNameWithoutExtension(name)) ?? "File";
        extension = Naming.SafeFileName(extension) is null ? "" : extension;

        var candidate = stem + extension;
        for (var n = 2; taken.Contains(candidate, Comparer) || File.Exists(Path.Combine(folder, candidate)); n++)
            candidate = $"{stem} ({n}){extension}";

        taken.Add(candidate);
        return candidate;
    }

    /// <summary>"2.4 GB", "350 MB", "12 KB": a size people can read.</summary>
    public static string FormatSize(long bytes) => bytes switch
    {
        >= 1L << 30 => $"{bytes / (double)(1L << 30):0.0} GB",
        >= 1L << 20 => $"{bytes / (double)(1L << 20):0} MB",
        >= 1L << 10 => $"{bytes / (double)(1L << 10):0} KB",
        _ => $"{bytes} bytes",
    };
}
