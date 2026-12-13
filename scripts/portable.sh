#!/bin/sh
# Cross-package both Windows-depot installers from the managed core built by package.sh.
set -eu
cd "$(dirname "$0")/.."
export GOCACHE="${GOCACHE:-$PWD/.research/go-cache}"
archive=.research/tools/doorstop-win.zip
mkdir -p .research/tools portable/payload dist
if [ ! -f "$archive" ]; then
    curl -fLsS https://github.com/NeighTools/UnityDoorstop/releases/download/v4.6.0/doorstop_win_release_4.6.0.zip -o "$archive"
fi
echo "d423e73e4a92cb168565ac53031f04082daa17133057e53c24343d580c260b25  $archive" | shasum -a 256 -c
unzip -oq "$archive" x64/winhttp.dll x86/winhttp.dll -d portable/payload
cp -R dist/PineconeLoader/core dist/PineconeLoader/licenses portable/payload/
cp portable/doorstop_config.ini portable/payload/
cp assets/PineconeLoader.png portable/payload/icon.png
cd portable
x86_64-w64-mingw32-windres -i icon.rc -O coff -o icon_windows_amd64.syso
go test -tags packaged ./...
go vet -tags packaged ./...
export GOARCH=amd64 CGO_ENABLED=0
GOOS=windows go build -tags packaged -buildvcs=false -trimpath -ldflags="-s -w -H windowsgui" -o ../dist/PineconeLoader.exe .
GOOS=linux go build -tags packaged -buildvcs=false -trimpath -ldflags="-s -w" -o ../dist/PineconeLoader-Linux .
cd ../dist
zip -X -j PineconeLoader-Windows.zip PineconeLoader.exe
COPYFILE_DISABLE=1 tar -czf PineconeLoader-Linux.tar.gz PineconeLoader-Linux
