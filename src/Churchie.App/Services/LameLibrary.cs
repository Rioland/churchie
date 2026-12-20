using System.Reflection;
using System.Runtime.InteropServices;

namespace Churchie.App.Services;

/// <summary>
/// Finds LAME, the free MP3 library, for <see cref="LameMp3Encoder"/> (making MP3s) and
/// <see cref="LameMp3Decoder"/> (reading them back to draw their waveform).
///
/// LAME is written in C, so it isn't part of the .NET program; it is a separate library file:
///   Windows: libmp3lame.dll next to Churchie.exe
///   macOS:   libmp3lame.dylib inside Churchie.app
///   Linux:   the system's copy (package "libmp3lame0", which comes with VLC)
/// The Windows and Mac files are built from LAME's source by build/build-lame.sh.
/// </summary>
internal static class LameLibrary
{
    /// <summary>The name the DllImport lines use. <see cref="Resolve"/> turns it into the real file for each system.</summary>
    public const string Name = "mp3lame";

    private static readonly object Gate = new();
    private static bool _registered;

    /// <summary>What to tell the operator when the library can't be found.</summary>
    public static string MissingMessage => OperatingSystem.IsLinux()
        ? "The MP3 maker isn't installed. Open a Terminal and type: sudo apt install libmp3lame0"
        : "The MP3 maker (libmp3lame) is missing from this copy of Churchie. Please download and install Churchie again.";

    /// <summary>
    /// Tells .NET how to find the library. Called by the encoder and the decoder before their
    /// first call into LAME; only the first call does anything.
    /// </summary>
    public static void Register()
    {
        lock (Gate)
        {
            if (_registered) return;
            _registered = true;
            try
            {
                NativeLibrary.SetDllImportResolver(typeof(LameLibrary).Assembly, Resolve);
            }
            catch (InvalidOperationException)
            {
                // Another part of the program already set one for this assembly; .NET's normal search is used.
            }
        }
    }

    /// <summary>Finds the LAME library file: the copy that ships with Churchie first, then the system's.</summary>
    private static IntPtr Resolve(string name, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (name != Name) return IntPtr.Zero; // not ours: let .NET look as usual

        var here = AppContext.BaseDirectory;
        string[] candidates;
        if (OperatingSystem.IsWindows())
            candidates = new[] { Path.Combine(here, "libmp3lame.dll"), "libmp3lame.dll" };
        else if (OperatingSystem.IsMacOS())
            candidates = new[] { Path.Combine(here, "libmp3lame.dylib"), "/opt/homebrew/lib/libmp3lame.dylib", "/usr/local/lib/libmp3lame.dylib" };
        else
            candidates = new[] { "libmp3lame.so.0", "libmp3lame.so" };

        foreach (var candidate in candidates)
            if (NativeLibrary.TryLoad(candidate, out var handle))
                return handle;
        return IntPtr.Zero; // .NET then throws DllNotFoundException, which the encoder and decoder explain
    }
}
