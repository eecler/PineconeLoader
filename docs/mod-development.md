**English** | [Русский](mod-development.ru.md)

# Developing mods for MGT2

## Build and install

Mods and the SDK target `netstandard2.1`. PineconeLoader supports `BUILD REL-2025.04.08A`. On macOS it verifies the SHA-256 hash of the installed `Assembly-CSharp.dll`. The experimental Windows and Proton adapter checks the Unity version and `mainScript.buildVersion`. Use the build labels shown in the game’s main menu for `GameVersions`. Steam’s numeric Build ID belongs to a different versioning system.

If you downloaded the SDK archive, open the `SDK` directory and run `dotnet build templates/CSharpMod -c Release -p:Mgt2SdkPath="$PWD/Mgt2.Api.dll"` in Bash or PowerShell.

If you cloned the repository, build the SDK and [CSharpMod template](https://github.com/eecler/PineconeLoader/tree/v0.2.0-beta.2/templates/CSharpMod) from the repository root.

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
| `Multiplayer` | `SinglePlayer`, `Client` or `Synchronized`. Values are case sensitive. |
| `Content` | Relative path to a JSON content pack. A mod can supply both `Content` and a C# entry point. |
| `Dependencies`, `Incompatibilities` | Arrays of objects with an `Id` and optional version bounds. `MinVersion` is inclusive and `BeforeVersion` is exclusive. Dependencies load before your mod. |
| `Settings` | An array of objects with `Key`, `Label`, `Kind`, and `Default`. Supported kinds are `text`, `bool`, `int`, and `float`. Store values as strings and use a decimal point for fractions. |

```json
{
  "Dependencies": [{ "Id": "author.shared-rules", "MinVersion": "1.2", "BeforeVersion": "2.0" }],
  "Settings": [{ "Key": "enabled", "Label": "Enable rule", "Kind": "bool", "Default": "true" }]
}
```

Both `Entry` and `Content` must resolve to files inside the mod directory. Changing `Id` changes the keys for settings and save data, as well as the fully qualified IDs of your content entries.

## Multiplayer in 0.2.0-beta.2

Synchronized mods can call ((ICommandContext)context).Request(command) after world load. The host receives OnCommand(company, command) with the connection’s company ID. Validate permissions, arguments and duplicates. Excess requests are dropped beyond 160 characters or 12 requests per second per remote connection across mods. AppliedBalance and LocalCheckpoint (up to 256,000 characters) persist locally per slot. Publish shared state via SetSaveData.

* `SinglePlayer` is the default for any package with `Entry`. Players must disable it and restart before hosting or joining.
* `Client` is for local UI or notifications. It cannot ship content. State stays local. Authors must keep simulation changes out of these mods.
* `Synchronized` is the default for JSON-only packs. For C# add `"Multiplayer": "Synchronized"` to the manifest. All dependencies must be synchronized.

Before assigning a player ID, the loader compares loader version, game build, load order, content IDs, mod versions, settings and SHA-256 hashes of the manifest, `Entry` and `Content`. Even JSON whitespace matters. Steam receives the aggregate hash and a short list of IDs and versions. Other files are outside the comparison. This check cannot guarantee trustworthy mod behavior.

Events run locally. Advance shared counters only when `!game.IsMultiplayer || game.IsHost`. In multiplayer only the host can call `SetSaveData(json)` for a synchronized mod. Each change is sent to clients. The limit is 32 KiB of UTF-8 per mod. Pass `null` to remove the entry. Never send secrets. Clients read initial data with `GetSaveData()` in `OnWorldReady` and receive later changes through `OnSharedStateChanged(string? json)`. Each peer keeps its own ES3 files. Host state takes precedence on reload.

See [Weekly Milestones](https://github.com/eecler/PineconeLoader/tree/v0.2.0-beta.2/samples/CSharp/WeeklyMilestones). Arbitrary C# fields and Harmony side effects require coordination by the mod author. A synchronized callback failure stops the local network session.

## Events and game data

| `Mod` method | When it runs |
| --- | --- |
| `OnLoad(IModContext)` | During mod initialization. Keep the context and register menu actions and patches here. |
| `OnWorldReady(IGameApi, bool loadedFromSave)` | When world data becomes available. Reset state from the previous world each time. If the game loaded a save, restore your mod’s data for that slot. |
| `OnWeekCompleted(GameDate)` | After the game finishes its weekly calculations. The argument gives the date of the completed week. |
| `OnTransaction(Transaction)` | After `Pay` or `Earn`. The transaction includes the amount, category, resulting balance, and direction. |
| `OnRelease(Release)` | When a game goes on sale. The event includes the game, developer, and publisher IDs and the final review score. |
| `OnSaving(int slot)`, `OnSaved(int slot)` | Before the game writes a save and after a successful write. Respect the multiplayer write rules below. |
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
| [Weekly Milestones](https://github.com/eecler/PineconeLoader/tree/v0.2.0-beta.2/samples/CSharp/WeeklyMilestones) | Enable the mod, set the interval to `1`, and click **Write milestone status to log**. Start a single-player game, wait one week, and check the notification and log. Save to a test slot, then reload it. Compare `trackedWeeks` in the save and load log entries and wait for the next milestone. |
| [Development Quality](https://github.com/eecler/PineconeLoader/tree/v0.2.0-beta.2/samples/CSharp/DevelopmentQuality) | Set the multiplier to `2.0` before entering a single-player test game. The mod scales gameplay, graphics, sound, and technology points earned while developing features for your own games. Check the active value in the log. Compare point gains at `1.0` and `2.0` under the same conditions. Work duration, bugs, hype, and contracts follow the game’s usual rules. |
| [Orbital Botany](https://github.com/eecler/PineconeLoader/tree/v0.2.0-beta.2/samples/OrbitalBotany) | Copy the entire folder into `Mods`. Start a single-player game and find **Orbital Botany** in the development topic list. Select it for a project, save to a test slot, then reload and verify the topic. |

## Content API

Copy `samples/Northstar` to `PineconeLoader/Mods`. The SDK includes this example under `templates/Northstar`. To create your own pack, change `Id`, `Name`, `Author` and `Description` in `manifest.json`. Set `"Content": "content.json"` to load a file in the mod folder. Keep only the arrays you need. A JSON pack requires no DLL.

This example adds a genre and a compatible topic.

```json
{
  "Genres": [
    { "Id": "trek", "Names": { "EN": "Trekking", "RU": "Поход" }, "Date": "1976-01", "BaseGenre": 4 }
  ],
  "Topics": [
    { "Id": "glaciers", "Names": { "EN": "Glaciers", "RU": "Ледники" }, "FitsGenres": ["trek", 4], "InitiallyResearched": true }
  ]
}
```

### IDs and fields

- Each entry needs a stable `Id` and `Names.EN`. IDs use lowercase ASCII letters, digits, dots, hyphens and underscores. Start with a letter or digit. IDs must be unique within each array in one pack.
- Integer references point to stock genres (0–18), companies (0–99) or gameplay features (0–74). A string points to an `Id` in the same pack. Forward references work, so a platform can reference a company declared later in the file. References to other packs are unsupported.
- All entries except topics require a `Date` in `YYYY-MM` format beginning with `1976-01`. Companies and platforms accept a later `EndDate`. Other dated entries accept localized `Descriptions` and `ResearchPoints` from 0 to 10,000,000.
- Dated entries except companies accept `Price` and `DevCosts` from 0 to 500,000,000. Prices, costs and research points default to zero. `Icon` selects an existing PNG filename in the game's corresponding icon folder. Companies use a numeric `Logo`. The format does not import image files.
- Use integers for numbers and `true` or `false` for flags. Unknown fields, duplicate IDs and unresolved references reject the entire pack. Check the Mods menu and `loader.log` for details.

| Array | Additional required fields | Options |
| --- | --- | --- |
| `Topics` | — | `FitsGenres`, `MarketGroup` 0–5 and `InitiallyResearched`. Existing Orbital Botany packs still work. |
| `Genres` | `BaseGenre` 0–18 | Inherits screenshots and compatibility with built-in topics and gameplay features. `Combinations` lists suitable subgenres. All target groups are enabled. |
| `Platforms` | `Manufacturers.EN`, `Type` 0–4, `TechLevel` 1–9, `Units` 1–500,000,000 | `Company` sets ownership. Also accepts `Complexity` 0–2, `Internet`, `RequiresFeature`, `RequiresFeature2`. Types in order are computer, stationary console, handheld, smartphone and arcade. |
| `Companies` | — | `Developer` and `Publisher` default to true. Also accepts `Genre`, `Logo` 1–196, `Market` 0–100, `Share` 1–100, `Speed` 0–10, `Country` 0–15 and `Value` 1–1,000,000,000. |
| `EngineFeatures` | `Type` 0–3, `TechLevel` 1–9 | `Points`. Types in order are graphics, sound, AI and physics. |
| `GameplayFeatures` | `Type` 0–6 | Adds gameplay, controls and multiplayer to the previous type list. Accepts `Points`, nonoverlapping `GoodGenres` and `BadGenres`, plus `Internet`, `NoArcade` and `NoMobile`. |
| `Hardware` | `Type` 0–9 from Hardware.txt, `TechLevel` 1–9 | `RequiresFeature` and `RequiresFeature2` reference gameplay features. Enable at most one of `StationaryOnly` and `HandheldOnly`. |
| `HardwareFeatures` | `Quality` 1–100 | `Internet` and the same console restrictions. |

For genres, `Priorities` contains four weights from 0 to 100 for gameplay, graphics, sound and controls, totaling 100. `Focus` contains eight values from 0 to 10 totaling 40. `Alignment` contains three values from 0 to 10. `PlatformFit` contains five percentages in platform type order. For both technology arrays, `Points` contains four values from 0 to 1,000,000 for gameplay, graphics, sound and technology. All these arrays are optional.

Genres, technologies and hardware accept `EN GE TU CH FR ES KO PB HU RU CT PL CZ AR IT JA UA TH`. Topics also accept `RO LA`. MGT2 reads company names in `EN GE TU CH FR JA UA TH`. Platforms and manufacturers additionally accept `HU PL`. The Russian interface displays English company and platform names. Keep new catalog text free of control characters, line breaks, square and angle brackets and `//`.

### Saves and compatibility

Restart the game and start a **new game**. Pinecone passes extra records to the native readers in memory. Use stock game tables with the original ID sets. Switching between multiplayer and single-player after opening game setup may require a restart.

MGT2 saves the catalogs in the slot. Existing worlds retain their original entries and order. Topic-only packs can still extend older worlds. Keep all required packs and IDs installed. Pinecone blocks loading if a required entry disappears and identifies the missing ID. To run the standalone tests in this repository, use `dotnet run --project tests/Content -c Release` with .NET SDK 10.
