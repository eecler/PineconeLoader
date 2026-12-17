**English** | [Русский](README.ru.md)

<img src="assets/PineconeLoader.png" alt="PineconeLoader" width="100">

# PineconeLoader 0.2.0-beta.2

Beta.2 adds client commands and local slot data. Gameplay results below refer to beta.1. Use the same version on every computer.

A mod loader and in-game mod manager for **Mad Games Tycoon 2** on Steam. Manage C# mods and JSON content packs, adjust settings, inspect dependencies and start in safe mode from the **Mods** menu. The installer includes the runtime dependencies.

## Multiplayer beta

1. Back up saves on every computer. Start a new game in a separate slot for the first test.
2. Use the same beta and identical copies of synchronized mods from one archive. Match their settings and restart MGT2. **Mods** shows each package’s mode. Disable single-player-only mods. Local mods may differ.
3. Host and join a lobby as usual. On a mismatch, check the indicated package, files and settings. Compare the `[multiplayer] Profile` values in each player's log. PineconeLoader never downloads mods.
4. Keep each player's own save files and the original mod setup. Changes to the loader version, synchronized files or settings can prevent a multiplayer slot from loading.

Tested with two MGT2 instances on macOS over a local Mirror transport. Joining through two Steam accounts is still unverified. [Test results](docs/verification.md)

## Downloads

| Platform | Installer | Status |
| --- | --- | --- |
| macOS 14+, Apple Silicon and Intel | [PineconeLoader.app](https://github.com/eecler/PineconeLoader/releases/download/v0.2.0-beta.2/PineconeLoader-macOS.zip) | Universal build. Tested in-game on Apple Silicon with Rosetta |
| Linux x86-64, Steam Proton | [PineconeLoader-Linux](https://github.com/eecler/PineconeLoader/releases/download/v0.2.0-beta.2/PineconeLoader-Linux.tar.gz) | Experimental. In-game testing pending |
| Windows x64 | [PineconeLoader.exe](https://github.com/eecler/PineconeLoader/releases/download/v0.2.0-beta.2/PineconeLoader-Windows.zip) | Experimental. In-game testing pending |

[All releases](https://github.com/eecler/PineconeLoader/releases) · [Sample mods](https://github.com/eecler/PineconeLoader/releases/download/v0.2.0-beta.2/PineconeLoader-Samples.zip) · [SDK and C# template](https://github.com/eecler/PineconeLoader/releases/download/v0.2.0-beta.2/PineconeLoader-SDK.zip)

The supported game version is `BUILD REL-2025.04.08A`, Steam build `20855306`. The macOS app has an ad hoc signature and has not been notarized by Apple. The Windows app is unsigned. Your operating system may show a warning on first launch.

## Install

1. Launch MGT2 through Steam once. On Linux, run the [Windows build](https://steamdb.info/app/1342330/depots/) with Proton. Quit the game and exit Steam completely.
2. Extract the archive and open PineconeLoader. On Linux, allow execution in the file properties if necessary. The installer opens a native window on macOS and a local page in your browser on Linux and Windows. Linux needs a desktop with `xdg-open`.
3. Check the detected game folder, choose **Install**, then **Open Mods**. Copy the individual mod folders from the sample archive into this directory. Each folder should contain its own `manifest.json`.
4. Start the game through Steam and select **Mods**. Choose a mod to see its description, dependencies, status, errors and settings. After enabling or disabling mods, choose **Restart** on macOS. On Windows and Linux, choose **Save & quit** and relaunch the game through Steam.

Start a fresh game to try the samples. **Northstar** in the Content API build adds a genre, topic, company, platform, technologies and hardware. **Orbital Botany** adds a localized topic. **Development Quality** adjusts quality points for games developed by your company. It defaults to a multiplier of 1. **Weekly Milestones** counts weeks, posts notifications and adds a menu action.

### Saves and troubleshooting

Back up your saves first. Start a new game for new catalog entries. Keep the original IDs of custom content in existing saves. If a pack is missing, PineconeLoader blocks loading and identifies the missing entry. Restore the pack and restart the game. Removing the loader also removes this protection. Keep separate slots for unmodded games.

Turn on **Safe mode** and restart to diagnose problems. PineconeLoader also enters safe mode after an interrupted mod initialization. Choose **Logs** to open `PineconeLoader/loader.log`. Only install C# mods from trusted sources. They run with the same permissions as the game. The loader can catch callback exceptions, but a mod can still crash the game.

### Updates and removal

The installer checks the latest stable GitHub release when opened. Choose **Download**, extract the verified archive, open the new version and select **Reinstall**. The installer checks the package size and SHA-256 against GitHub release metadata and leaves installation to you. Local installation also works offline.

To uninstall, quit the game and Steam, open PineconeLoader and choose **Remove** or **Uninstall**. Mods and settings remain in the `PineconeLoader` folder next to the game. The original game DLLs stay untouched. On macOS and Linux, the installer restores the game's Steam launch option. Windows and Proton use UnityDoorstop's `winhttp.dll` and `doorstop_config.ini`. If another loader owns those files, remove it with its own uninstaller first.

## Development

- [Game architecture](docs/game-map.md) and [verification results](docs/verification.md)
- [SDK, events and manifest reference](docs/mod-development.md)
- [C# template](templates/CSharpMod), [C# examples](samples/CSharp) and [Content API example](samples/Northstar/content.json)
- [macOS installer](installer/README.md)

Building all packages on macOS requires a local game installation, the .NET SDK, Xcode Command Line Tools, Go 1.23+ and MinGW-w64 windres. Start with a clean `dist` directory. For a custom Steam library, pass the path to the game app to `package.sh` and its Managed directory to `sdk.sh`.

```sh
./scripts/package.sh
./installer/test.sh
./installer/build.sh dist/PineconeLoader dist universal
ditto -c -k --norsrc --keepParent dist/PineconeLoader.app dist/PineconeLoader-macOS.zip
./scripts/portable.sh
./scripts/sdk.sh
```

Run `cd portable && go test ./...` to test the Windows and Proton installers without game files. The `portable.sh` script also tests the local HTTP interface and embeds the runtime in each executable.

### Components

Packages include [UnityDoorstop 4.6.0](https://github.com/NeighTools/UnityDoorstop/tree/v4.6.0) ([source](https://github.com/NeighTools/UnityDoorstop/archive/refs/tags/v4.6.0.zip), LGPL 2.1) and [Harmony 2.4.3](https://github.com/pardeike/Harmony) (MIT). See the installed `licenses` directory. BepInEx and MelonLoader are not required. PineconeLoader is an independent community project. No game assemblies or assets are distributed.
