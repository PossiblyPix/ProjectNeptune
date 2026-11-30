#!/bin/bash
# Opens the player's launcher on macOS: double-click this file in Finder. The first time (or when a build is
# missing) it installs what building needs and builds the game and the launcher: launcher/setup.sh.
# A victory.exe built elsewhere (on Windows, say): put its folder, or its own path, on the first line of
# neptune-build.txt beside this file; that build is then used and none is made here.
cd -- "$(dirname -- "$0")" || exit 1
case "$(uname -m)" in
    arm64) arch=arm64 ;;
    *) arch=x64 ;;
esac
app="launcher/dist/ProjectNeptuneVI-osx-$arch/Project Neptune VI.app"
build="target/x86_64-pc-windows-msvc/release/victory.exe"
if [[ ! -f $build ]]; then build="target/release/victory.exe"; fi
if [[ -f neptune-build.txt ]]; then
    pinned="$(grep -m 1 '[^[:space:]]' neptune-build.txt | tr -d '"\r' | sed 's/^[[:space:]]*//; s/[[:space:]]*$//')"
    case "$pinned" in
        "") ;;
        *.exe) build="$pinned" ;;
        *) build="$pinned/victory.exe" ;;
    esac
fi
if [[ ! -d $app || ! -f $build ]]; then
    if ! bash launcher/setup.sh; then
        echo
        echo "Set-up stopped; see above."
        read -r -n 1 -s -p "Press any key to close this window."
        echo
        exit 1
    fi
fi
open "$app"
