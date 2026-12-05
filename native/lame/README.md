# LAME — the MP3 encoder behind "Make smaller"

Churchie's **Make smaller** button turns a recording into an MP3 using
[LAME](https://lame.sourceforge.io), the free MP3 encoder also used by Audacity and many others.

| File | What it is |
|---|---|
| `lame-3.100.tar.gz` | LAME's official 3.100 source, exactly as released (SHA-256 `ddfe36ca…1da1e`) |
| `win-x64/libmp3lame.dll` | Built from that source for 64-bit Windows (MinGW) |
| `osx/libmp3lame.dylib` | Built from that source for Macs — Apple Silicon and Intel in one file, macOS 12 or later |
| `COPYING` | LAME's licence (GNU LGPL version 2) |

Linux uses the system's copy instead (package `libmp3lame0`, which comes with VLC).

The two library files are kept here so that normal builds don't need a C compiler. To build
them again, see `build/build-lame.sh` (Windows: on Linux with MinGW; Mac: on a Mac with
Apple's command line tools, or the "Build MP3 Encoder" launcher).

**Why the source is here:** LAME's licence (LGPL) lets any program use it, as long as people
who receive the library can also get its source and swap in their own build. Churchie loads
it as a separate file (it can be replaced), and the source it was built from is right here.
