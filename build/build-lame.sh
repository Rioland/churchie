#!/usr/bin/env bash
# Builds LAME, the free MP3 encoder that "Make smaller" uses, from the source kept in
# native/lame/lame-3.100.tar.gz, and puts the finished library in native/lame/<platform>/.
#
# The finished libraries are kept in the repository, so normal builds never run this.
# Run it only to rebuild them (for example after updating LAME):
#
#   build/build-lame.sh windows   on Linux, with the MinGW cross-compiler
#                                 (sudo apt install gcc-mingw-w64-x86-64)
#                                 → native/lame/win-x64/libmp3lame.dll
#   build/build-lame.sh mac       on a Mac, with Apple's command line tools (xcode-select --install)
#                                 → native/lame/osx/libmp3lame.dylib (one file for Apple Silicon and Intel)
#
# Linux needs nothing from here: Churchie uses the system's copy (package "libmp3lame0",
# which is installed along with VLC).
#
# Why the source lives in the repository: LAME's licence (LGPL) asks that anyone who gets
# the library can also get its source. Keeping the exact file we built from makes that easy.
set -euo pipefail

TARGET="${1:?usage: build-lame.sh windows|mac}"
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
SOURCE="$ROOT/native/lame/lame-3.100.tar.gz"
EXPECTED_SHA256="ddfe36cab873794038ae2c1210557ad34857a4b6bdc515785d1da9e175b1da1e" # the official 3.100 release
WORK="$(mktemp -d)"
trap 'rm -rf "$WORK"' EXIT

if command -v sha256sum >/dev/null 2>&1; then
  ACTUAL_SHA256="$(sha256sum "$SOURCE" | cut -d' ' -f1)"
else
  ACTUAL_SHA256="$(shasum -a 256 "$SOURCE" | cut -d' ' -f1)"
fi
if [ "$ACTUAL_SHA256" != "$EXPECTED_SHA256" ]; then
  echo "!! $SOURCE is not the official LAME 3.100 source (checksum differs)." >&2
  exit 1
fi

# Builds the library once into $WORK/<name>/out. Extra arguments go to LAME's ./configure.
build() { # <name> <configure arguments...>
  local name="$1"; shift
  mkdir -p "$WORK/$name"
  tar -xzf "$SOURCE" -C "$WORK/$name"
  local src="$WORK/$name/lame-3.100"
  # LAME 3.100's list of exported functions names one that doesn't exist (lame_init_old),
  # which stops the library from linking on macOS and Windows. Everyone who packages
  # LAME (Homebrew, MSYS2...) removes that line; so do we.
  sed -i.bak '/^lame_init_old$/d' "$src/include/libmp3lame.sym"
  (
    cd "$src"
    # --disable-frontend: only the library, not the "lame" command-line program.
    ./configure --quiet --disable-frontend --disable-static --enable-shared \
                --disable-dependency-tracking --prefix="$WORK/$name/out" "$@"
    make -j4 >/dev/null
    make install >/dev/null
  )
}

case "$TARGET" in
  windows)
    OUT="$ROOT/native/lame/win-x64"
    # -static-libgcc: put the few helper functions MinGW needs inside the DLL, so it only
    # depends on parts every Windows has (KERNEL32 and the C runtime msvcrt).
    build win --host=x86_64-w64-mingw32 CFLAGS="-O2" LDFLAGS="-static-libgcc"
    mkdir -p "$OUT"
    cp "$WORK/win/out/bin/libmp3lame-0.dll" "$OUT/libmp3lame.dll"
    x86_64-w64-mingw32-strip "$OUT/libmp3lame.dll"
    echo "Uses these Windows parts:"; x86_64-w64-mingw32-objdump -p "$OUT/libmp3lame.dll" | grep "DLL Name"
    ;;
  mac)
    OUT="$ROOT/native/lame/osx"
    # One build per kind of Mac processor, then glued into one "universal" file.
    # 12.0 matches the oldest macOS Churchie supports (LSMinimumSystemVersion in make-macos-app.sh).
    build arm64  --host=aarch64-apple-darwin CFLAGS="-O2 -arch arm64 -mmacosx-version-min=12.0" LDFLAGS="-arch arm64 -mmacosx-version-min=12.0"
    build x86_64 --host=x86_64-apple-darwin  CFLAGS="-O2 -arch x86_64 -mmacosx-version-min=12.0" LDFLAGS="-arch x86_64 -mmacosx-version-min=12.0"
    mkdir -p "$OUT"
    lipo -create "$WORK/arm64/out/lib/libmp3lame.0.dylib" "$WORK/x86_64/out/lib/libmp3lame.0.dylib" \
         -output "$OUT/libmp3lame.dylib"
    # Churchie loads the file by its full path, so its built-in name just needs to be neutral.
    install_name_tool -id "@rpath/libmp3lame.dylib" "$OUT/libmp3lame.dylib"
    codesign --force --sign - "$OUT/libmp3lame.dylib"
    lipo -info "$OUT/libmp3lame.dylib"
    otool -L "$OUT/libmp3lame.dylib"
    ;;
  *)
    echo "Unknown target: $TARGET (use windows or mac)" >&2
    exit 1
    ;;
esac

echo "Built $OUT"
