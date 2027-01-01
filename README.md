# Churchie downloads

This branch holds only the installers. The download buttons on https://churchie.online
link to `/get/<file name>`, and the redirect rule in `netlify.toml` (on `main`) sends that here.

Current files: version 0.9.1 for Windows and Linux (built on 2027-01-01 from commit 5d309f1 on `main`); version 0.9.0 for Mac, with 0.9.1 to follow.

- Windows: `Churchie-Setup-win-x64.exe` (installer), `Churchie-win-x64.zip` (portable)
- Mac: `Churchie-osx-arm64.pkg` / `.zip` (Apple Silicon), `Churchie-osx-x64.pkg` / `.zip` (Intel)
- Linux: `Churchie-linux-x64.tar.gz`

Check a file with `SHA256SUMS.txt`.

For a new version, replace these files with everything from `dist/` (see README → Website on `main`).
