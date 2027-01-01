<p align="center">
  <img src="src/Churchie.App/Assets/churchie.png" width="96" alt="Churchie icon" />
</p>

# Churchie

**Website: [churchie.online](https://churchie.online)** · [Download](https://churchie.online/download.html) · [How to use](https://churchie.online/docs.html)

Worship presentation software in the spirit of EasyWorship — song lyrics, scripture, pictures and videos on the projector — written in **C#** with **Avalonia**, so the same app runs on **Windows, macOS and Linux**.

## What it does (version 0.9.1)

| Area | Features |
| --- | --- |
| **Layout** | Schedule (service order) · Preview · Live, with resource tabs underneath — the familiar EasyWorship arrangement. Each schedule row shows a small picture of its item (the picture, a still from the video, or the first slide of a song or reading); double-click a schedule item, Bible verse, picture or video to show it live |
| **Preview** | A large view of the slide you're about to send, and **Next / Prev** buttons (or the arrow keys) that walk through every slide of every item in the schedule — then **Go Live**. Videos can be played here too (silently) to check them first |
| **Projector** | Full-screen output on the second screen (or a floating window when you only have one), smooth **cross-fade** between slides (cut / quick / normal / slow), **Black**, **Clear** (hide words, keep background) and **Logo** buttons |
| **Songs** | Library with search by title, words or author; editor that understands `[Verse 1]`, `[Chorus]`, `Bridge:`, `V2`…; import from `.txt` and OpenLyrics `.xml`; three public-domain hymns to start with |
| **Scripture** | Eight Bibles built in: KJV, World English Bible, Berean Standard Bible, ASV, Bible in Basic English, Young's Literal, the Yoruba Contemporary Bible and the Catholic Yoruba Bíbélì Mímọ́ Àtọ̀ka (with Tobit, Judith, Wisdom, Sirach, Baruch and 1–2 Maccabees). Type references the way people say them (`John 3:16-18`, `jn 3 16`, `1 Cor 13:4-7`, `Ps 23`, `Johanu 3:16`); browse by book and chapter; **Import Bible…** for other versions (Zefania, OpenSong or OSIS XML) |
| **Media** | Pictures, **animated GIFs** and **videos** (MP4, MOV, AVI, MKV, WebM…) as song or scripture backgrounds, as the logo, or shown full-screen. Video slides play with sound, once or on repeat; video backgrounds play silently and loop. **Play / Pause**, **Restart**, a position bar and the video's **sound** (Mute button, volume bar, **M** key) appear under the Preview and Live screens whenever a video is showing; drag the Preview's bar to where a video should start, and **Go Live** plays it from there. **Rename** gives pictures and videos clearer names (the files keep theirs) Choose whether a picture or video fills the screen, shows whole, or stretches |
| **Record** | Record the sermon or a message from any microphone, laid out like a sound editor: Pause / Play / Stop / Skip / Record buttons, a big clock, a decibel level meter with a **Recording level** slider to turn a loud microphone down (or a quiet one up), and a waveform under a time ruler that grows as you record. Choose the format: **MP3** (the default; about 58 MB an hour, plays on any phone and in WhatsApp; LAME encoder), lossless **FLAC** or **WAV**. Play recordings inside Churchie and click the waveform to jump; rename, delete, or **Make smaller** to turn a FLAC/WAV into an MP3. The file stays playable even if the power fails mid-recording |
| **Timer** | A service timer for the preacher: count down a length (quick 5–60 minute buttons), count down to a clock time ("Service starts in…"), or count up. Yellow in the last minute, red and counting on (+02:15) after zero. Show it in a corner of the projector, full screen on it, on a **minister's screen** facing the pulpit that the congregation doesn't see, or only on the operator's screen; pause, ±1 minute |
| **Backup** | **File → Back up to a file…** puts songs, schedules, Bibles, settings, recordings (optional) and copies of every picture and video into one `.churchie-backup` file; **File → Restore from a backup…** on another computer (Windows, Mac or Linux) brings it all back, with pictures and videos working, and keeps the old data in a "before restore" folder |
| **Themes** | Separate looks for songs and scripture: size, font, colours (with a colour picker), bold/shadow/uppercase, alignment, background picture, GIF or video with darkening — changes appear on screen instantly |
| **Safety** | The schedule autosaves after every change; long text automatically shrinks to fit the screen |

### Keyboard

| Key | Action |
| --- | --- |
| Page Down / Page Up | Next / previous slide (works with presentation clickers) |
| → ← or Space | Next / previous slide when the Live panel has focus |
| → ← or Space · Enter | Step through the schedule · send it live, when the Preview panel has focus |
| B · C · L | Black · Clear · Logo |
| Ctrl+Enter | Send the preview live |
| Ctrl+S · Ctrl+O · Ctrl+N | Save · open · new schedule |
| Esc / F11 (on the projector window) | Close / toggle full screen |

### Drag and drop

| Drag… | …onto | Does |
| --- | --- | --- |
| A schedule item | Another place in the schedule | Changes the order |
| A song, picture, video or Bible passage | The schedule | Adds it at that spot |
| A schedule item, song, picture, video or passage | Preview · Live | Shows it in the preview · sends it live |
| A preview slide | Live | Sends it live at that slide |
| Pictures or videos from your computer | The schedule · the Media tab | Adds them |
| Lyrics files (`.txt`, OpenLyrics `.xml`) | The Songs list · the schedule | Imports them |

## Download

Get Churchie from **[churchie.online/download.html](https://churchie.online/download.html)**:

| Computer | Download | |
| --- | --- | --- |
| Windows 10/11 | `Churchie-Setup-win-x64.exe` | Installer: Next → Install → Finish, no admin password. Portable `Churchie-win-x64.zip` also available |
| Mac, Apple Silicon | `Churchie-osx-arm64.pkg` | Installer that puts Churchie.app in Applications (`.zip` of the app also available) |
| Mac, Intel | `Churchie-osx-x64.pkg` | The same for Intel Macs |
| Linux | `Churchie-linux-x64.tar.gz` | Extract and run `./Churchie/Churchie`. For videos, install VLC: `sudo apt install vlc` |

> Churchie isn't code-signed yet. On Windows click **More info → Run anyway** the first time; on a Mac use **System Settings → Privacy & Security → Open Anyway**.

Every push to `main` also builds all of these on GitHub (**Actions** tab → latest **Build** run → **Artifacts**), and pushing a tag (`git tag v0.1.0 && git push --tags`) publishes them as a release.

## Work on it from anywhere (no PC needed)

The repository includes a **GitHub Codespaces** setup, so you can code in a browser — even on a tablet — and actually see the app running.

1. On github.com open this repo → green **Code** button → **Codespaces** → **Create codespace on main**.
2. Wait for VS Code to open in the browser (first time takes a few minutes; it installs .NET 10 and restores packages).
3. Open the **Ports** tab and click the globe next to **6080 – App desktop**. Password: `churchie`.
4. Back in VS Code: **Terminal → Run Task… → run app** (or press F5). Churchie appears in the desktop tab.

Small edits can also be made straight on github.com (press `.` on the repo page to open the web editor); every push triggers a new build.

## Website

The website lives in [`website/`](website/) (plain HTML/CSS/JS, no build step) and is hosted on Netlify (`netlify.toml` publishes that folder).

**Where the downloads come from.** Every download button links to `/get/<file name>` (for example `/get/Churchie-Setup-win-x64.exe`), using the file names produced by `build/package.sh`. One redirect rule in `netlify.toml` sends that on to the real file, so moving the files means changing only that rule. Right now the files are on the [`downloads`](https://github.com/Rioland/churchie/tree/downloads) branch of this project, which holds nothing but the installers. (The clones on the build machines fetch only `main`, so they don't download it.)

To publish a new version's downloads:

1. Build the packages: `bash build/package.sh <rid>` for `win-x64`, `linux-x64`, `osx-arm64` and `osx-x64`. The macOS ones must be built on a Mac, and the Windows installer needs [NSIS](https://nsis.sourceforge.io).
2. Replace the files on the `downloads` branch with everything from `dist/`.
3. Optionally create a GitHub release named `vX.Y.Z` and attach the same files. To serve the downloads from releases instead (GitHub's own download service, best for heavy use), change the rule in `netlify.toml` to `https://github.com/Rioland/churchie/releases/latest/download/:splat` and publish the website.

Once GitHub Actions is available, pushing a `vX.Y.Z` tag builds the files and makes the release automatically.

## Project layout

```
src/
  Churchie.Core/        Everything that isn't UI (no dependencies, fully unit-tested)
    Models/             Song, Slide, SlideTheme, Schedule, AppSettings
    Bible/              Bible loading, book names, reference parsing ("John 3:16")
    Services/           Song parser, slide builder, song library, importers, file storage
  Churchie.App/         The Avalonia desktop app
    Views/              Windows (.axaml = layout, .axaml.cs = code-behind)
    ViewModels/         What the windows show and do (MVVM)
    Controls/SlideView  Draws a slide; used for thumbnails, live view and the projector
    Bibles/kjv.json.gz  The bundled King James Version
tests/Churchie.Core.Tests   xUnit tests
.github/workflows/build.yml Builds, tests and packages for all platforms
.devcontainer/              Codespaces configuration
docs/                       Learning guide and roadmap
```

## Where your data lives

Songs, settings and the autosaved schedule are kept in:

- Windows: `%AppData%\Churchie`
- macOS: `~/Library/Application Support/Churchie`
- Linux: `~/.config/Churchie`

Use **File → Open data folder** to get there. Set the `CHURCHIE_DATA` environment variable to keep everything somewhere else (a USB stick, a synced folder).

### Bible versions

Built in (free to use and share): **KJV**, **WEB** (World English Bible), **BSB** (Berean Standard Bible), **ASV**, **BBE** (Bible in Basic English), **YLT** (Young's Literal) and **OYCB** (Open Yoruba Contemporary Bible — *Bíbélì Mímọ́ Yorùbá Òde-Òní*). Also built in, with permission: **ATOKA** (*Bíbélì Mímọ́ Àtọ̀ka*, Bishop Michael Fagun's Catholic Yoruba translation of the Jerusalem Bible, with the deuterocanonical books). Each one's copyright line is shown under the Scripture tab.

To add another version, use **Scripture tab → Import Bible…** (or drop files into the `Bibles` folder and press **Reload**). Supported files:

- **Zefania XML**, **OpenSong XML** and **OSIS XML** (`.xml`) — the formats most Bible-software downloads use
- **Churchie JSON** (`.json` / `.json.gz`) — the format of the built-in Bibles

Book names in the translation's own language work in the reference box (e.g. `Johanu 3:16`, `Saamu 23`).

**NIV, Amplified, NKJV, ESV, NLT and most other modern versions are copyrighted.** Their publishers (e.g. Biblica for the NIV, The Lockman Foundation for the Amplified) license them separately, so Churchie can't include them. If your church has a licensed file of one of them, import it with **Import Bible…**.

## Building on a computer

Install the [.NET 10 SDK](https://dotnet.microsoft.com/download), then:

```bash
dotnet run --project src/Churchie.App    # start the app
dotnet test                              # run the tests
bash build/install-mac-app.sh            # Mac only: install ~/Applications/Churchie.app
```

## Learn as you build

New to C#? **[docs/LEARNING-CSHARP.md](docs/LEARNING-CSHARP.md)** walks through the language using this project's own code, with small exercises. What's planned next is in **[docs/ROADMAP.md](docs/ROADMAP.md)**.

## Credits

The King James Version text comes from [scrollmapper/bible_databases](https://github.com/scrollmapper/bible_databases) (MIT licence) — see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md). Built with [Avalonia UI](https://avaloniaui.net) and the [.NET Community Toolkit](https://github.com/CommunityToolkit/dotnet).
