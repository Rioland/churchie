using Churchie.Core.Backup;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Churchie.App.ViewModels;

// File → Back up to a file… and File → Restore from a backup…: everything in one file, to keep
// safe or to move Churchie to another computer. The work itself is in Core (Churchie.Core.Backup);
// this part asks the questions and shows the progress.
public partial class MainWindowViewModel
{
    /// <summary>True while a backup is being written or a restore unpacked (both menu items wait).</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(BackUpCommand))]
    [NotifyCanExecuteChangedFor(nameof(RestoreBackupCommand))]
    private bool _isBackupRunning;

    /// <summary>
    /// Raised when a restore has been unpacked: the window closes, and the restored songs,
    /// settings and media are used when Churchie opens again (see BackupRestorer).
    /// </summary>
    public event Action? CloseRequested;

    private bool CanBackUp() => !IsBackupRunning;

    [RelayCommand(CanExecute = nameof(CanBackUp))]
    private async Task BackUpAsync()
    {
        if (Dialogs is null) return;
        if (IsRecording)
        {
            await Dialogs.ShowMessageAsync("Back up", "Stop the recording first, so it is complete in the backup.");
            return;
        }

        // Make sure the latest changes are on disk, so the backup has them.
        SaveSettings();
        ScheduleChanged();

        var plan = BackupPlan.Make(_paths, includeRecordings: true, AppVersion);
        if (plan.RecordingCount > 0)
        {
            var withoutRecordings = plan.TotalBytes - plan.RecordingBytes;
            var include = await Dialogs.ConfirmAsync("Include recordings?",
                $"There {(plan.RecordingCount == 1 ? "is 1 recording" : $"are {plan.RecordingCount} recordings")} " +
                $"({BackupPaths.FormatSize(plan.RecordingBytes)}). With them the backup is about " +
                $"{BackupPaths.FormatSize(plan.TotalBytes)}; without them about {BackupPaths.FormatSize(withoutRecordings)}.",
                "Include recordings", "Leave them out");
            if (!include) plan = BackupPlan.Make(_paths, includeRecordings: false, AppVersion);
        }

        var path = await Dialogs.PickSaveFileAsync("Back up Churchie",
            $"Churchie backup {DateTime.Today:yyyy-MM-dd}{BackupPlan.Extension}", "Churchie backup", BackupPlan.Extension);
        if (path is null) return;

        // A backup inside Churchie's own folder would end up inside the next backup, and the next...
        if (BackupPaths.IsInside(path, _paths.Root))
        {
            await Dialogs.ShowMessageAsync("Choose another place",
                "Please save the backup somewhere outside Churchie's own folder, such as Documents, a USB stick or a cloud drive.");
            return;
        }

        IsBackupRunning = true;
        var progress = new Progress<BackupProgress>(p => StatusMessage = $"Backing up… {p.Percent}%   {p.CurrentFile}");
        try
        {
            // On a background thread: copying gigabytes of video takes a while, and the
            // window must stay usable (a service might be running).
            await Task.Run(() => BackupWriter.Write(plan, path, progress));

            var size = BackupPaths.FormatSize(new FileInfo(path).Length);
            StatusMessage = $"Backed up to {Path.GetFileName(path)} ({size})";

            var manifest = plan.Manifest;
            var message = $"Saved {Path.GetFileName(path)} ({size}): {manifest.SongCount} songs, " +
                          $"{manifest.MediaCount} pictures and videos" +
                          (manifest.IncludesRecordings ? $", {manifest.RecordingCount} recordings" : "") +
                          ", your schedules, Bibles and settings.\n\n" +
                          "To move to another computer, copy this file there (with a USB stick or a cloud drive), " +
                          "install Churchie, and choose Restore from a backup in the File menu.";
            if (plan.MissingMedia.Count > 0)
                message += $"\n\n{plan.MissingMedia.Count} picture(s) or video(s) Churchie uses couldn't be found on this " +
                           "computer, so they aren't in the backup: " +
                           string.Join(", ", plan.MissingMedia.Take(5).Select(Path.GetFileName)) +
                           (plan.MissingMedia.Count > 5 ? "…" : ".");
            await Dialogs.ShowMessageAsync("Backup saved", message);
        }
        catch (Exception ex)
        {
            StatusMessage = "The backup wasn't made";
            await Dialogs.ShowMessageAsync("Couldn't make the backup", ex.Message);
        }
        finally
        {
            IsBackupRunning = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanBackUp))]
    private async Task RestoreBackupAsync()
    {
        if (Dialogs is null) return;
        if (IsRecording)
        {
            await Dialogs.ShowMessageAsync("Restore", "Stop the recording first.");
            return;
        }

        var files = await Dialogs.PickFilesAsync("Restore from a backup", "Churchie backups", new[] { "*" + BackupPlan.Extension }, false);
        if (files.Count == 0) return;

        BackupManifest manifest;
        try
        {
            manifest = BackupRestorer.ReadManifest(files[0]);
        }
        catch (InvalidDataException ex)
        {
            await Dialogs.ShowMessageAsync("Can't restore this file", ex.Message);
            return;
        }

        var madeOn = string.IsNullOrEmpty(manifest.ComputerName) ? "" : $" on {manifest.ComputerName}";
        var restore = await Dialogs.ConfirmAsync("Restore this backup?",
            $"Made on {manifest.CreatedAt:d MMMM yyyy} at {manifest.CreatedAt:HH:mm}{madeOn} " +
            $"(Churchie {manifest.ChurchieVersion}): {manifest.SongCount} songs, {manifest.MediaCount} pictures and videos" +
            (manifest.IncludesRecordings ? $", {manifest.RecordingCount} recordings" : "") + ".\n\n" +
            "It replaces the songs, schedules, settings and media list on this computer. What is here now isn't " +
            "deleted: it is kept in a folder named \"Churchie (before restore …)\" beside Churchie's data folder.\n\n" +
            "Churchie closes when the backup has been unpacked. Open it again to finish.",
            "Restore");
        if (!restore) return;

        IsBackupRunning = true;
        var progress = new Progress<BackupProgress>(p => StatusMessage = $"Restoring… {p.Percent}%   {p.CurrentFile}");
        try
        {
            await Task.Run(() => BackupRestorer.Prepare(files[0], _paths, progress));
        }
        catch (Exception ex)
        {
            IsBackupRunning = false;
            StatusMessage = "The backup wasn't restored";
            await Dialogs.ShowMessageAsync("Couldn't restore the backup", ex.Message);
            return;
        }

        await Dialogs.ShowMessageAsync("Backup unpacked",
            "Churchie will close now. Open it again and your songs, schedules, pictures, videos and settings will be there.");
        CloseRequested?.Invoke();
    }

    /// <summary>
    /// After a restore, the first time Churchie opens: says what came back and where the
    /// computer's previous data was kept. Called by the main window once it is on screen.
    /// </summary>
    public async Task ShowRestoreNoteAsync()
    {
        if (Dialogs is null) return;
        var note = BackupRestorer.TakeNote(_paths);
        if (note is null) return;
        StatusMessage = "Backup restored";
        await Dialogs.ShowMessageAsync("Backup restored", note);
    }
}
