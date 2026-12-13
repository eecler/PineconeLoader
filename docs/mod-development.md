**English** | [Русский](mod-development.ru.md)

# Developing mods for MGT2

## Build and install

Mods and the SDK target `netstandard2.1`. PineconeLoader supports `BUILD REL-2025.04.08A`. On macOS it verifies the SHA-256 hash of the installed `Assembly-CSharp.dll`. The experimental Windows and Proton adapter checks the Unity version and `mainScript.buildVersion`. Use the build labels shown in the game’s main menu for `GameVersions`. Steam’s numeric Build ID belongs to a different versioning system.

If you downloaded the SDK archive, open the `SDK` directory and run `dotnet build templates/CSharpMod -c Release -p:Mgt2SdkPath="$PWD/Mgt2.Api.dll"` in Bash or PowerShell.

If you cloned the repository, build the SDK and [CSharpMod template](https://github.com/eecler/PineconeLoader/tree/main/templates/CSharpMod) from the repository root.

```sh
dotnet build src/Mgt2.Api -c Release
dotnet build templates/CSharpMod -c Release \
  -p:Mgt2SdkPath="$PWD/src/Mgt2.Api/bin/Release/netstandard2.1/Mgt2.Api.dll"
```

Copy `CSharpMod.dll` and `manifest.json` from `templates/CSharpMod/bin/Release/netstandard2.1` to a new `PineconeLoader/Mods/CSharpMod` directory. On macOS, the installer places `PineconeLoader` beside the game’s `.app` bundle. Launch the game through Steam and choose **Mods → C# Starter → Write game info to log**. Click **Logs** to open `loader.log`.

To create your own mod, copy the template and change `Id`, `Name`, `Author`, `Description`, `Type`, and the assembly name. Set `Type` to the fully qualified name of a public class that inherits from `Mgt2.Api.Mod` and has a public parameterless constructor. Set `Entry` to the DLL path relative to your mod directory.

Package your DLL, manifest, and any files your mod needs. PineconeLoader supplies `Mgt2.Api.dll`. Set `Private="false"` on references to game DLLs to keep them out of your build output.

### Manifest fields

| Field | Purpose |
| --- | --- |
| `Id` | A unique, stable identifier of up to 80 characters. Use lowercase ASCII letters, digits, `.`, `_`, and `-`. Start with a letter or digit. |
| `Name`, `Author`, `Description`, `Version` | Metadata shown in the menu. Use a numeric version such as `1.2.0`. |
| `GameVersions` | Supported game build labels. |
| `Entry`, `Type` | The C# entry point. |
| `Content` | Relative path to a JSON topic pack. A mod can supply both `Content` and a C# entry point. |
| `Dependencies`, `Incompatibilities` | Arrays of objects with an `Id` and optional version bounds. `MinVersion` is inclusive and `BeforeVersion` is exclusive. Dependencies load before your mod. |
| `Settings` | An array of objects with `Key`, `Label`, `Kind`, and `Default`. Supported kinds are `text`, `bool`, `int`, and `float`. Store values as strings and use a decimal point for fractions. |

```json
{
  "Dependencies": [{ "Id": "author.shared-rules", "MinVersion": "1.2", "BeforeVersion": "2.0" }],
  "Settings": [{ "Key": "enabled", "Label": "Enable rule", "Kind": "bool", "Default": "true" }]
}
```

Both `Entry` and `Content` must resolve to files inside the mod directory. Changing `Id` changes the keys for settings and save data, as well as the fully qualified IDs of your topics.

## Events and game data

| `Mod` method | When it runs |
| --- | --- |
| `OnLoad(IModContext)` | During mod initialization. Keep the context and register menu actions and patches here. |
| `OnWorldReady(IGameApi, bool loadedFromSave)` | When single-player world data becomes available. Reset state from the previous world each time. If the game loaded a save, restore your mod’s data for that slot. |
| `OnWeekCompleted(GameDate)` | After the game finishes its weekly calculations. The argument gives the date of the completed week. |
| `OnTransaction(Transaction)` | After `Pay` or `Earn`. The transaction includes the amount, category, resulting balance, and direction. |
| `OnRelease(Release)` | When a game goes on sale. The event includes the game, developer, and publisher IDs and the final review score. |
| `OnSaving(int slot)`, `OnSaved(int slot)` | Before the game writes a save and after a successful write. Call `SetSaveData` in `OnSaving`. |
| `OnUnload()` | During a normal shutdown or when the loader stops your mod after an error. |

`IGameApi` exposes the date, cash balance, player’s company ID, genre and topic names, and lists of games, companies, employees, platforms, and engines. Collections are snapshots. Wait for `OnWorldReady` or check `IsWorldReady` before calling methods that require a world.

`GetGameText(int index)` reads a string in the game’s current language. Use `LanguageIndex` to select your own translations, such as `0` for English or `9` for Russian. `Notify(message)` posts to the game’s news feed.

`IModContext.GetSetting(key)` returns the value selected in Mods or its default. If you cache it, refresh it in `OnWorldReady` at the start of each session. `Log(message)` writes a line tagged with your mod ID to `loader.log`. `RegisterMenuAction(id, label, callback)` adds a button to your mod’s settings. Its callback must work from the main menu with no world loaded.

`SetSaveData(json)` stores JSON in a dedicated Easy Save 3 field in the same save slot. Entries are keyed by mod `Id` and limited to 256,000 characters each. `GetSaveData()` returns the previous entry when a slot loads. `SetSaveData(null)` removes your entry on the next save. For complex data, include a schema version and support older formats.

### Runtime patches

Resolve the target method’s exact signature on the supported build. `IModContext.Patch` accepts the target `MethodBase` and a static prefix or postfix that follows Harmony’s parameter conventions. PineconeLoader uses your `Id` to identify patch ownership and removes your patches when the mod stops. You can use this API without referencing Harmony directly.

The loader catches exceptions in individual `Mod` callbacks. A patch runs inside the game method itself, so check the game mode, object state, and input values in your patch.

## Examples

Build both C# examples from the repository root. Set `GameManaged` to the `Managed` directory of your game installation or test copy.

```sh
managed="$HOME/Library/Application Support/Steam/steamapps/common/Mad Games Tycoon 2/Mad Games Tycoon 2.app/Contents/Resources/Data/Managed"
dotnet build samples/CSharp/WeeklyMilestones -c Release
dotnet build samples/CSharp/DevelopmentQuality -c Release -p:GameManaged="$managed"
```

| Example | What to check in a separate test game |
| --- | --- |
| [Weekly Milestones](https://github.com/eecler/PineconeLoader/tree/main/samples/CSharp/WeeklyMilestones) | Enable the mod, set the interval to `1`, and click **Write milestone status to log**. Start a single-player game, wait one week, and check the notification and log. Save to a test slot, then reload it. Compare `trackedWeeks` in the save and load log entries and wait for the next milestone. |
| [Development Quality](https://github.com/eecler/PineconeLoader/tree/main/samples/CSharp/DevelopmentQuality) | Set the multiplier to `2.0` before entering a single-player test game. The mod scales gameplay, graphics, sound, and technology points earned while developing features for your own games. Check the active value in the log. Compare point gains at `1.0` and `2.0` under the same conditions. Work duration, bugs, hype, and contracts follow the game’s usual rules. |
| [Orbital Botany](https://github.com/eecler/PineconeLoader/tree/main/samples/OrbitalBotany) | Copy the entire folder into `Mods`. Start a single-player game and find **Orbital Botany** in the development topic list. Select it for a project, save to a test slot, then reload and verify the topic. |

### JSON topic packs

`OrbitalBotany` demonstrates the current data-driven format for single-player topics and translations. The file referenced by `Content` contains a `Topics` array. Each topic requires a stable `Id`, an English name in `Names.EN`, and a `FitsGenres` array of existing genre IDs from 0 to 18.

Add translations for other supported languages to `Names`. Missing translations fall back to English. `MarketGroup` accepts values from 0 to 5. `InitiallyResearched` controls whether the topic is available when a new game starts. Loading a save with custom topics requires the same set of stable topic IDs.
