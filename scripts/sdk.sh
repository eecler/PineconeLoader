#!/bin/sh
set -eu
cd "$(dirname "$0")/.."
managed=${1:-"$HOME/Library/Application Support/Steam/steamapps/common/Mad Games Tycoon 2/Mad Games Tycoon 2.app/Contents/Resources/Data/Managed"}
mkdir -p dist
output="$PWD/dist"
stage=$(mktemp -d "$output/.sdk-XXXXXX")
trap 'rm -rf "$stage"' EXIT
mkdir -p "$stage/SDK/templates/CSharpMod" "$stage/SDK/docs" "$stage/Mods"
cp dist/PineconeLoader/core/Mgt2.Api.dll "$stage/SDK/"
cp templates/CSharpMod/*.cs templates/CSharpMod/*.csproj templates/CSharpMod/manifest.json "$stage/SDK/templates/CSharpMod/"
cp docs/mod-development.md docs/mod-development.ru.md "$stage/SDK/docs/"
for sample in OrbitalBotany Northstar; do
    mkdir "$stage/Mods/$sample" "$stage/SDK/templates/$sample"
    cp samples/$sample/*.json "$stage/Mods/$sample/"
    cp samples/$sample/*.json "$stage/SDK/templates/$sample/"
done
for sample in DevelopmentQuality WeeklyMilestones; do
    project=samples/CSharp/$sample
    dotnet build "$project" -c Release -warnaserror "-p:GameManaged=$managed"
    mkdir "$stage/Mods/$sample"
    cp "$project/bin/Release/netstandard2.1/$sample.dll" "$project/manifest.json" "$stage/Mods/$sample/"
done
cd "$stage"
zip -qrX PineconeLoader-SDK.zip SDK
zip -qrX PineconeLoader-Samples.zip Mods
dotnet build SDK/templates/CSharpMod -c Release -warnaserror "-p:Mgt2SdkPath=$stage/SDK/Mgt2.Api.dll"
mv PineconeLoader-*.zip "$output/"
