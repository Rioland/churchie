# Churchie downloads

This branch holds only the installers. The download buttons on https://churchie.netlify.app
link to `/get/<file name>`, and the redirect rule in `netlify.toml` (on `main`) sends that here.

Current files:

- Windows (`Churchie-Setup-win-x64.exe`, `Churchie-win-x64.zip`) and Linux (`Churchie-linux-x64.tar.gz`):
  version 0.8.0, built from commit 53df6be on `main`.
- Mac (`Churchie-osx-*.pkg`, `Churchie-osx-*.zip`): still version 0.7.0, built from commit 0774afc.
  The Mac files have to be built on a Mac; replace them when 0.8.0 for Mac is ready.

Check a file with `SHA256SUMS.txt`.

For a new version, replace these files with everything from `dist/` (see README → Website on `main`).
