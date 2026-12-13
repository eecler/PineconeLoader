**English** | [Русский](verification.ru.md)

# PineconeLoader 0.1.0 verification

## Steam on macOS

The in-game test ran on Apple M4 with MGT2 `BUILD REL-2025.04.08A`. Steam launched the game using a test copy of the wrapper with a disposable Unity home directory. The test checked `Application.persistentDataPath` before running and stopped if the path did not match. Test profiles and diagnostic mods are excluded from the packages.

| Check | Observed result |
| --- | --- |
| Startup | UnityDoorstop loaded the managed assembly in Mono. The Mods menu appeared in `scene01` |
| Mods and dependencies | Three samples loaded. A deliberate exception in a test mod's OnLoad stopped that mod and blocked its dependent. The others continued running |
| Game content | A fresh single-player world had 304 topics, up from 303. Orbital Botany was available. The SDK returned 19 genres and an employee list |
| Events and patches | Income and end-of-week events fired. At a 1.5 multiplier, a 2-point Work call produced 3 quality points. Remaining work decreased from 40 to 39 |
| Saving and loading | Test slot 16 stored mod state and the topic pack. Reloading through the game menu restored the topic, JSON state and one tracked week |
| Missing topic | With Orbital Botany disabled, attempting to load slot 16 displayed the missing topic ID and stopped the load |
| Safe mode | After enabling safe mode in Mods and restarting, the loader found six packages without executing their code |
| Rollback | The test installation was removed, the Steam launch option was restored and SHA-256 hashes matched for all 17 original saves and both managed game DLLs |

An early run failed because the loader reopened a save while the game held an exclusive file handle. The LoadThemes hook now uses the game's active ES3Reader. The full save and reload test passed after this change.

## Scope

The in-game test used the runtime built from the release sources in a working directory that still had its original name. Published binaries omit local debug paths. Temporary Steam libraries were used to test installation, reinstallation, settings preservation, collision handling and rollback. Update checks covered valid and corrupted archives.

The Windows and Linux installers target x86-64. PE detection, Steam configuration and file restoration were tested on fixtures. Both platforms still need in-game checks covering Steam startup, Unity Mono, Harmony, Russian localization, save handling and relaunch. Linux uses the Windows build through Proton. The [Steam depot list](https://steamdb.info/app/1342330/depots/) has no separate Linux build.

JSON packs currently add topics. New genres, engines and platforms require dedicated adapters and checks of the dependent tables. Multiplayer with mods has not been tested.

## Live release checks

The public GitHub API returned v0.1.0. The update clients, tested with an earlier version number and temporary output folders on macOS, downloaded the Windows, Linux and macOS packages. All three matched the published SHA-256 values. The macOS client also confirmed that v0.1.0 does not offer itself as an upgrade.
