namespace Churchie.App.Services;

/// <summary>What the song editor window returns when the user presses Save.</summary>
public sealed record SongEditorResult(string Title, string Author, string Copyright, string Ccli, string Lyrics);

/// <summary>
/// Everything a view model needs from windows and pop-ups. View models talk to this
/// interface instead of to windows directly, which keeps them easy to test.
/// </summary>
public interface IDialogService
{
    /// <param name="startFolder">The folder the picker opens in, or null for the computer's usual choice.</param>
    Task<IReadOnlyList<string>> PickFilesAsync(string title, string filterName, IReadOnlyList<string> patterns, bool allowMultiple,
        string? startFolder = null);

    /// <param name="startFolder">The folder the picker opens in, or null for the computer's usual choice.</param>
    Task<string?> PickSaveFileAsync(string title, string suggestedName, string filterName, string extension,
        string? startFolder = null);

    /// <param name="showSongFields">False for plain text slides (hides author, copyright...).</param>
    Task<SongEditorResult?> EditSongAsync(SongEditorResult initial, string windowTitle, bool showSongFields);

    /// <summary>Asks a question with two buttons. True for <paramref name="yes"/>, false for <paramref name="no"/> or closing it.</summary>
    Task<bool> ConfirmAsync(string title, string message, string yes = "Yes", string no = "Cancel");

    Task ShowMessageAsync(string title, string message);

    /// <summary>Asks for a line of text (e.g. a new name). Returns null if the user cancels.</summary>
    Task<string?> AskTextAsync(string title, string message, string initialText, string okText = "Rename");
}
