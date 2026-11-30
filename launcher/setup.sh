#!/usr/bin/env bash
# First-run set-up for Neptune on macOS: installs what building needs and is missing (it asks before each
# install), then builds the game and the launcher. The game, victory.exe, is a Windows program: it is built
# here for Windows, and the launcher starts it through Wine. Run by Neptune-Launcher.command; safe to run again.
#   --check   only say what is missing; install and build nothing
set -euo pipefail
if [[ $(uname -s) != Darwin ]]; then
    echo "This set-up is for macOS. On Linux see launcher/README.md; on Windows run Neptune-Launcher.cmd." >&2
    exit 1
fi
check=0
if [[ ${1:-} == --check ]]; then check=1; fi
here="$(cd -- "$(dirname -- "$0")" && pwd)"
root="$(dirname -- "$here")"
# what is installed for this user alone is not in a new window's PATH yet; Homebrew's folders neither, from Finder
export PATH="$HOME/.cargo/bin:$HOME/.dotnet:$PATH:/opt/homebrew/bin:/usr/local/bin"
if [[ -x $HOME/.dotnet/dotnet ]]; then export DOTNET_ROOT="$HOME/.dotnet"; fi

case "$(uname -m)" in
    arm64) arch=arm64 ;;
    x86_64) arch=x64 ;;
    *) echo "Unsupported Mac architecture: $(uname -m)" >&2; exit 1 ;;
esac
have() { command -v "$1" >/dev/null 2>&1; }
say() { printf '\n\033[36m%s\033[0m\n' "$1"; }
ask() { local answer; read -r -p "$1 [y/N] " answer; [[ $answer == [yY]* ]]; }
stop() { printf '\n%s\n' "$1" >&2; exit 1; }

app="$here/dist/ProjectNeptuneVI-osx-$arch/Project Neptune VI.app"
target=x86_64-pc-windows-msvc
game="$root/target/$target/release/victory.exe"
# a victory.exe built on Windows and copied here (target/release) is as good
if [[ ! -f $game && -f $root/target/release/victory.exe ]]; then game="$root/target/release/victory.exe"; fi
# neptune-build.txt beside Neptune-Launcher.command: its first line is the folder of a victory.exe built
# elsewhere (or that exe). Then that build is used, and no game is built or installed for here.
pin="$root/neptune-build.txt"
if [[ -f $pin ]]; then
    line="$(grep -m 1 '[^[:space:]]' "$pin" | tr -d '"\r' | sed 's/^[[:space:]]*//; s/[[:space:]]*$//' || true)"
    if [[ -n $line ]]; then
        case "$line" in
            *.exe) game="$line" ;;
            *) game="$line/victory.exe" ;;
        esac
        if [[ $check == 0 && ! -f $game ]]; then
            stop "neptune-build.txt points at $game, which is not there. Build it, or fix or delete neptune-build.txt."
        fi
    fi
fi

# the Wine that starts the game: the launcher's own list (MacHost.cs, FindWine)
wine=
for candidate in \
    "/Applications/Game Porting Toolkit.app/Contents/Resources/wine/bin/wine64" \
    "/usr/local/opt/game-porting-toolkit/bin/wine64" \
    "$HOME/Library/Application Support/com.isaacmarovitz.Whisky/Libraries/Wine/bin/wine64" \
    "/Applications/CrossOver.app/Contents/SharedSupport/CrossOver/bin/wine" \
    "/Applications/Wine Staging.app/Contents/Resources/wine/bin/wine" \
    "/Applications/Wine Devel.app/Contents/Resources/wine/bin/wine" \
    "/Applications/Wine Stable.app/Contents/Resources/wine/bin/wine"; do
    if [[ -x $candidate ]]; then wine=$candidate; break; fi
done
if [[ -z $wine ]]; then wine="$(command -v wine || command -v wine64 || true)"; fi

need_tools=0; need_dotnet=0; need_rust=0; need_xwin=0; need_rosetta=0
if ! xcode-select -p >/dev/null 2>&1; then need_tools=1; fi
if [[ ! -d $app ]] && ! have dotnet; then need_dotnet=1; fi
if [[ ! -f $game ]] && ! have rustup; then need_rust=1; fi
if [[ ! -f $game ]] && ! cargo xwin --version >/dev/null 2>&1; then need_xwin=1; fi
# the game's code is Intel code: Apple silicon runs it through Rosetta
if [[ $arch == arm64 && ! -f /Library/Apple/usr/libexec/oah/libRosettaRuntime ]]; then need_rosetta=1; fi

if [[ $check == 1 ]]; then
    report() { if [[ $2 == 1 ]]; then echo "$1: missing"; else echo "$1: ok"; fi; }
    report "Xcode command line tools (the linker)" "$need_tools"
    report ".NET 8 SDK (builds the launcher)" "$need_dotnet"
    report "Rust, from rustup (builds the game)" "$need_rust"
    report "cargo-xwin (links the game for Windows)" "$need_xwin"
    report "Rosetta (runs the game's Intel code)" "$need_rosetta"
    if [[ -n $wine ]]; then echo "Wine (starts the game): $wine"; else echo "Wine (starts the game): missing"; fi
    exit 0
fi

if [[ $need_tools == 1 ]]; then
    say "The Xcode command line tools are missing: macOS now offers to install them."
    xcode-select --install || true
    stop "Run Neptune-Launcher.command again when that install has finished."
fi
if [[ $need_rosetta == 1 ]]; then
    say "Rosetta is missing (it runs the game's Intel code on Apple silicon)."
    if ask "Install it with Apple's softwareupdate?"; then softwareupdate --install-rosetta --agree-to-license
    else echo "Left out: the game cannot start without it."; fi
fi
if [[ $need_dotnet == 1 ]]; then
    say "The .NET 8 SDK is missing (it builds the launcher)."
    ask "Download it from Microsoft into ~/.dotnet (dot.net/v1/dotnet-install.sh, about 220 MB)?" \
        || stop "The launcher cannot be built without it. Install the .NET 8 SDK, then run Neptune-Launcher.command again."
    curl -fsSL https://dot.net/v1/dotnet-install.sh | bash -s -- --channel 8.0 --install-dir "$HOME/.dotnet"
    export DOTNET_ROOT="$HOME/.dotnet"
fi
if [[ $need_rust == 1 ]]; then
    say "Rust's installer, rustup, is missing (it builds the game; a Homebrew rust cannot build for Windows)."
    ask "Download it from rust-lang.org (sh.rustup.rs)?" \
        || stop "The game cannot be built without it. Install rustup, or put a victory.exe built on Windows where neptune-build.txt says."
    curl --proto '=https' --tlsv1.2 -fsSL https://sh.rustup.rs | sh -s -- -y --default-toolchain none
fi
if [[ ! -f $game ]]; then
    # The version and the Windows target that rust-toolchain.toml pins, and LLVM's archiver and linker for
    # that version, which cargo-xwin builds with.
    (cd "$root" && rustup toolchain install && rustup component add llvm-tools)
fi
if [[ $need_xwin == 1 ]]; then
    say "cargo-xwin is missing: it links Rust programs for Windows on other systems."
    echo "At the first build it downloads Microsoft's C runtime and Windows SDK libraries (about 1 GB, kept in"
    echo "~/Library/Caches/cargo-xwin). They are Microsoft's, under its licence terms: https://go.microsoft.com/fwlink/?LinkId=2086102"
    ask "Install cargo-xwin and accept those terms for this Mac?" \
        || stop "The game cannot be built here without it. Put a victory.exe built on Windows where neptune-build.txt says."
    (cd "$root" && cargo install --locked cargo-xwin)
fi

if [[ ! -f $game ]]; then
    say "Building the game (the first time takes several minutes)..."
    (cd "$root" && cargo xwin build --release --locked --target "$target" -p victory) || stop "Building the game failed."
fi
if [[ ! -d $app ]]; then
    say "Building the launcher..."
    bash "$here/build.sh" || stop "Building the launcher failed."
fi

if [[ -z $wine ]]; then
    say "No Wine was found. The game is a Windows program that draws with Direct3D 12, and runs through one:"
    if [[ $arch == arm64 ]]; then
        echo "  - Apple's Game Porting Toolkit, or CrossOver: both draw Direct3D 12 with Metal (D3DMetal)."
    else
        echo "  - WineHQ's build (brew install --cask wine-stable) or CrossOver: both draw Direct3D 12 through"
        echo "    Vulkan and MoltenVK on an Intel Mac, which may not have everything the game asks for."
    fi
    echo "The launcher finds it by itself, or takes its path in Settings > General > Runner."
fi
printf '\n\033[32mReady.\033[0m\n'
