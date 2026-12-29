using Churchie.Core.Models;

namespace Churchie.Core.Services;

/// <summary>One monitor, as the computer reports it.</summary>
/// <param name="Name">
/// The computer's name for it, e.g. "DELL P2419H", or "\\.\DISPLAY2" on some Windows PCs. Can be empty.
/// </param>
/// <param name="X">Left edge, in pixels, on the computer's desktop (a screen to the left of the main one has a negative X).</param>
/// <param name="IsMain">The computer's main screen: the one with the taskbar or menu bar, normally the laptop's own.</param>
public sealed record ScreenInfo(string Name, int X, int Y, int Width, int Height, bool IsMain);

/// <summary>
/// Chooses the screen the projector window opens on.
///
/// Computers list their screens in no fixed order: it can change with the port the projector
/// is plugged into, or with when it was plugged in. So remembering "the second screen in the
/// list" (as Churchie did up to version 0.8.0) could put the projector picture on the
/// laptop's own screen. Instead:
///  - Automatic, the usual choice: the first screen that isn't the main one. In a church that
///    is the projector (or the TV, or the video mixer).
///  - A screen the user picked is remembered by its name and position (see <see cref="SavedScreen"/>)
///    and found again by them, wherever it comes in the list.
/// </summary>
public static class ProjectorScreens
{
    /// <summary>The first entry in the Projector screen list.</summary>
    public const string AutomaticLabel = "Automatic: the screen that isn't the main one";

    /// <summary>
    /// Which of <paramref name="screens"/> the projector window goes on (its place in the list),
    /// or -1 when there are no screens at all.
    /// </summary>
    /// <param name="saved">The screen the user picked, or null for automatic.</param>
    public static int Choose(IReadOnlyList<ScreenInfo> screens, SavedScreen? saved)
    {
        if (screens.Count == 0) return -1;
        var found = Find(screens, saved);
        return found >= 0 ? found : Automatic(screens);
    }

    /// <summary>
    /// Where the saved screen is in the list, or -1 if it isn't connected (or nothing was saved).
    /// First the same screen in the same place; then the same screen moved elsewhere on the desktop.
    /// A screen without a name can only be recognised by its place.
    /// </summary>
    public static int Find(IReadOnlyList<ScreenInfo> screens, SavedScreen? saved)
    {
        if (saved is null) return -1;

        var samePlace = IndexWhere(screens, s => s.Name == saved.Name && s.X == saved.X && s.Y == saved.Y);
        if (samePlace >= 0 || saved.Name.Length == 0) return samePlace;
        return IndexWhere(screens, s => s.Name == saved.Name);
    }

    /// <summary>The automatic choice: the first screen that isn't the main one, or the only screen there is.</summary>
    public static int Automatic(IReadOnlyList<ScreenInfo> screens)
    {
        if (screens.Count == 0) return -1;
        if (screens.Count == 1) return 0;

        var mains = screens.Count(s => s.IsMain);
        // Some computers don't say which screen is the main one; most list their own screen first.
        if (mains == 0) return 1;
        return IndexWhere(screens, s => !s.IsMain) is var other and >= 0 ? other : 0;
    }

    /// <summary>The first entry in the Minister screen list (Timer tab).</summary>
    public const string MinisterAutomaticLabel = "Automatic: a third screen, or a window you can move";

    /// <summary>
    /// Which screen the minister's timer window goes on: the one the user picked, if it's connected
    /// (and isn't the projector's), otherwise a screen that is neither the main one nor the
    /// projector's. -1 means there is no such screen: the timer then opens in a window that can be
    /// moved to wherever the minister can see it.
    /// </summary>
    /// <param name="projector">Where the projector window is (or would be), from <see cref="Choose"/>.</param>
    public static int ChooseForMinister(IReadOnlyList<ScreenInfo> screens, SavedScreen? saved, int projector)
    {
        var picked = Find(screens, saved);
        if (picked >= 0 && picked != projector) return picked;
        for (var i = 0; i < screens.Count; i++)
            if (!screens[i].IsMain && i != projector) return i;
        return -1;
    }

    /// <summary>What to save when the user picks <paramref name="screen"/>.</summary>
    public static SavedScreen Remember(ScreenInfo screen) => new() { Name = screen.Name, X = screen.X, Y = screen.Y };

    /// <summary>
    /// The screen's line in the Projector screen list, e.g. "Screen 2: DELL P2419H, 1920×1080" or
    /// "Screen 1: 1366×768 (main)". Windows' internal names ("\\.\DISPLAY2") are left out: they mean nothing to people.
    /// </summary>
    /// <param name="number">Its place in the list, counting from 1.</param>
    public static string Label(ScreenInfo screen, int number)
    {
        var friendly = screen.Name.Length > 0 && !screen.Name.StartsWith(@"\\", StringComparison.Ordinal)
            ? screen.Name + ", "
            : "";
        return $"Screen {number}: {friendly}{screen.Width}×{screen.Height}{(screen.IsMain ? " (main)" : "")}";
    }

    private static int IndexWhere(IReadOnlyList<ScreenInfo> screens, Func<ScreenInfo, bool> test)
    {
        for (var i = 0; i < screens.Count; i++)
            if (test(screens[i])) return i;
        return -1;
    }
}
