# Grim's Ghost

A tiny, fully local screenshot, screen-recording and instant-replay tray app for Windows 10/11. Captures never leave your PC: the app has no upload code, and its built-in editor runs on a private loopback-only server.

Free and open source (MIT). Made by Grim Lee with Claude.

## Install

Download **GrimsGhostSetup.exe** (≈460 KB) from the [Releases](../../releases) page and run it. Pick the features you want, and the installer ticks the dependencies each one needs:

| Feature level | Needs | Download |
|---|---|---|
| Screenshots + browser editor | .NET Framework 4.7.2 or newer (built into Windows 10 since version 1803) | none |
| + Video recording | ffmpeg | ≈110 MB, or copied if it's already on the PC |
| + Instant replay | ffmpeg + a GPU video encoder (NVIDIA / AMD / Intel) | same ffmpeg |

ffmpeg is taken from an existing install (winget / PATH) when there is one. Otherwise it's downloaded from gyan.dev and **checked against its published SHA-256 checksum** before use. The installer needs no admin rights. It installs to `%LOCALAPPDATA%\Programs\Grim's Ghost`, adds a Start Menu entry (search "Ghost") and an optional desktop shortcut, and registers in *Apps & features* for uninstalling. To add or remove features later, use Settings → Output & general → *Add or remove features…*, or *Modify* in Apps & features. To update, run the new installer over the old one: it starts from the features and options you already have, including *Start with Windows*.

Silent install for IT:

```
GrimsGhostSetup.exe --quiet [--video | --screenshots-only] [--desktop | --no-desktop] [--startup | --no-startup] [--no-launch] [--dir "C:\path"]
```

Anything you leave out keeps what's already installed. A first install gets video, a desktop shortcut and no start with Windows.

## Languages

English, 简体中文, Español, Português (Brasil), Français, Deutsch, Italiano, Polski, Русский, Türkçe, Bahasa Indonesia, 日本語 and 한국어. Grim's Ghost and its installer follow the language Windows is shown in; pick another in Settings → Output & general. File and folder names stay in English.

The translations are machine-made and haven't been checked by native speakers yet, so corrections are welcome: they're all in `lang/strings.txt`, and `python lang/check.py` checks the file.

## What it runs on

- **Windows 10 version 1803 or newer, and Windows 11.** Developed and tested on 64-bit Windows 10 with an NVIDIA card.
- **Windows 7 and 8.1** aren't blocked but are untested. They need .NET Framework 4.7.2 installed, and capturing text needs Windows 10.
- **Video** needs 64-bit Windows. It uses the NVIDIA, AMD or Intel video encoder, or another GPU's through Windows itself, and falls back to the CPU.

## Use

| Action | Default hotkey |
|---|---|
| Capture image | `Ctrl + Shift + 1` |
| Record video (press again to stop) | `Ctrl + Shift + 2` |
| Save instant replay | `Ctrl + Shift + 3` |
| Capture text (area → clipboard) | `Ctrl + Shift + 4` |

Want an area *and* the whole screen on their own keys? Tick *Separate hotkeys for an area and the whole screen* in Settings → Capture. The two capture keys then always select an area, and two more take the whole screen: `Ctrl + Shift + 5` for an image, `Ctrl + Shift + 6` for a video of the display you're working in. Press Backspace in either box to leave it unused.

Left- or right-click the tray icon for the menu: Capture image, Capture text, Record video, Instant replay (on/off), Output folders, Settings, Close. The tray dot turns **green** while instant replay is running and **red** while recording.

For screenshots and capture text, the screen **freezes** the instant you press the hotkey, so pop-up menus, dropdowns and tooltips that would close on your first click are still there to select. Recording selects on the live screen. Either way, the app you're in keeps focus.

- **Drag** to select. The red box shows the area, and the crosshair stays visible pointing out from the corner you're dragging.
- **Click** a window to grab exactly that window.
- **F** selects the whole display under the cursor, **A** selects all displays.
- **Enter / Space** reuses the last area.
- **Arrow keys** nudge 1 px (with Shift, 10 px).
- **Alt** (held) turns edge snapping off.
- **Z** switches between the frozen and live screen for that capture. To select on the live screen by default, untick *Freeze the screen while I select* in Settings → Capture.
- **Esc**, right-click or the same hotkey again cancels.

## Browser editor

Turn on *Open in my browser after saving* (Settings → Capture). Screenshots then open in a minimal editor in your default browser:

- **Toolbar:** select/move, brush, text, image overlays, crop, rotate, read text, and undo/redo. While you use the brush or text tool, an options panel sits beside the toolbar with the colours and that tool's settings.
- **Text:** pick a font, size, bold/italic and alignment, add an outline, or put a background block behind it (any colour, adjustable opacity). Drag text to move it and click it to edit it. Selected text and image overlays have a round knob to turn them (Shift snaps to 15°) and a corner handle to resize them. `[` and `]` change the size. Drag the toolbar by its dots, and drag its corner handle to reshape it into a column, a row or a grid. **‹** tucks it into the nearest side wall as a slim tab; click the tab to bring it back. The layout is remembered.
- **The canvas keeps your media's size and shape:** rotating turns the picture inside it, and uncovered corners are saved transparent.
- **Crop:** drag the canvas edges or corners (Shift keeps the shape), drag inside to move the box, or drag outside to draw a new one. Enter or Done applies it, and Reset goes back to the original. Cropping never throws pixels away, so you can always widen it again.
- **Rotate:** a dial you drag round and round with no end stops. Drag out past its edge for finer control, Shift snaps to 15°, and scrolling turns 1° (Shift 0.1°). The ±90° buttons turn the canvas too.
- **Read text (O):** pulls the text out of the image using Windows' own offline text recognition. You can copy it or save it as a .txt.
- **Moving around:** right-drag (or middle-drag, or Space + drag) to move around, scroll to zoom, double-click to fit.
- **Save as…, Copy, Output folder:** Save as… opens the normal Windows save window (PNG or JPG), starting in the image's folder or wherever you last saved. Copy puts the image on the clipboard, and Output folder opens the folder with your latest save selected.
- You can also paste or drop an image onto the page to add it as an overlay.

Recordings and replays open in a matching player page with **Save as…** (keep a copy anywhere) and **Output folder**, plus a note of any separate sound tracks saved beside them.

The editor is served from `127.0.0.1` only. Each image gets an unguessable link, and requests from any other host name are refused.

## Capture text

`Ctrl + Shift + 4` lets you select any area (the hint card reads TEXT). Its words are read by Windows' own offline text recognition and copied to your clipboard, with a soft chime when they're ready. In Settings → Capture you can also:

- **Keep the image, with a .txt of its text beside it**
- **Save a .txt beside every screenshot,** which makes your whole screenshot folder searchable with Windows search

## Audio

For most recordings, the two tickboxes in Settings → Audio are all you need: **system sound** and **microphone**. Each has a device dropdown and a volume slider (0–200%).

For finer control, **+ Add source…** mixes more sources into the same track. This works like a wrapped volume mixer:

- **Another speaker / output.** For example, the TV as well as your headphones.
- **Another microphone / input.**
- **Only one app's sound.** For example, just the game or just Spotify. Apps marked ♪ have sound in the Windows mixer right now.
- **Everything except one app.** For example, everything but Discord. Use this instead of "system sound" when you don't want voice chat in the clip.

**Mic clean-up:** the *Clean-up* dropdown under Microphone tidies up every mic in the video. *Light* cuts rumble and a little hiss. *Clear voice* (recommended) removes fan hum and hiss, adds warmth and clarity, and evens out loud and quiet moments. *Deep broadcast* gives a fuller, radio-style sound. *Loud PC / noisy room* removes the most noise and goes quiet between sentences. **Try it…** records 6 seconds of you and plays it back as recorded and then cleaned up. Separate .wav tracks always stay untouched.

**Separate tracks:** tick *Also save each sound source as its own .wav* and every recording and replay also gets one unmixed 16-bit WAV per source beside it, e.g. `Recording … - Microphone.wav`. They're ready to drop into an editor.

Per-app sources need Windows 10 version 2004 or newer, and the app has to be running when recording starts. Nothing extra is downloaded for any audio feature.

## Video quality

Settings → Video has presets that fill in all the fields. Changing any field switches the preset to *Custom*.

| Preset | Codec | Rate | FPS |
|---|---|---|---|
| Balanced (default) | H.264 | constant quality 23 | 30 |
| YouTube upload | AV1 | 16 Mbps VBR | 60 |
| Twitch | H.264 | 6 Mbps CBR | 60 |
| Slim | AV1 | constant quality 29 | 60 |
| Small files | AV1 | constant quality 32 | 30 |

**Slim** is the one for keeping clips small without a visible difference. The quality number means the same thing for every codec, so 29 looks alike in H.264, HEVC and AV1, and AV1 just does it in less space.

The tab also shows whether your GPU can hardware-encode the chosen codec. If it can't, AV1 falls back to H.264, and the app tells you when that happens.

## Instant replay

When it's on, one display is recorded continuously into a few 2-second GPU-encoded segments in `%TEMP%` (oldest overwritten), and sound is kept in memory. Pressing the save hotkey writes the last *N* seconds to your Videos folder as `Replay ….mp4`.

- **Length:** 30 seconds by default, up to 5 minutes. Settings shows what the buffer costs with your quality settings: about 1 MB of temp disk per second at 8 Mbps, plus about 0.2 MB of RAM per second for each sound source.
- **Self-healing:** it restarts itself after UAC prompts, the lock screen or resolution changes, and also if ffmpeg ever stalls.
- **Saving:** each save is logged and has a time limit, so one stuck save can't block the next.

## Sounds

Soft sounds confirm each capture, with no pop-ups:

- **Screenshot:** two soft wooden taps.
- **Recording and instant replay:** a warm rising chime when they start, and a falling chime when the file is saved.

Long replay saves also show "Saving replay…" in the tray tooltip and a notification. You can turn them off or change their volume in Settings → Output & general, and preview them there with ▶. They're generated in code, so the app has no sound files. They also never end up in your clips: on Windows 10 2004 and newer, "system sound" records everything except Grim's Ghost itself.

## Output

```
%USERPROFILE%\Grim's Ghost\Images\2026-11-05\Screenshot 2026-11-05 14-32-07.png
%USERPROFILE%\Grim's Ghost\Videos\2026-11-05\Recording 2026-11-05 14-32-07.mp4
%USERPROFILE%\Grim's Ghost\Videos\2026-11-05\Replay 2026-11-05 14-40-11.mp4
```

The default location is deliberately *not* Pictures/Videos, because those folders are often OneDrive-synced.

## Build

```
powershell -ExecutionPolicy Bypass -File .\build.ps1             # dist\GrimsGhostSetup.exe
powershell -ExecutionPolicy Bypass -File .\build.ps1 -Portable   # also a no-install zip with ffmpeg inside
```

Settings and the log live in `%APPDATA%\GrimsGhost\`.

## License

Grim's Ghost is MIT-licensed (see [LICENSE](LICENSE)). Use it, change it and share it freely.

*ffmpeg is GPL-licensed. Using it inside your company is fine. If you share a build that bundles it (the portable zip) outside the company, keep `ffmpeg-LICENSE.txt` with it.*
