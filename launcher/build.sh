#!/usr/bin/env bash
# Builds Project Neptune VI, the player's launcher, on Linux and on macOS.
# Linux:
#   ./build.sh            a quick build that needs .NET 8 installed
#   ./build.sh --release  Native AOT, one native executable (needs clang and zlib headers)
# macOS (needs the .NET 8 SDK and the Xcode command line tools):
#   ./build.sh            Native AOT, as an app: dist/ProjectNeptuneVI-osx-<arch>/Project Neptune VI.app
#   ./build.sh --release  that app, and dist/ProjectNeptuneVI-macos-<arch>.zip of it
#   --runner <victory.exe>  puts that game build inside the app (with the release.json beside it, if any),
#                           so the app is a whole release on its own
set -euo pipefail
cd -- "$(dirname -- "$0")"
usage() { printf 'Usage: %s [--release] [--runner <victory.exe>]\n' "$0" >&2; exit 2; }
release=0
runner=
while (($#)); do
    case "$1" in
        --release) release=1 ;;
        --runner) (($# > 1)) || usage; runner=$2; shift ;;
        *) usage ;;
    esac
    shift
done
name=ProjectNeptuneVI

# ---- macOS: the program, its page and an icon made from the logo, as "Project Neptune VI.app" ----
if [[ $(uname -s) == Darwin ]]; then
    case "$(uname -m)" in
        arm64) arch=arm64 ;;
        x86_64) arch=x64 ;;
        *) printf 'Unsupported Mac architecture: %s\n' "$(uname -m)" >&2; exit 1 ;;
    esac
    if [[ -n $runner && ! -f $runner ]]; then printf 'No victory.exe at %s\n' "$runner" >&2; exit 1; fi
    rid=osx-$arch
    stage="obj/publish-$rid"
    app="dist/$name-$rid/Project Neptune VI.app"
    dotnet publish Neptune.csproj -c Release -r "$rid" -o "$stage"

    rm -rf -- "$app"
    mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"
    cp "$stage/$name" "$app/Contents/MacOS/$name"
    cp -R "$stage/ui" "$app/Contents/Resources/ui"
    cp "$stage/neptune.ico" "$app/Contents/Resources/neptune.ico"
    if [[ -d $stage/saves ]]; then cp -R "$stage/saves" "$app/Contents/Resources/saves"; fi
    if [[ -n $runner ]]; then
        cp "$runner" "$app/Contents/Resources/victory.exe"
        info="$(dirname -- "$runner")/release.json"
        if [[ -f $info ]]; then cp "$info" "$app/Contents/Resources/release.json"; fi
    fi

    # the icon: the logo drawn at the sizes macOS asks for (nothing but the SVG is kept in the repository)
    icons="obj/neptune.iconset"
    mkdir -p "$icons"
    made=1
    for size in 16 32 128 256 512; do
        sips -s format png -z "$size" "$size" ui/neptune-vi-icon.svg --out "$icons/icon_${size}x${size}.png" >/dev/null 2>&1 || made=0
        sips -s format png -z "$((size * 2))" "$((size * 2))" ui/neptune-vi-icon.svg --out "$icons/icon_${size}x${size}@2x.png" >/dev/null 2>&1 || made=0
    done
    if [[ $made == 1 ]] && iconutil -c icns -o "$app/Contents/Resources/neptune.icns" "$icons" 2>/dev/null; then :; else
        echo "The app's icon could not be made here (sips, iconutil): the app sets its icon when it runs."
    fi

    version=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' Neptune.csproj | head -n 1)
    cat > "$app/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
    <key>CFBundleName</key><string>Project Neptune VI</string>
    <key>CFBundleDisplayName</key><string>Project Neptune VI</string>
    <key>CFBundleIdentifier</key><string>org.projectneptune.vi</string>
    <key>CFBundleExecutable</key><string>$name</string>
    <key>CFBundleIconFile</key><string>neptune</string>
    <key>CFBundlePackageType</key><string>APPL</string>
    <key>CFBundleShortVersionString</key><string>${version:-0.1.0}</string>
    <key>CFBundleVersion</key><string>${version:-0.1.0}</string>
    <key>LSMinimumSystemVersion</key><string>12.0</string>
    <key>LSApplicationCategoryType</key><string>public.app-category.games</string>
    <key>NSHighResolutionCapable</key><true/>
    <key>NSPrincipalClass</key><string>NSApplication</string>
</dict>
</plist>
PLIST
    # signed for this Mac only (no developer identity): Apple silicon runs nothing unsigned
    codesign --force --sign - "$app" >/dev/null 2>&1 || echo "codesign did not sign the app: it still runs on the Mac that built it."
    printf 'Built %s/%s\n' "$PWD" "$app"
    if [[ $release == 1 ]]; then
        zip="dist/$name-macos-$arch.zip"
        rm -f -- "$zip"
        ditto -c -k --keepParent "$app" "$zip"
        printf 'Built %s/%s\n' "$PWD" "$zip"
    fi
    exit 0
fi

# ---- Linux ----
if [[ -n $runner ]]; then usage; fi
case "$(uname -m)" in
    x86_64) rid=linux-x64 ;;
    aarch64) rid=linux-arm64 ;;
    *) printf 'Unsupported Linux architecture: %s\n' "$(uname -m)" >&2; exit 1 ;;
esac
if [[ $release == 0 ]]; then
    output="dist/$name-$rid"
    dotnet publish Neptune.csproj -c Release -r "$rid" --self-contained false -p:PublishAot=false -o "$output"
    printf 'Launch with ./%s/%s\n' "$output" "$name"
else
    output="dist/$name-$rid-native"
    dotnet publish Neptune.csproj -c Release -r "$rid" -o "$output"
    tar -czf "dist/$name-$rid.tar.gz" -C "$output" .
    printf 'Built dist/%s-%s.tar.gz\n' "$name" "$rid"
fi
