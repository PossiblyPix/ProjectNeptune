# Neptune 1.0

Runs an Xbox Series title on Windows from your own dump; on Linux and macOS the same Windows program runs
through Wine.
This repository contains no game files, code or assets.

## Run

Double-click `Neptune-Launcher.cmd`. The first time it installs what building needs and is missing (the
.NET 8 SDK, Rust, the Visual Studio C++ build tools: winget asks before each), builds the game and the
launcher (several minutes), then opens the launcher. After that it opens straight away. Pick your dump's `game_scarlett_master.exe` and the Neptune folder (this one), press Play.
Fast is Series S with the title's own resolution and upscaler; Sharp is Series X. The first run translates
shaders and makes pipelines: a black screen and stutter for a few minutes (or press Warm shaders first).
The cache is kept in `%LOCALAPPDATA%\Neptune\cache`; to keep it elsewhere (C: full), put the folder on
the first line of a `neptune-cache.txt` beside `Neptune-Launcher.cmd`. A `victory.exe` built outside this
folder (`CARGO_TARGET_DIR`): put its folder on the first line of a `neptune-build.txt` beside
`Neptune-Launcher.cmd`; that build is used and nothing is built here.

- F10 shows and hides the performance counter, F12 saves a screenshot.
- Upscaler: the title's FidelityFX upscaler needs a PC `amd_fidelityfx_upscaler_dx12.dll` of your own
  (Settings > Graphics > Upscaler DLL). On an NVIDIA RTX card, Settings > Graphics also offers DLSS
  upscaling and DLSS Frame Generation (2x on RTX 40, up to 6x on RTX 50); their DLLs are NVIDIA's, fetched
  only when you press "Get NVIDIA's files" (NVIDIA's Streamline SDK v2.14.16 from NVIDIA's GitHub, 276 MB;
  10 to 67 MB kept in `%LOCALAPPDATA%\Neptune\streamline`, each DLL only if signed by NVIDIA Corporation).
- Keyboard prompt icons: with keyboard and mouse on, the launcher makes them at Play from your own
  `data.rpf` and a Windows font (`%LOCALAPPDATA%\Neptune\input_icons_kbm.gfx`, the same file
  `tools\gfx_input_icons.py` makes) and passes `VICTORY_REPLACE_STREAMS=data.rpf@293433344=<it>`.
  Settings > Controls takes a `.gfx` of your own instead.
- Keyboard and mouse: W A S D move, mouse looks, C or the left button is the right trigger (accelerate),
  E or the right button the left trigger. On by default while no controller is connected; Settings >
  Controls > Keyboard and mouse turns it off (`VICTORY_KEYBOARD=0`: a controller only).

## macOS

Double-click `Neptune-Launcher.command`. The first time it says what building needs and is missing (the Xcode
command line tools, the .NET 8 SDK, rustup, cargo-xwin with Microsoft's C runtime and Windows SDK libraries,
Rosetta on Apple silicon: it asks before each install), builds the game and the launcher (several minutes),
then opens the launcher, `Project Neptune VI.app` in `launcher/dist`. After that it opens straight away.
`launcher/setup.sh --check` only says what is missing.

The game stays a Windows program on a Mac: `victory.exe` is built here for Windows
(`cargo xwin build --release --target x86_64-pc-windows-msvc -p victory`, or bring one built on Windows:
`neptune-build.txt`) and the launcher starts it through Wine. What that takes:

- A Wine whose Direct3D 12 gives a feature level 12_0 device. On Apple silicon that is one with D3DMetal:
  Apple's Game Porting Toolkit, or CrossOver. WineHQ's own Wine draws Direct3D 12 through Vulkan and MoltenVK
  and gives no such device (Wine 11.0, Radeon RX 570, macOS 26): the game then starts and draws nothing, and
  the launcher says so.
- Apple silicon: macOS 15 or newer and Rosetta (the game's code is AVX2 code, which Rosetta translates from
  macOS 15). An Intel Mac: a processor with AVX2.
- The launcher takes the first Wine it finds, or the command in Settings › General › Runner (CrossOver takes
  its bottle: `"/Applications/CrossOver.app/Contents/SharedSupport/CrossOver/bin/wine" --bottle Name`).

The launcher keeps a Wine prefix of its own for the game (`~/Library/Application Support/ProjectNeptune/prefix`;
not when `WINEPREFIX` is set or the runner names a bottle), the saves in
`~/Library/Application Support/victory/data` and the cache in `~/Library/Caches/Neptune/cache`. DLSS and frame
generation are NVIDIA's on Windows and are not offered. On a Mac keyboard F10 and F12 are fn+F10 and fn+F12.

The tools that need no host run on macOS as they are (`cargo run -p victory -- inspect <file>`, `census`,
`shader-info`, `translate`, `shaders`), and so do the tests that need none (`cargo test --workspace`).

Where macOS stands: tried on an Intel Mac (macOS 26.7), where the launcher, both builds, and the game's
start, output and exit through Wine work, and 254 of the 256 Windows-only unit tests of the loader and the
console runtime pass under Wine (the other two ask for NTFS and for a Winsock call Wine has not). The game has
not been run to a picture on a Mac: that takes Apple silicon and D3DMetal, which is untried.

## Where it stands

Ryzen 5 5600 / RTX 5070, 7-minute runs at about 9,000 draws a frame: 8.9 fps median, 6.1 fps in the
slowest tenth. The thread that prepares submissions bounds the frame; the CPU is full while the card waits.

