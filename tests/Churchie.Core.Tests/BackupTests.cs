using System.IO.Compression;
using Churchie.Core.Backup;
using Churchie.Core.Models;
using Churchie.Core.Services;
using Xunit;

namespace Churchie.Core.Tests;

/// <summary>
/// Backing up on one computer and restoring on another, played out in temporary folders:
/// "PC A" has a data folder plus pictures and videos elsewhere on its disk; "PC B" is the
/// new computer.
/// </summary>
public class BackupTests : IDisposable
{
    private readonly string _temp = Path.Combine(Path.GetTempPath(), $"churchie-backup-{Guid.NewGuid():N}");
    private readonly AppPaths _pcA;
    private readonly AppPaths _pcB;
    private readonly string _pictures; // a folder on PC A outside Churchie's data folder

    public BackupTests()
    {
        _pcA = new AppPaths(Path.Combine(_temp, "A", "Churchie"));
        _pcB = new AppPaths(Path.Combine(_temp, "B", "Churchie"));
        _pictures = Path.Combine(_temp, "A", "Pictures");
        Directory.CreateDirectory(_pictures);
        _pcA.EnsureCreated();
    }

    public void Dispose()
    {
        try { Directory.Delete(_temp, recursive: true); } catch { /* temporary files */ }
    }

    private string MakeFile(string path, string content = "x")
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    /// <summary>PC A as a church might have it set up.</summary>
    private void SetUpPcA()
    {
        MakeFile(Path.Combine(_pcA.Songs, $"{Guid.NewGuid()}.json"), "{}");
        MakeFile(Path.Combine(_pcA.Songs, $"{Guid.NewGuid()}.json"), "{}");
        MakeFile(Path.Combine(_pcA.Bibles, "my-bible.xml"), "<bible/>");
        MakeFile(Path.Combine(_pcA.Recordings, "Sermon.mp3"), new string('s', 5000));
        MakeFile(Path.Combine(_pcA.Root, "video-log.txt"), "log");
        MakeFile(Path.Combine(_pcA.Root, "settings.json.tmp"), "half-written");

        var video = MakeFile(Path.Combine(_pictures, "Opening video.mp4"), "video");
        var logo = MakeFile(Path.Combine(_pictures, "Logo.png"), "logo");
        var background = MakeFile(Path.Combine(_pictures, "Sky.jpg"), "sky");
        var inside = MakeFile(Path.Combine(_pcA.Root, "Backgrounds", "Cross.jpg"), "cross");
        var easterVideo = MakeFile(Path.Combine(_pictures, "Easter", "Opening video.mp4"), "easter video");

        var settings = new AppSettings
        {
            MediaFiles = { video, inside },
            MediaNames = { [video] = "Welcome video" },
            LogoPath = logo,
            ProjectorScreen = new SavedScreen { Name = "EPSON", X = 1920 },
            MinisterScreen = new SavedScreen { Name = "LG TV", X = 3840 },
            RecordingDevice = "USB microphone",
            RecordingLevelDecibels = -9,
        };
        settings.SongTheme.BackgroundImage = background;
        SettingsStore.Save(_pcA.SettingsFile, settings);

        ScheduleStore.Save(_pcA.AutosaveSchedule, new Schedule { Items = { ScheduleItem.ForMedia(video) } });
        ScheduleStore.Save(Path.Combine(_pcA.Schedules, "Easter.churchie"), new Schedule
        {
            Items = { ScheduleItem.ForMedia(easterVideo), ScheduleItem.ForMedia(Path.Combine(_pictures, "Deleted.mp4")) },
        });
    }

    private string BackUp(bool includeRecordings = true)
    {
        var backup = Path.Combine(_temp, "Sunday" + BackupPlan.Extension);
        BackupWriter.Write(BackupPlan.Make(_pcA, includeRecordings, "0.9.1"), backup);
        return backup;
    }

    private void RestoreOnPcB(string backup)
    {
        BackupRestorer.Prepare(backup, _pcB);
        BackupRestorer.FinishPendingRestore(_pcB); // what Churchie does when it next opens
    }

    [Fact]
    public void The_plan_has_the_data_folder_and_the_pictures_and_videos_kept_elsewhere()
    {
        SetUpPcA();

        var plan = BackupPlan.Make(_pcA, includeRecordings: true, "0.9.1");
        var entries = plan.Files.Select(f => f.Entry).ToList();

        Assert.Contains("data/settings.json", entries);
        Assert.Contains("data/Bibles/my-bible.xml", entries);
        Assert.Contains("data/Recordings/Sermon.mp3", entries);
        Assert.Contains("data/Schedules/Easter.churchie", entries);
        Assert.Contains("data/Backgrounds/Cross.jpg", entries);
        Assert.Equal(2, entries.Count(e => e.StartsWith("data/Songs/")));
        Assert.DoesNotContain("data/video-log.txt", entries);
        Assert.DoesNotContain(entries, e => e.EndsWith(".tmp"));

        // The video, logo, theme background and Easter video, each copied once.
        Assert.Equal(4, entries.Count(e => e.StartsWith("media/")));
        Assert.Equal(5, plan.Manifest.MediaCount); // ...plus the background already in the data folder
        Assert.Equal(2, plan.Manifest.SongCount);
        Assert.Equal(1, plan.RecordingCount);
        Assert.Equal(5000, plan.RecordingBytes);

        // The deleted video is reported, not silently forgotten.
        Assert.Single(plan.MissingMedia);
        Assert.EndsWith("Deleted.mp4", plan.MissingMedia[0]);
    }

    [Fact]
    public void Recordings_can_be_left_out()
    {
        SetUpPcA();

        var plan = BackupPlan.Make(_pcA, includeRecordings: false, "0.9.1");

        Assert.DoesNotContain(plan.Files, f => f.Entry.StartsWith("data/Recordings/"));
        Assert.Equal(1, plan.RecordingCount); // still counted, to say how much was left out
        Assert.False(plan.Manifest.IncludesRecordings);
    }

    [Fact]
    public void Everything_comes_back_on_the_new_computer_and_points_at_the_copies()
    {
        SetUpPcA();
        var backup = BackUp();

        RestoreOnPcB(backup);

        // Songs, Bibles, recordings and schedules.
        Assert.Equal(2, Directory.GetFiles(_pcB.Songs, "*.json").Length);
        Assert.True(File.Exists(Path.Combine(_pcB.Bibles, "my-bible.xml")));
        Assert.Equal(new string('s', 5000), File.ReadAllText(Path.Combine(_pcB.Recordings, "Sermon.mp3")));

        // Pictures and videos are copied into the data folder's Media folder, and everything points there.
        var settings = SettingsStore.Load(_pcB.SettingsFile);
        var media = Path.Combine(_pcB.Root, "Media");
        var video = Path.Combine(media, "Opening video.mp4");
        Assert.Equal(video, settings.MediaFiles[0]);
        Assert.Equal("video", File.ReadAllText(video));
        Assert.Equal(Path.Combine(_pcB.Root, "Backgrounds", "Cross.jpg"), settings.MediaFiles[1]);
        Assert.Equal("cross", File.ReadAllText(settings.MediaFiles[1]));
        Assert.Equal(Path.Combine(media, "Logo.png"), settings.LogoPath);
        Assert.Equal(Path.Combine(media, "Sky.jpg"), settings.SongTheme.BackgroundImage);
        Assert.Equal("Welcome video", settings.MediaNames[video]);

        // The old computer's screens and microphone don't carry over; other settings do.
        Assert.Null(settings.ProjectorScreen);
        Assert.Null(settings.MinisterScreen);
        Assert.Null(settings.RecordingDevice);
        Assert.Equal(-9, settings.RecordingLevelDecibels);

        // Schedules point at the copies too. Two videos called "Opening video.mp4" don't clash.
        Assert.Equal(video, ScheduleStore.Load(_pcB.AutosaveSchedule).Items[0].MediaPath);
        var easter = ScheduleStore.Load(Path.Combine(_pcB.Schedules, "Easter.churchie"));
        Assert.Equal(Path.Combine(media, "Opening video (2).mp4"), easter.Items[0].MediaPath);
        Assert.Equal("easter video", File.ReadAllText(easter.Items[0].MediaPath!));
        Assert.EndsWith("Deleted.mp4", easter.Items[1].MediaPath); // missing before, left as it was
    }

    [Fact]
    public void The_new_computers_own_data_is_kept_not_deleted()
    {
        SetUpPcA();
        _pcB.EnsureCreated();
        MakeFile(Path.Combine(_pcB.Songs, "song-typed-on-pc-b.json"), "{}");

        var keptAs = BackupRestorer.FinishPendingRestore(_pcB);
        Assert.Null(keptAs); // nothing waiting yet

        BackupRestorer.Prepare(BackUp(), _pcB);
        // Before Churchie restarts, the current data folder is untouched.
        Assert.True(File.Exists(Path.Combine(_pcB.Songs, "song-typed-on-pc-b.json")));

        keptAs = BackupRestorer.FinishPendingRestore(_pcB);

        Assert.NotNull(keptAs);
        Assert.Contains("(before restore", keptAs);
        Assert.True(File.Exists(Path.Combine(keptAs!, "Songs", "song-typed-on-pc-b.json")));
        Assert.False(File.Exists(Path.Combine(_pcB.Songs, "song-typed-on-pc-b.json")));
        Assert.False(Directory.Exists(BackupRestorer.StagingFolder(_pcB)));

        // ...and Churchie says where, when it opens.
        Assert.Contains(keptAs, BackupRestorer.TakeNote(_pcB));
    }

    [Fact]
    public void Churchie_says_once_what_was_restored()
    {
        SetUpPcA();
        RestoreOnPcB(BackUp());

        var note = BackupRestorer.TakeNote(_pcB);

        Assert.NotNull(note);
        Assert.Contains("2 songs", note);
        Assert.Contains("5 pictures and videos", note);
        Assert.Contains("1 recordings", note);
        Assert.Null(BackupRestorer.TakeNote(_pcB)); // only the first time
    }

    [Fact]
    public void A_backup_without_recordings_restores_without_them()
    {
        SetUpPcA();

        RestoreOnPcB(BackUp(includeRecordings: false));

        Assert.False(Directory.Exists(_pcB.Recordings) && Directory.EnumerateFiles(_pcB.Recordings).Any());
        Assert.Equal(2, Directory.GetFiles(_pcB.Songs, "*.json").Length);
    }

    [Fact]
    public void An_unfinished_restore_is_thrown_away_at_start_up()
    {
        _pcB.EnsureCreated();
        MakeFile(Path.Combine(_pcB.Songs, "mine.json"), "{}");
        MakeFile(Path.Combine(BackupRestorer.StagingFolder(_pcB), "settings.json"), "{}"); // no "ready" marker

        Assert.Null(BackupRestorer.FinishPendingRestore(_pcB));

        Assert.False(Directory.Exists(BackupRestorer.StagingFolder(_pcB)));
        Assert.True(File.Exists(Path.Combine(_pcB.Songs, "mine.json")));
    }

    [Fact]
    public void A_file_that_isnt_a_backup_is_refused_with_a_clear_message()
    {
        var notZip = MakeFile(Path.Combine(_temp, "photo" + BackupPlan.Extension), "not a zip");
        var otherZip = Path.Combine(_temp, "other.zip");
        using (var zip = ZipFile.Open(otherZip, ZipArchiveMode.Create)) zip.CreateEntry("readme.txt");

        Assert.Contains("can't be read", Assert.Throws<InvalidDataException>(() => BackupRestorer.ReadManifest(notZip)).Message);
        Assert.Contains("isn't a Churchie backup", Assert.Throws<InvalidDataException>(() => BackupRestorer.ReadManifest(otherZip)).Message);
    }

    [Fact]
    public void A_backup_from_a_newer_Churchie_asks_for_an_update()
    {
        var newer = Path.Combine(_temp, "newer" + BackupPlan.Extension);
        using (var zip = ZipFile.Open(newer, ZipArchiveMode.Create))
        using (var writer = new StreamWriter(zip.CreateEntry(BackupManifest.EntryName).Open()))
            writer.Write("{\"format\": 99, \"churchieVersion\": \"2.0.0\"}");

        var error = Assert.Throws<InvalidDataException>(() => BackupRestorer.ReadManifest(newer));

        Assert.Contains("newer Churchie (2.0.0)", error.Message);
    }

    [Fact]
    public void A_doctored_backup_cannot_write_outside_the_data_folder()
    {
        var evil = Path.Combine(_temp, "evil" + BackupPlan.Extension);
        using (var zip = ZipFile.Open(evil, ZipArchiveMode.Create))
        {
            using (var writer = new StreamWriter(zip.CreateEntry(BackupManifest.EntryName).Open()))
                writer.Write("{\"format\": 1}");
            using (var writer = new StreamWriter(zip.CreateEntry("data/../../escaped.txt").Open()))
                writer.Write("gotcha");
        }

        BackupRestorer.Prepare(evil, _pcB);

        Assert.False(File.Exists(Path.Combine(_temp, "B", "escaped.txt")));
        Assert.False(File.Exists(Path.Combine(_temp, "escaped.txt")));
    }

    [Fact]
    public void A_cancelled_backup_leaves_no_file_behind()
    {
        SetUpPcA();
        var backup = Path.Combine(_temp, "cancelled" + BackupPlan.Extension);
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() =>
            BackupWriter.Write(BackupPlan.Make(_pcA, true, "0.9.1"), backup, null, cancel.Token));

        Assert.False(File.Exists(backup));
        Assert.False(File.Exists(backup + ".part"));
    }

    [Fact]
    public void Progress_is_reported_up_to_all_of_it()
    {
        SetUpPcA();
        var reports = new List<BackupProgress>();
        var plan = BackupPlan.Make(_pcA, true, "0.9.1");

        BackupWriter.Write(plan, Path.Combine(_temp, "p" + BackupPlan.Extension), new ListProgress(reports));

        Assert.NotEmpty(reports);
        Assert.Equal(100, reports[^1].Percent);
        Assert.Equal(plan.TotalBytes, reports[^1].DoneBytes);
    }

    /// <summary>Collects progress reports straight away (Progress&lt;T&gt; would report them later).</summary>
    private sealed class ListProgress(List<BackupProgress> reports) : IProgress<BackupProgress>
    {
        public void Report(BackupProgress value) => reports.Add(value);
    }

    [Theory]
    [InlineData("Intro.mp4", "Intro.mp4")]
    [InlineData("Part 1: Intro.mp4", "Part 1 Intro.mp4")] // a Mac name Windows wouldn't allow
    [InlineData("???.png", "File.png")]
    public void Copied_files_get_names_this_computer_allows(string name, string expected)
    {
        Assert.Equal(expected, BackupPaths.UniqueFileName(_temp, name, new List<string>()));
    }

    [Theory]
    [InlineData(500, "500 bytes")]
    [InlineData(12_000, "12 KB")]
    [InlineData(350L * 1024 * 1024, "350 MB")]
    [InlineData(2_576_980_378, "2.4 GB")]
    public void Sizes_read_like_people_say_them(long bytes, string expected)
    {
        Assert.Equal(expected, BackupPaths.FormatSize(bytes));
    }
}
