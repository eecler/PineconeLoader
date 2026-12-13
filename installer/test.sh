#!/bin/sh
set -eu
source_dir=$(CDPATH="" cd -- "$(dirname -- "$0")" && pwd)
stage=$(mktemp -d "/tmp/mgt2-installer-tests.XXXXXX")
trap 'rm -rf "$stage"' EXIT
xcrun swiftc -module-cache-path "$stage/module-cache" \
    "$source_dir/Releases.swift" "$source_dir/InstallerCore.swift" "$source_dir/SteamVdf.swift" "$source_dir/InstallerTests.swift" \
    -o "$stage/InstallerTests"
"$stage/InstallerTests"
