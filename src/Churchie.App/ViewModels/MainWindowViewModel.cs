using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO.Compression;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Churchie.App.Playback;
using Churchie.App.Services;
using Churchie.Core.Bible;
using Churchie.Core.Models;
using Churchie.Core.Services;

namespace Churchie.App.ViewModels;

/// <summary>
/// The brain of the main window. It is split over several files ("partial class"):
///   MainWindowViewModel.cs           — startup, preview, live output, schedule
///   MainWindowViewModel.Songs.cs     — the Songs tab
///   MainWindowViewModel.Scripture.cs — the Scripture tab
///   MainWindowViewModel.Media.cs     — the Media tab
///   MainWindowViewModel.Settings.cs  — themes and settings
///   MainWindowViewModel.Recording.cs — the Record tab (sermon recording)
/// </summary>
public partial class MainWindowViewModel : ViewModelBase
{
    private readonly AppPaths _paths;
    private readonly SongLibrary _songs;
    private readonly BibleLibrary _bibles = new();
    private readonly SlideFactory _slideFactory;
    private readonly AppSettings _settings;

    private bool _loading = true;
    private string? _schedulePath;
    private ScheduleItem? _previewItem;
    private ScheduleItem? _liveItem;

    /// <summary>Set by the app after the main window exists.</summary>
    public IDialogService? Dialogs { get; set; }

    public MainWindowViewModel(AppPaths paths)
    {
        _paths = paths;
        _paths.EnsureCreated();
        _settings = SettingsStore.Load(paths.SettingsFile);

        _songs = new SongLibrary(paths.Songs);
        _songs.Load();
        _slideFactory = new SlideFactory(_bibles, id => _songs.Find(id));

        SongThemeEditor = new ThemeEditorViewModel(_settings.SongTheme, PickImageAsync);
        ScriptureThemeEditor = new ThemeEditorViewModel(_settings.ScriptureTheme, PickImageAsync);
        SongThemeEditor.Changed += OnThemeEdited;
        ScriptureThemeEditor.Changed += OnThemeEdited;

        LoadSettingsIntoUi();
        StartVideoSound();
        RefreshSongList();
        foreach (var file in _settings.MediaFiles.Where(File.Exists))
            MediaItems.Add(new MediaItemViewModel(file, MediaFiles.DisplayName(file, _settings.MediaNames)));
        RestoreAutosavedSchedule();

        _loading = false;
        UpdateOutput();
        _ = LoadBiblesAsync();
        RefreshRecordings();
        _ = LoadMicrophonesAsync();
    }

    public string WindowTitle =>
        _schedulePath is null ? $"Churchie — {ScheduleName}" : $"Churchie — {ScheduleName} ({Path.GetFileName(_schedulePath)})";

    [ObservableProperty] private string _statusMessage = "Welcome to Churchie";

    // ------------------------------------------------------------------
    // Preview: what the operator is looking at before sending it live
    // ------------------------------------------------------------------

    public ObservableCollection<SlideItemViewModel> PreviewSlides { get; } = new();

    [ObservableProperty] private SlideItemViewModel? _selectedPreviewSlide;
    [ObservableProperty] private string _previewTitle = "Nothing selected";

    private void ShowInPreview(ScheduleItem item)
    {
        _previewItem = item;
        PreviewTitle = item.Title;
        FillSlides(PreviewSlides, item);
        SelectedPreviewSlide = PreviewSlides.FirstOrDefault();
    }

    // Next / Previous under the preview walk through every slide of every schedule item,
    // so the operator can line up what's coming one press at a time. The Live panel is
    // not touched until they press Go Live.

    [RelayCommand]
    private void PreviewNext() => StepPreview(+1, wholeItem: false);

    [RelayCommand]
    private void PreviewPrevious() => StepPreview(-1, wholeItem: false);

    [RelayCommand]
    private void PreviewNextItem() => StepPreview(+1, wholeItem: true);

    [RelayCommand]
    private void PreviewPreviousItem() => StepPreview(-1, wholeItem: true);

    private void StepPreview(int step, bool wholeItem)
    {
        var itemIndex = PreviewScheduleIndex();
        var slideIndex = SelectedPreviewSlide is null ? 0 : Math.Max(0, PreviewSlides.IndexOf(SelectedPreviewSlide));

        // Something from the library that isn't in the schedule: step through its own slides only.
        if (_previewItem is not null && itemIndex < 0 && !wholeItem)
        {
            var own = ScheduleStepper.Step(new[] { PreviewSlides.Count }, new SchedulePosition(0, slideIndex), step);
            if (own is { } ownPosition) SelectedPreviewSlide = PreviewSlides[ownPosition.Slide];
            return;
        }

        // How many slides each schedule item has (the previewed one is already built).
        var counts = ScheduleEntries
            .Select(e => ReferenceEquals(e.Item, _previewItem) ? PreviewSlides.Count : _slideFactory.Build(e.Item, _settings).Count)
            .ToList();

        var target = wholeItem
            ? ScheduleStepper.StepItem(counts, itemIndex, step)
            : ScheduleStepper.Step(counts, new SchedulePosition(itemIndex, slideIndex), step);
        if (target is not { } position) return; // already at the start or end of the schedule

        if (position.Item != itemIndex)
        {
            var entry = ScheduleEntries[position.Item];
            if (SelectedScheduleEntry == entry) ShowInPreview(entry.Item);
            else SelectedScheduleEntry = entry; // this shows it in the preview
        }

        if (position.Slide < PreviewSlides.Count)
            SelectedPreviewSlide = PreviewSlides[position.Slide];
    }

    /// <summary>Where the previewed item sits in the schedule, or -1 if it isn't in it.</summary>
    private int PreviewScheduleIndex()
    {
        if (_previewItem is null) return -1;
        if (SelectedScheduleEntry is { } selected && ReferenceEquals(selected.Item, _previewItem))
            return ScheduleEntries.IndexOf(selected);
        for (var i = 0; i < ScheduleEntries.Count; i++)
        {
            if (ReferenceEquals(ScheduleEntries[i].Item, _previewItem)) return i;
        }
        return -1;
    }

    private void FillSlides(ObservableCollection<SlideItemViewModel> target, ScheduleItem item)
    {
        target.Clear();
        var look = SlideFactory.ThemeFor(item.Kind, _settings).Clone();
        var number = 0;
        foreach (var slide in _slideFactory.Build(item, _settings))
            target.Add(new SlideItemViewModel(slide, ++number, look));
    }

    // ------------------------------------------------------------------
    // Live: what the congregation sees
    // ------------------------------------------------------------------

    public ObservableCollection<SlideItemViewModel> LiveSlides { get; } = new();

    [ObservableProperty] private SlideItemViewModel? _selectedLiveSlide;
    [ObservableProperty] private string _liveTitle = "Nothing live";
    [ObservableProperty] private bool _isBlack;
    [ObservableProperty] private bool _isCleared;
    [ObservableProperty] private bool _isLogo;

    /// <summary>
    /// What's on the projector right now (after Black/Clear/Logo are applied).
    /// The live screens fade from one frame to the next when this changes.
    /// </summary>
    [ObservableProperty] private LiveFrame _outputFrame = LiveFrame.Black();

    partial void OnSelectedLiveSlideChanged(SlideItemViewModel? value) => UpdateOutput();
    partial void OnIsBlackChanged(bool value) => UpdateOutput();
    partial void OnIsClearedChanged(bool value) => UpdateOutput();
    partial void OnIsLogoChanged(bool value) => UpdateOutput();

    private void UpdateOutput()
    {
        if (_loading) return;
        OutputFrame = CurrentFrame();
    }

    private LiveFrame CurrentFrame()
    {
        if (IsBlack || _liveItem is null && !IsLogo)
            return LiveFrame.Black();

        if (IsLogo)
        {
            // A video logo loops silently, like a moving picture.
            var logo = string.IsNullOrEmpty(_settings.LogoPath)
                ? null
                : SlideBuilder.FromMedia(_settings.LogoPath, ImageFit.Fit, loopVideo: true, muteVideo: true);
            return new LiveFrame(logo, SlideTheme.Black());
        }

        var current = SelectedLiveSlide?.Slide;
        // "Clear" hides words. Picture and video slides have none, so they stay as they are.
        if (current is not null && IsCleared && current.MediaPath is null)
            current = current with { Text = "", Footer = null };

        return new LiveFrame(current, SlideFactory.ThemeFor(_liveItem!.Kind, _settings).Clone());
    }

    /// <summary>Sends an item to the projector, starting at a given slide.</summary>
    public void SendLive(ScheduleItem item, int startIndex)
    {
        _liveItem = item;
        LiveTitle = item.Title;
        _loading = true; // avoid redrawing the output four times
        IsBlack = false;
        IsCleared = false;
        IsLogo = false;
        FillSlides(LiveSlides, item);
        if (LiveSlides.Count == 0)
        {
            SelectedLiveSlide = null;
        }
        else
        {
            var index = Math.Clamp(startIndex, 0, LiveSlides.Count - 1);
            StartVideoWherePreviewIs(index);
            SelectedLiveSlide = LiveSlides[index];
        }
        _loading = false;
        UpdateOutput();
    }

    /// <summary>
    /// If the slide at <paramref name="index"/> is the video the Preview shows part-way through
    /// (the operator dragged the position bar under the Preview, or played it and paused), it
    /// goes live from that point instead of from the beginning. The rule is in Core's
    /// <see cref="VideoStartPoint"/>; this only asks the Preview's player where it is.
    /// </summary>
    private void StartVideoWherePreviewIs(int index)
    {
        var preview = VideoLibrary.Current(VideoLibrary.PreviewChannel);
        if (preview is null) return;

        var entry = LiveSlides[index];
        var slide = VideoStartPoint.Apply(entry.Slide, preview.FilePath, preview.Time, preview.HasEnded);
        if (slide == entry.Slide) return;

        LiveSlides[index] = new SlideItemViewModel(slide, entry.Number, entry.Appearance);
        if (slide.StartAt > TimeSpan.Zero)
            StatusMessage = $"\"{slide.Label}\" goes live from {MediaTime.Format(slide.StartAt)}, where the Preview was";
    }

    /// <summary>Called when a preview thumbnail is double-clicked.</summary>
    public void GoLiveAt(SlideItemViewModel slide)
    {
        if (_previewItem is null) return;
        SendLive(_previewItem, PreviewSlides.IndexOf(slide));
    }

    [RelayCommand]
    private void GoLive()
    {
        if (_previewItem is null) return;
        var index = SelectedPreviewSlide is null ? 0 : PreviewSlides.IndexOf(SelectedPreviewSlide);
        SendLive(_previewItem, index);
    }

    [RelayCommand]
    private void NextSlide() => MoveLive(+1);

    [RelayCommand]
    private void PreviousSlide() => MoveLive(-1);

    private void MoveLive(int step)
    {
        if (LiveSlides.Count == 0) return;
        var index = SelectedLiveSlide is null ? -1 : LiveSlides.IndexOf(SelectedLiveSlide);
        SelectedLiveSlide = LiveSlides[Math.Clamp(index + step, 0, LiveSlides.Count - 1)];
    }

    [RelayCommand]
    private void ClearLive()
    {
        _liveItem = null;
        LiveTitle = "Nothing live";
        LiveSlides.Clear();
        SelectedLiveSlide = null;
        UpdateOutput();
    }

    // ------------------------------------------------------------------
    // Schedule (service order)
    // ------------------------------------------------------------------

    public ObservableCollection<ScheduleEntryViewModel> ScheduleEntries { get; } = new();

    [ObservableProperty] private ScheduleEntryViewModel? _selectedScheduleEntry;
    [ObservableProperty] private string _scheduleName = "Sunday Service";

    partial void OnSelectedScheduleEntryChanged(ScheduleEntryViewModel? value)
    {
        if (value is not null) ShowInPreview(value.Item);
    }

    partial void OnScheduleNameChanged(string value)
    {
        if (!_loading) ScheduleChanged();
    }

    /// <param name="index">Where to put it (e.g. where it was dropped). Null or out of range = at the end.</param>
    private void AddToSchedule(ScheduleItem item, int? index = null)
    {
        var entry = new ScheduleEntryViewModel(item);
        RefreshScheduleRow(entry);
        if (index is { } at && at >= 0 && at < ScheduleEntries.Count) ScheduleEntries.Insert(at, entry);
        else ScheduleEntries.Add(entry);
        SelectedScheduleEntry = entry;
        ScheduleChanged();
        StatusMessage = $"Added \"{item.Title}\" to the schedule";
    }

    /// <summary>Called after any change: autosaves so nothing is lost if the power goes off.</summary>
    private void ScheduleChanged()
    {
        try { ScheduleStore.Save(_paths.AutosaveSchedule, CurrentSchedule()); }
        catch (Exception ex) { StatusMessage = "Autosave failed: " + ex.Message; }
        OnPropertyChanged(nameof(WindowTitle));
    }

    private Schedule CurrentSchedule() => new()
    {
        Name = ScheduleName,
        Items = ScheduleEntries.Select(e => e.Item).ToList(),
    };

    private void LoadSchedule(Schedule schedule, string? path)
    {
        var wasLoading = _loading;
        _loading = true;
        ScheduleEntries.Clear();
        foreach (var item in schedule.Items) ScheduleEntries.Add(new ScheduleEntryViewModel(item));
        RefreshScheduleRows();
        ScheduleName = schedule.Name;
        _schedulePath = path;
        _loading = wasLoading;
        OnPropertyChanged(nameof(WindowTitle));
    }

    private void RestoreAutosavedSchedule()
    {
        try
        {
            if (File.Exists(_paths.AutosaveSchedule))
                LoadSchedule(ScheduleStore.Load(_paths.AutosaveSchedule), null);
        }
        catch
        {
            // A damaged autosave is not worth bothering anyone about.
        }
    }

    /// <summary>
    /// Updates the small picture and the line of words on every schedule row, e.g. after a
    /// song was edited, the Bibles finished loading or a setting changed.
    /// </summary>
    private void RefreshScheduleRows()
    {
        foreach (var entry in ScheduleEntries) RefreshScheduleRow(entry);
    }

    /// <summary>Works out what one schedule row shows: the item's first slide and its first line of words.</summary>
    private void RefreshScheduleRow(ScheduleEntryViewModel entry)
    {
        var item = entry.Item;

        // The Bibles load a moment after start-up. Until then a Bible passage shows only its
        // theme, rather than "No Bible is loaded" for a second.
        var slides = item.Kind == ScheduleItemKind.Scripture && _bibles.Bibles.Count == 0
            ? Array.Empty<Slide>()
            : _slideFactory.Build(item, _settings);

        entry.ShowSummary(
            ScheduleSummary.FirstSlide(slides),
            ScheduleSummary.FirstLine(slides),
            SlideFactory.ThemeFor(item.Kind, _settings).Clone());
    }

    /// <summary>Double-clicking a schedule item sends it live.</summary>
    public void GoLiveWith(ScheduleEntryViewModel entry) => SendLive(entry.Item, 0);

    [RelayCommand]
    private void MoveUp()
    {
        if (SelectedScheduleEntry is not { } entry) return;
        var i = ScheduleEntries.IndexOf(entry);
        if (i <= 0) return;
        ScheduleEntries.Move(i, i - 1);
        SelectedScheduleEntry = entry;
        ScheduleChanged();
    }

    [RelayCommand]
    private void MoveDown()
    {
        if (SelectedScheduleEntry is not { } entry) return;
        var i = ScheduleEntries.IndexOf(entry);
        if (i < 0 || i >= ScheduleEntries.Count - 1) return;
        ScheduleEntries.Move(i, i + 1);
        SelectedScheduleEntry = entry;
        ScheduleChanged();
    }

    [RelayCommand]
    private void RemoveFromSchedule()
    {
        if (SelectedScheduleEntry is not { } entry) return;
        var i = ScheduleEntries.IndexOf(entry);
        ScheduleEntries.Remove(entry);
        SelectedScheduleEntry = ScheduleEntries.Count == 0 ? null : ScheduleEntries[Math.Min(i, ScheduleEntries.Count - 1)];
        ScheduleChanged();
    }

    [RelayCommand]
    private async Task AddTextItemAsync()
    {
        if (Dialogs is null) return;
        var result = await Dialogs.EditSongAsync(new SongEditorResult("Announcement", "", "", "", ""), "New text slides", showSongFields: false);
        if (result is null) return;
        AddToSchedule(ScheduleItem.ForText(result.Title, result.Lyrics));
    }

    [RelayCommand]
    private async Task EditScheduleEntryAsync()
    {
        if (SelectedScheduleEntry is not { } entry || Dialogs is null) return;
        var item = entry.Item;

        if (item.Kind == ScheduleItemKind.Song && item.Song is not null)
        {
            var song = _songs.Find(item.Song.Id) ?? item.Song.Clone();
            var edited = await EditSongInDialogAsync(song, "Edit song");
            if (edited is null) return;
            item.Song = edited.Clone();
            item.Title = edited.Title;
        }
        else if (item.Kind == ScheduleItemKind.Text)
        {
            var result = await Dialogs.EditSongAsync(new SongEditorResult(item.Title, "", "", "", item.Text ?? ""), "Edit text slides", showSongFields: false);
            if (result is null) return;
            item.Title = result.Title;
            item.Text = result.Lyrics;
        }
        else
        {
            // Scripture, pictures and videos: their words or picture come from elsewhere,
            // but the name shown in the schedule can be changed.
            var typed = await Dialogs.AskTextAsync("Rename", "New name for this schedule item:", item.Title);
            if (typed is null || Naming.Clean(typed) is not { } name) return;
            item.Title = name;
            entry.Refresh();
            ScheduleChanged();
            if (ReferenceEquals(_previewItem, item))
            {
                PreviewTitle = name;
                RebuildPreviewSlides(); // so the thumbnail caption shows the new name too
            }
            // The Live slides are left as they are: rebuilding them would restart a playing
            // video. Their caption catches up the next time the item goes live.
            if (ReferenceEquals(_liveItem, item)) LiveTitle = name;
            StatusMessage = $"Renamed to \"{name}\"";
            return;
        }

        entry.Refresh();
        ScheduleChanged();
        RebuildSlides();
    }

    [RelayCommand]
    private async Task NewScheduleAsync()
    {
        if (ScheduleEntries.Count > 0 && Dialogs is not null &&
            !await Dialogs.ConfirmAsync("New schedule", "Start a new, empty schedule? Unsaved changes to the current one will be lost.", "Start new"))
            return;

        LoadSchedule(new Schedule { Name = $"Service {DateTime.Today:d MMM yyyy}" }, null);
        ScheduleChanged();
    }

    [RelayCommand]
    private async Task OpenScheduleAsync()
    {
        if (Dialogs is null) return;
        var files = await Dialogs.PickFilesAsync("Open schedule", "Churchie schedules", new[] { "*" + ScheduleStore.Extension }, false,
            _paths.Schedules);
        if (files.Count == 0) return;

        try
        {
            LoadSchedule(ScheduleStore.Load(files[0]), files[0]);
            ScheduleChanged();
            StatusMessage = $"Opened {Path.GetFileName(files[0])}";
        }
        catch (Exception ex)
        {
            await Dialogs.ShowMessageAsync("Couldn't open schedule", ex.Message);
        }
    }

    [RelayCommand]
    private async Task SaveScheduleAsync()
    {
        if (_schedulePath is null)
        {
            await SaveScheduleAsAsync();
            return;
        }
        ScheduleStore.Save(_schedulePath, CurrentSchedule());
        StatusMessage = $"Saved {Path.GetFileName(_schedulePath)}";
    }

    [RelayCommand]
    private async Task SaveScheduleAsAsync()
    {
        if (Dialogs is null) return;
        // Churchie's own Schedules folder is suggested, so saved schedules are part of a backup
        // (File → Back up to a file…) without anyone having to think about it.
        var path = await Dialogs.PickSaveFileAsync("Save schedule", SafeFileName(ScheduleName) + ScheduleStore.Extension,
            "Churchie schedule", ScheduleStore.Extension, _paths.Schedules);
        if (path is null) return;

        try
        {
            ScheduleStore.Save(path, CurrentSchedule());
            _schedulePath = path;
            OnPropertyChanged(nameof(WindowTitle));
            StatusMessage = $"Saved {Path.GetFileName(path)}";
        }
        catch (Exception ex)
        {
            await Dialogs.ShowMessageAsync("Couldn't save schedule", ex.Message);
        }
    }

    // ------------------------------------------------------------------
    // Helpers shared by all tabs
    // ------------------------------------------------------------------

    /// <summary>Re-creates preview and live slides, and the schedule's small pictures (e.g. after a song edit or a settings change).</summary>
    private void RebuildSlides()
    {
        RefreshScheduleRows();
        RebuildPreviewSlides();

        if (_liveItem is not null)
        {
            var i = SelectedLiveSlide is null ? 0 : LiveSlides.IndexOf(SelectedLiveSlide);
            var wasLoading = _loading;
            _loading = true;
            FillSlides(LiveSlides, _liveItem);
            SelectedLiveSlide = LiveSlides.Count == 0 ? null : LiveSlides[Math.Clamp(i, 0, LiveSlides.Count - 1)];
            _loading = wasLoading;
        }

        UpdateOutput();
    }

    /// <summary>Re-creates only the preview slides, keeping the same slide selected.</summary>
    private void RebuildPreviewSlides()
    {
        if (_previewItem is null) return;
        var i = SelectedPreviewSlide is null ? 0 : PreviewSlides.IndexOf(SelectedPreviewSlide);
        FillSlides(PreviewSlides, _previewItem);
        SelectedPreviewSlide = PreviewSlides.Count == 0 ? null : PreviewSlides[Math.Clamp(i, 0, PreviewSlides.Count - 1)];
    }

    /// <param name="select">Abbreviation to select afterwards (e.g. a Bible that was just imported).</param>
    private async Task LoadBiblesAsync(string? select = null)
    {
        StatusMessage = "Loading Bibles…";
        try
        {
            var folder = _paths.Bibles;
            var (found, errors) = await Task.Run(() =>
            {
                var problems = new System.Collections.Concurrent.ConcurrentBag<string>();

                // 1. The Bibles built into the app (embedded resources named Churchie.Bibles.*.json.gz),
                //    read in parallel because each one takes a moment to unpack.
                var assembly = typeof(MainWindowViewModel).Assembly;
                var builtIn = assembly.GetManifestResourceNames()
                    .Where(n => n.StartsWith("Churchie.Bibles.", StringComparison.Ordinal) && n.EndsWith(".json.gz", StringComparison.Ordinal))
                    .AsParallel()
                    .Select(resourceName =>
                    {
                        try
                        {
                            using var resource = assembly.GetManifestResourceStream(resourceName)!;
                            using var unzipped = new GZipStream(resource, CompressionMode.Decompress);
                            return BibleLoader.LoadJson(unzipped);
                        }
                        catch (Exception ex)
                        {
                            problems.Add($"{resourceName}: {ex.Message}");
                            return null;
                        }
                    })
                    .Where(b => b is not null)
                    .Select(b => b!)
                    .ToList();

                // 2. Bibles the user added to the Bibles folder (these win if the abbreviation is the same).
                var fromFolder = new BibleLibrary();
                fromFolder.LoadFolder(folder);
                foreach (var problem in fromFolder.LoadErrors) problems.Add(problem);

                return (builtIn.Concat(fromFolder.Bibles).ToList(), problems.ToList());
            });

            foreach (var bible in found) _bibles.Add(bible);

            // Remember the choice before the list is refilled (refilling clears the selection).
            var keep = select ?? SelectedBible?.Abbreviation ?? _settings.DefaultBible;

            _loading = true;
            Bibles.Clear();
            foreach (var bible in _bibles.InDisplayOrder()) Bibles.Add(bible);
            SelectedBible = _bibles.Find(keep) ?? _bibles.Find(_settings.DefaultBible) ?? Bibles.FirstOrDefault();
            _loading = false;
            OnPropertyChanged(nameof(SelectedBibleCopyright));

            StatusMessage = errors.Count == 0
                ? $"Ready — {_songs.Songs.Count} songs, {Bibles.Count} Bible{(Bibles.Count == 1 ? "" : "s")}"
                : "Some Bible files could not be loaded: " + string.Join("; ", errors);

            // Scripture items may have been waiting for the Bible to load.
            RebuildSlides();
        }
        catch (Exception ex)
        {
            _loading = false;
            StatusMessage = "Couldn't load Bibles: " + ex.Message;
        }
    }

    /// <summary>Asks for a background for the theme editors: a picture, an animated GIF or a video.</summary>
    private async Task<string?> PickImageAsync()
    {
        if (Dialogs is null) return null;
        var files = await Dialogs.PickFilesAsync("Choose a background picture or video", "Pictures and videos", MediaFiles.AllPatterns, false);
        return files.Count > 0 ? files[0] : null;
    }

    private static string SafeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var clean = new string(name.Select(c => invalid.Contains(c) ? '-' : c).ToArray()).Trim();
        return clean.Length == 0 ? "schedule" : clean;
    }

    /// <summary>Opens a folder in Explorer / Finder / the Linux file manager.</summary>
    private static void OpenFolder(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            var program = OperatingSystem.IsWindows() ? "explorer.exe" : OperatingSystem.IsMacOS() ? "open" : "xdg-open";
            var start = new ProcessStartInfo(program) { UseShellExecute = false };
            start.ArgumentList.Add(path);
            Process.Start(start);
        }
        catch
        {
            // No file manager available (e.g. in a container) — nothing else to do.
        }
    }

    [RelayCommand]
    private void OpenDataFolder() => OpenFolder(_paths.Root);

    [RelayCommand]
    private async Task ShowShortcutsAsync()
    {
        if (Dialogs is null) return;
        await Dialogs.ShowMessageAsync("Keyboard shortcuts",
            "Page Down / Page Up — next / previous slide (works with presentation clickers)\n" +
            "→ / ← or Space — next / previous slide (when the Live panel is focused)\n" +
            "→ / ← or Space — step through the schedule in the preview (when the Preview panel is focused)\n" +
            "Enter — send the previewed slide live (when the Preview panel is focused)\n" +
            "F2 — rename the selected schedule item, picture/video or recording\n" +
            "B — black screen\n" +
            "C — clear text (keep background)\n" +
            "L — show logo\n" +
            "M — mute / unmute the video's sound\n" +
            "Ctrl+Enter — send the preview live\n" +
            "Double-click a schedule item, preview slide, Bible verse, picture or video — show it live\n\n" +
            "Drag and drop with the mouse:\n" +
            "• Drag schedule items up or down to change the order\n" +
            "• Drag songs, pictures, videos or a Bible passage into the schedule, the Preview or the Live panel\n" +
            "• Drag a preview slide onto the Live panel to send it live\n" +
            "• Drag files from your computer onto the schedule, the Media tab or the Songs list");
    }

    /// <summary>This Churchie's version, e.g. "0.9.1". It comes from Directory.Build.props, so it is always up to date.</summary>
    public static string AppVersion
    {
        get
        {
            var version = typeof(MainWindowViewModel).Assembly.GetName().Version ?? new Version(0, 0, 0);
            return $"{version.Major}.{version.Minor}.{version.Build}";
        }
    }

    [RelayCommand]
    private async Task ShowAboutAsync()
    {
        if (Dialogs is null) return;
        await Dialogs.ShowMessageAsync("About Churchie",
            $"Churchie {AppVersion} — worship lyrics, scripture, pictures and videos.\n\n" +
            "Built with C# and Avalonia; runs on Windows, macOS and Linux.\n" +
            $"Your songs and settings are stored in:\n{_paths.Root}");
    }
}
