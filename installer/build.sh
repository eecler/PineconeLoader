#!/bin/sh
set -eu

if [ "$#" -lt 2 ] || [ "$#" -gt 3 ]; then
    echo "Usage: $0 <PineconeLoader payload directory> <output directory> [arm64|x86_64|universal]" >&2
    exit 64
fi

architecture=$(/usr/bin/uname -m)
if [ "$#" -eq 3 ]; then
    architecture=$3
fi
case "$architecture" in
    arm64|x86_64|universal) ;;
    *) echo "Unsupported installer architecture: $architecture" >&2; exit 64 ;;
esac

source_dir=$(CDPATH="" cd -- "$(dirname -- "$0")" && pwd)
payload=$(CDPATH="" cd -- "$1" && pwd)
mkdir -p "$2"
output=$(CDPATH="" cd -- "$2" && pwd)
app_name="PineconeLoader.app"
if [ -e "$output/$app_name" ]; then
    echo "Choose an output directory without $app_name." >&2
    exit 1
fi

for file in launch.sh libdoorstop.dylib core/Mgt2.Loader.dll core/Mgt2.Api.dll core/0Harmony.dll; do
    if [ ! -f "$payload/$file" ] || [ -L "$payload/$file" ]; then
        echo "Missing required payload file $file." >&2
        exit 1
    fi
done

stage=$(mktemp -d "$output/.mgt2-installer.XXXXXX")
trap 'rm -rf "$stage"' EXIT
app="$stage/$app_name"
resources="$app/Contents/Resources/PineconeLoader"
mkdir -p "$app/Contents/MacOS" "$resources"
cp "$source_dir/Info.plist" "$app/Contents/Info.plist"
cp "$source_dir/../assets/PineconeLoader.icns" "$app/Contents/Resources/PineconeLoader.icns"
for item in launch.sh libdoorstop.dylib core licenses; do
    if [ -e "$payload/$item" ]; then
        /usr/bin/ditto "$payload/$item" "$resources/$item"
    fi
done
chmod 755 "$resources/launch.sh"

build_slice() {
    xcrun swiftc -O -module-cache-path "$stage/module-cache" -target "$1-apple-macos14.0" \
        "$source_dir/InstallerApp.swift" "$source_dir/Releases.swift" "$source_dir/InstallerCore.swift" "$source_dir/SteamVdf.swift" \
        -o "$2"
}
if [ "$architecture" = universal ]; then
    build_slice arm64 "$stage/PineconeLoader-arm64"
    build_slice x86_64 "$stage/PineconeLoader-x86_64"
    xcrun lipo -create "$stage/PineconeLoader-arm64" "$stage/PineconeLoader-x86_64" -output "$app/Contents/MacOS/PineconeLoader"
else
    build_slice "$architecture" "$app/Contents/MacOS/PineconeLoader"
fi
/usr/bin/codesign --sign - "$app"
/usr/bin/codesign --verify --strict "$app"
mv "$app" "$output/"
printf '%s\n' "$output/$app_name"
