**English** | [Русский](README.ru.md)

# PineconeLoader for Steam on macOS

1. Quit Mad Games Tycoon 2, then choose **Steam → Quit Steam**.
2. Open **PineconeLoader.app** and click **Install**. If you have multiple copies of the game, use **Browse** to select the one you play.
3. Click **Open Mods** and put each mod in its own subfolder.
4. Open Steam, select Mad Games Tycoon 2 in your library, and click **Play**.

To uninstall, quit the game and Steam, open PineconeLoader, and click **Remove**. The installer removes the loader and restores your launch options. Your mods, settings, and logs stay in the **PineconeLoader** folder next to the game. The game and its saves live outside that folder.

## Updates

On startup, the installer checks the [latest stable release](https://github.com/eecler/PineconeLoader/releases/latest) through the public GitHub API. Installation works offline. If an update is available, click **Download**. PineconeLoader checks the archive size and SHA-256 digest before saving it to Downloads. Unzip the archive, open the new app, and click **Reinstall**. Your mods and settings stay in place. The installer never runs downloads automatically.

Publish macOS builds as `PineconeLoader-macOS.zip` under a version tag such as `v0.1.0`. GitHub supplies both the archive and its SHA-256 value in the release asset’s `digest` field. This check verifies file integrity. It does not authenticate the developer’s signature.

## What changes

The installer creates a **PineconeLoader** folder beside **Mad Games Tycoon 2.app**. It finds Steam libraries through `libraryfolders.vdf`, reads the manifest for app ID `1342330`, and checks the selected app’s bundle ID and game files.

For the last active Steam account, the installer adds the absolute path to `launch.sh` to the game’s **Launch Options**. Steam passes the original command through `%command%`. Existing arguments are preserved. If another launcher already uses `%command%`, resolve that conflict in the game’s Steam properties first.

An owner-only local receipt stores the original launch options. Removal changes only this game’s entry and keeps any arguments you edited after `%command%`. Remove PineconeLoader before moving the game to another library or switching Steam accounts.

See [Steam’s launch options guide](https://help.steampowered.com/en/faqs/view/7D01-D2DD-D75E-2955) and the [Steam for Mac discussion of %command%](https://github.com/ValveSoftware/steam-for-linux/issues/5548).

## Build

The installer requires macOS 14 or later. Building it requires Xcode Command Line Tools. On Apple silicon, the game requires Rosetta because Steam ships an x86-64 Unity Player.

Build the loader first. The input directory must contain `launch.sh`, `libdoorstop.dylib`, `core/Mgt2.Loader.dll`, `core/Mgt2.Api.dll`, and `core/0Harmony.dll`. The script includes `licenses/` when present.

```sh
installer/build.sh dist/PineconeLoader dist
```

The script creates **dist/PineconeLoader.app** with an ad hoc signature. Apple has not notarized this build, so Gatekeeper may block it on first launch.

By default, the script targets the build machine’s architecture. Pass `arm64`, `x86_64`, or `universal` as the third argument to select a different target or build both architectures if your Xcode installation supports them.

## Test

```sh
installer/test.sh
```

The tests use a temporary directory. They cover external Steam libraries, account selection, installation and removal, mod and settings preservation, launcher conflicts, and rollback after a concurrent configuration change. Update tests check version ordering, reject corrupted downloads, and prevent overwriting an existing file.
