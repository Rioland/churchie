# Roadmap

Churchie is built in stages so each one is usable and reviewable on its own.

## ✅ Phase 1 — Presentation core (v0.1)

- Schedule / Preview / Live workflow, projector output, Black / Clear / Logo
- Song library, editor, search, `.txt` and OpenLyrics import
- Seven free Bibles built in (KJV, WEB, BSB, ASV, BBE, YLT, Yoruba OYCB), reference parser, Import Bible (Zefania / OpenSong / OSIS XML)
- ✅ Catholic Yoruba Bible Bíbélì Mímọ́ Àtọ̀ka (with permission), with the deuterocanonical books (Tobit, Judith, Wisdom, Sirach, Baruch, 1–2 Maccabees); long verses in parts get one slide per part — v0.7
- Picture backgrounds and themes, live theme editing
- Sound recorder (Record tab): microphone choice, level meter, pause/resume, saved as .wav (lossless .flac from v0.5)
- Colour picker for text and background colours; picture size option (fill the screen / show whole picture / stretch) for backgrounds and picture slides
- Autosave, schedule files, keyboard and clicker control
- Smooth cross-fade on the live output (going live, next verse, switching items, Black/Clear/Logo), with cut/quick/normal/slow settings
- Cross-platform builds on GitHub Actions, Codespaces dev environment

## Phase 2 — Motion and media

- ✅ Video and motion backgrounds (LibVLCSharp), looping — v0.4
- ✅ Animated GIFs as slides, backgrounds and the logo — v0.4
- ✅ Video items in the schedule (play once or on repeat) — v0.4
- ✅ Preview panel: large preview, Next / Prev through the whole schedule — v0.4
- ✅ Drag and drop: reorder the schedule, drag songs/media/passages to the schedule, Preview or Live, drop files from the computer — v0.4
- ✅ Video controls under Preview and Live: Play/Pause, Restart, position bar; silent video preview — v0.4
- ✅ Rename pictures/videos, schedule items and recordings (F2) — v0.4
- ✅ Video volume control: Mute button, volume bar and M key under Preview and Live; volume remembered — v0.5
- ✅ Recordings saved as lossless .flac (about half the size of .wav), and "Make smaller" for old .wav recordings — v0.5
- ✅ "Make smaller" turns .flac and .wav recordings into MP3 (128 kbps, about 58 MB an hour) with the LAME encoder — v0.6
- ✅ Record tab laid out like a sound editor: transport buttons, big clock, decibel level meter, live waveform under a time ruler, playing inside Churchie with click-to-jump; record straight to MP3 (default), FLAC or WAV — v0.8
- ✅ Schedule rows show a small picture of each item: the picture itself, a still from the video, or the first slide of a song, Bible passage or text, with its first line of words — v0.8
- ✅ Double-click a Bible verse (from that verse) or a picture or video to show it live — v0.8
- ✅ Back up to a file / Restore from a backup (File menu): songs, schedules, Bibles, settings, recordings (optional) and copies of every picture and video in one .churchie-backup file; restoring points everything at the copies and keeps the old data folder — next release
- ✅ Recording level on the Record tab (−30 to +12 dB, beside the meter): turns a loud microphone down before it is saved, also while recording; warns when the microphone itself is overloaded — next release
- ✅ Get a video ready in the Preview: drag its position bar (or play and pause), and Go Live plays it from that point; Restart and repeat still go back to the real beginning — next release
- More transition styles (slide, zoom), per-item transition choice
- Per-song theme override

## Phase 3 — Bringing churches over

- Import from EasyWorship 6/7 (`Songs.db`), OpenLP and ProPresenter exports
- PowerPoint / PDF presentations as schedule items (rendered to images)
- Song arrangement (V1 C V2 C B C) without duplicating text
- Multiple Bibles side by side (e.g. English + Yoruba on one slide)
- An English Catholic Bible with the deuterocanonical books (Douay-Rheims) — the app supports these books since v0.7

## Phase 4 — Beyond one screen

- ✅ Service timer (Timer tab): count down a length, count down to a clock time, or count up; yellow in the last minute, red and counting on after zero; shown in a corner of the projector, full screen on it, on a separate minister's screen, or only to the operator — next release
- Stage display / confidence monitor for the worship team (current + next slide, clock)
- Lower-thirds output for livestreams (transparent background)
- NDI output
- Phone remote: a small web page served by Churchie to change slides from any phone on the church Wi-Fi

## Phase 5 — Video mixing (vMix-style)

- Built on libobs: camera inputs, scenes, picture-in-picture
- Lyrics and scripture as overlays on camera feeds
- Recording and streaming to YouTube / Facebook

Ideas and priorities can change — open an issue for anything your church needs first.
