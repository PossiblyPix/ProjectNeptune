# Project Neptune VI launcher

The player's launcher for Project Neptune VI, for Windows, Linux and macOS: set-up, Play, shader warm-up
and saves. It ships in each release, beside `victory.exe`.

## Building

Needs the .NET 8 SDK.

**Windows** (PowerShell, from this folder):

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1          # -> dist\ProjectNeptuneVI
powershell -ExecutionPolicy Bypass -File .\build.ps1 -Linux   # -> dist\ProjectNeptuneVI-linux-x64.tar.gz
```

**Linux:**

```bash
./build.sh --release   # Native AOT: one native executable
```

The Linux app needs GTK 3 and WebKitGTK 4.1 (desktop distros have them). It runs `victory.exe`
through Wine or Proton: Settings › General › Runner.

**macOS** (needs the Xcode command line tools as well; `Neptune-Launcher.command` in the folder above does
all of this, and builds the game, on a double-click):

```bash
./build.sh             # Native AOT -> dist/ProjectNeptuneVI-osx-<arch>/Project Neptune VI.app
./build.sh --release   # that app, and dist/ProjectNeptuneVI-macos-<arch>.zip of it
./build.sh --release --runner <path of victory.exe>   # with the game inside the app: a whole release
```

The Mac app needs nothing installed: AppKit and WebKit are macOS's own. It is signed for the Mac that built
it only (no developer identity), so a copy taken to another Mac has to be allowed there once (right-click,
Open). It runs `victory.exe` through Wine: the first one it finds (Game Porting Toolkit, Whisky's, CrossOver,
WineHQ's, then `wine` in `PATH` and Homebrew's folders), or the command in Settings › General › Runner.

The app is one executable plus its `ui` folder; keep them together.
## Releases

`package.ps1 -Version 0.9.2 -Runner <path of victory.exe> [-Out <folder>]` packs a
player's release from the published launcher (`dist\ProjectNeptuneVI`, made by `build.ps1`; it builds
nothing and stops nothing): the launcher and its `ui` folder, `victory.exe`, `release.json`, the starter
saves, `mods\README.md`, `LICENSE.txt` and a short `README.txt`, without `neptune-build.txt`,
`neptune-cache.txt`, `*.pdb` or any NVIDIA or AMD DLL. It writes `ProjectNeptuneVI-v0.9.2.zip`, entries at
its top level, and `ProjectNeptuneVI-v0.9.2.zip.sha256`. `release.json` is:

```json
{ "version": "0.9.2", "date": "2026-11-27", "commit": "d27108504" }
```

- `version` is shown in the app.
- Without `release.json` (or without `version`) the app shows "dev build".

## What the app keeps, and where

- Settings and run history: `%LOCALAPPDATA%\ProjectNeptune`, `~/.local/share/ProjectNeptune` on Linux, or
  `~/Library/Application Support/ProjectNeptune` on macOS.
- Saves kept with the save manager: the VI Save Manager folder.
- macOS only: the Wine prefix the game runs in (`prefix`, beside the settings; not used when `WINEPREFIX` is
  set or the runner names one, as CrossOver's `--bottle` does), the game's own saves
  (`~/Library/Application Support/victory/data`, given to the game as `VICTORY_DATA_DIR`, so they are in one
  place whichever Wine runs it) and the shader cache (`~/Library/Caches/Neptune/cache`).
- Nothing is uploaded. The app asks the internet only for NVIDIA's DLSS files, on the player's click.

## Layout

| Path | What |
|---|---|
| `Program.cs` | Start-up, one window at a time; the save manager (from VI Save Manager) |
| `App.cs` | Messages between the page and the app |
| `Launch.cs` | Settings, `release.json`, running `victory.exe` with the tuned switch set, warm-up, the PC checks |
| `package.ps1` | Packs a player's release zip from the published launcher and a `victory.exe` |
| `SaveLocations.cs` | Where the game keeps its saves |
| `WindowsHost.cs`, `LinuxHost.cs` | The window: WebView2 on Windows, GTK + WebKitGTK on Linux, our own title bar |
| `MacHost.cs` | The window on macOS: AppKit + WKWebView through the Objective-C runtime, macOS's own title bar; and what the launcher asks of macOS (card, memory, processor, which Wine) |
| `build.sh`, `setup.sh` | Linux and macOS builds; first-run set-up on macOS (what `Neptune-Launcher.command` runs) |
| `ui/` | The page: `index.html`, `home.js`, `home.css`, `frame.js` (title bar), fonts, icons |
| `branding/` | Logos and icons (SVG and PNG) |
