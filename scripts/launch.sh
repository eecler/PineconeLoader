#!/bin/sh
set -eu

root=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd -P)
if [ "$#" -eq 0 ]; then
    exec /usr/bin/open 'steam://run/1342330'
fi
game=$1
shift
case "$game" in
    /*.app) executable="$game/Contents/MacOS/Mad Games Tycoon 2" ;;
    /*.app/Contents/MacOS/Mad\ Games\ Tycoon\ 2) executable="$game" ;;
    ./*.app|*.app)
        executable="$(CDPATH= cd -- "$game" && pwd -P)/Contents/MacOS/Mad Games Tycoon 2" ;;
    *)
        printf '%s\n' "MGT2 Mod Loader: unexpected Steam executable '$game'." >&2
        exit 2 ;;
esac
if [ ! -x "$executable" ]; then
    printf '%s\n' "MGT2 Mod Loader: could not execute '$executable'." >&2
    exit 2
fi

steam_libraries=${DYLD_INSERT_LIBRARIES:-${STEAM_DYLD_INSERT_LIBRARIES:-}}
if [ ! -f "$root/libdoorstop.dylib" ] || [ ! -f "$root/core/Mgt2.Loader.dll" ] ||
   [ ! -f "$root/core/Mgt2.Api.dll" ] || [ ! -f "$root/core/0Harmony.dll" ]; then
    printf '%s\n' 'MGT2 Mod Loader: incomplete installation; starting the original game.' >&2
    if [ -n "$steam_libraries" ]; then
        exec /usr/bin/arch -x86_64 -e "DYLD_INSERT_LIBRARIES=$steam_libraries" "$executable" "$@"
    fi
    exec /usr/bin/arch -x86_64 "$executable" "$@"
fi

session=$(/usr/bin/mktemp -d "${TMPDIR:-/tmp}/mgt2-launch.XXXXXXXX")
export MGT2_RESTART_FILE="$session/restart"
export MGT2_LOADER_DIR="$root"
export DOORSTOP_ENABLED=1
export DOORSTOP_TARGET_ASSEMBLY="$root/core/Mgt2.Loader.dll"
if [ -n "${MGT2_TEST_PROFILE:-}" ]; then
    export CFFIXED_USER_HOME="$MGT2_TEST_PROFILE"
fi
insert="$root/libdoorstop.dylib"
if [ -n "$steam_libraries" ]; then
    insert="$insert:$steam_libraries"
fi

cleanup() {
    /bin/rm -f "$MGT2_RESTART_FILE"
    /bin/rmdir "$session"
}
trap cleanup EXIT

while :; do
    result=0
    /usr/bin/arch -x86_64 -e "DYLD_INSERT_LIBRARIES=$insert" "$executable" "$@" || result=$?
    if [ "$result" -ne 0 ] || [ ! -f "$MGT2_RESTART_FILE" ]; then
        exit "$result"
    fi
    /bin/rm -f "$MGT2_RESTART_FILE"
done
