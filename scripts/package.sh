#!/bin/sh
set -eu

root=$(CDPATH= cd -- "$(dirname -- "$0")/.." && pwd -P)
game=${1:-"$HOME/Library/Application Support/Steam/steamapps/common/Mad Games Tycoon 2/Mad Games Tycoon 2.app"}
managed="$game/Contents/Resources/Data/Managed"
tools="$root/.research/tools"
output="$root/dist/PineconeLoader"

if [ ! -f "$managed/Assembly-CSharp.dll" ]; then
    printf '%s\n' "Game files missing in $managed. Pass the path to the installed .app." >&2
    exit 2
fi

mkdir -p "$tools/doorstop" "$tools/harmony"
download() {
    local_url=$1
    local_file=$2
    local_digest=$3
    if [ ! -f "$local_file" ]; then
        /usr/bin/curl --fail --location --silent --show-error --output "$local_file.download" "$local_url"
        /bin/mv "$local_file.download" "$local_file"
    fi
    printf '%s  %s\n' "$local_digest" "$local_file" | /usr/bin/shasum -a 256 -c
}

download https://github.com/NeighTools/UnityDoorstop/releases/download/v4.6.0/doorstop_macos_release_4.6.0.zip \
    "$tools/doorstop-4.6.0.zip" 8282e8ec37abc81bbf736d12c315fdb78b0418654fb57be9e40858649953ccb7
download https://api.nuget.org/v3-flatcontainer/lib.harmony/2.4.3/lib.harmony.2.4.3.nupkg \
    "$tools/harmony/Lib.Harmony.2.4.3.nupkg" f07af11a0d62447e7e1b6e3fcf1e28fc75d9f8d1abf2d6ee79aabcdc4db43e88
/usr/bin/unzip -oq "$tools/doorstop-4.6.0.zip" -d "$tools/doorstop"
/usr/bin/unzip -oq "$tools/harmony/Lib.Harmony.2.4.3.nupkg" 'lib/net48/0Harmony.dll' LICENSE -d "$tools/harmony"
harmony="$tools/harmony/lib/net48/0Harmony.dll"

dotnet build "$root/src/Mgt2.Loader/Mgt2.Loader.csproj" -c Release \
    "-p:GameManaged=$managed" "-p:HarmonyPath=$harmony"

mkdir -p "$output/core" "$output/licenses"
/usr/bin/install -m 755 "$root/scripts/launch.sh" "$output/launch.sh"
/usr/bin/install -m 755 "$tools/doorstop/universal/libdoorstop.dylib" "$output/libdoorstop.dylib"
for name in Mgt2.Loader Mgt2.Api 0Harmony; do
    /usr/bin/install -m 644 "$root/src/Mgt2.Loader/bin/Release/netstandard2.1/$name.dll" "$output/core/$name.dll"
done
/usr/bin/install -m 644 "$tools/doorstop/LICENSE" "$output/licenses/UnityDoorstop.txt"
/usr/bin/install -m 644 "$tools/harmony/LICENSE" "$output/licenses/Harmony.txt"
printf '%s\n' "$output"
