**English** | [Русский](game-map.ru.md)

# Mad Games Tycoon 2 technical map

## Verified build

| Component | Finding | Evidence |
| --- | --- | --- |
| Steam | App `1342330`, build `20855306`, macOS depot `1342332`, manifest `3113609012931274532` | `appmanifest_1342330.acf` and the Steam verification log |
| Game version | `BUILD REL-2025.04.08A` | Serialized `mainScript.buildVersion` in `level2`, confirmed on screen in the running game |
| Unity | `2022.3.2f1` (`d74737c6db50`) | `Contents/Info.plist` and the `globalgamemanagers` header |
| Scripting backend | Unity Mono `6.13.0 (explicit/d801339b)` | Return value of `mono_get_runtime_build_info()` from `libmonobdwgc-2.0.dylib` |
| Native architecture | The game, UnityPlayer and Mono use Mach-O x86-64. Apple Silicon runs them through Rosetta. | `file`, `otool -L` and a successful launch through Steam |
| Code signature | Ad hoc, flag `0x2` | `codesign -dv`. The executable links to `UnityPlayer.dylib` via `@executable_path`. |
| Managed assemblies | ILSpy produced 973 C# files for `Assembly-CSharp` and 206 for `Assembly-CSharp-firstpass`. | ILSpy `10.1.0.8386`, local output in `.research/decompiled/` |

| File | SHA-256 |
| --- | --- |
| `Assembly-CSharp.dll` | `0e47b4877c5a75bc990a87b22a463edbef60a35f08ecd38179b7645f6ff83efa` |
| `Assembly-CSharp-firstpass.dll` | `e8712301bf88f771fb3151c8fc1862ec04a1d76ba7984a5bcc4d101710981030` |

Both assemblies report version `0.0.0.0` in their metadata. Compatibility checks should use the game version and assembly fingerprint. The serialized scene overrides the field initializer's default value of `BUILD 2020.08.22A`.

`firstpass` contains Easy Save 3, Vectrosity and helper classes. The game ships with A* Pathfinding, Newtonsoft.Json, Mirror and its FizzySteamworks, Telepathy and KCP transports, Steamworks.NET, Heathen Steamworks, HBAO, Unity Purchasing and Unity UI. Both `steam_api.bundle` and `unitypurchasing.bundle` include x86-64 and arm64 slices. The game process runs exclusively as x86-64 on macOS. Check the Windows depot separately to determine the Windows architecture. [Steam manifests](https://steamdb.info/patchnotes/20855306/)

## Startup, scenes and UI

- `awakeScene` loads `splash`, then `splashScript` switches to `scene01`. UnityPy `1.25.4` read the scene order from `BuildSettings` in `globalgamemanagers`. The list starts with `AwakeScene`, `splash` and `scene01`, followed by `sceneOffice3` through `sceneOffice8`.
- `mainScript.Start` calls `RenameOldSaves` and `FindScripts`. The latter retrieves services from the object tagged `Main` and looks up `CanvasInGameMenu`, `CamMovement`, `SFX` and `NetworkManager`. `mainScript.LoadOffice` loads the office scene additively. `iInitScene` waits for two end-of-frame events, initializes the office and sets `officeLoaded`.
- `loadSavegame.Start` activates the main menu on a normal launch and handles `LoadSavegame` and `LoadMPSavegame` on reload. Its `LoadSaveGameAfterOneFrame` coroutine waits for `officeLoaded` and two end-of-frame events before calling `savegameScript.Load`. `Menu_NewGameSettings.BUTTON_OK` calls `LoadOffice` and `InitNewGame`. For a new game, `WorldReady` must wait for both stages to complete.
- A postfix on `Menu_Start.Init` runs when the menu opens and again when the player changes language. `Menu_Start.uiObjects[4]` points to `CanvasInGameMenu/Menu_StartMenu/Menue/Panel_Buttons_Main`, which has a `VerticalLayoutGroup`. `Button_Optionen` supplies the original styling through its `Image`, `Button`, `Shadow`, `Outline` and `Text` components. Assign a new `ButtonClickedEvent` to the clone because `RemoveAllListeners` leaves the serialized handler in place. `setText` overwrites the label and `setFont` selects the font for the locale.
- The `Fill_Window` background, title bar and `Scroll View` from `Menu_LoadGame/WindowMain` can provide the window visuals. Keep the original `Menu_LoadGame` controller inactive when cloning these elements because it reads save slots. `Menu_Start.OnDisable` closes the menu and enables the HUD, so the Mods panel must operate within the active start menu. `GUI_Main.CreateTopNewsInfo` displays an in-game notification and records it in the history.

## Simulation

| System | Verified call path | Extension points and limits |
| --- | --- | --- |
| Time | `mainScript.Update` → `UpdateTime` → `Autosave`, `WochenUpdates` and, at month boundaries, `MonatlicheUpdates` | A prefix captures the date of the period that just ended and a postfix publishes the event. The week number can temporarily reach 5 during the transition. The multiplayer client calls the same methods. |
| Economy | `mainScript.Pay(long,int)` and `Earn(long,int)` update the balance and accounting categories. `games.SellAllGames` calls `gameScript.SellGame`. The monthly cycle deducts overhead and salaries. | Hooks can publish typed transaction events. Some branches change the balance directly and sandbox mode restores it, so these events cover only part of the ledger. |
| Game development | `Menu_DevGame.BUTTON_Start` validates parameters, charges costs, creates the game and calls `GUI_Main.AddTask_Game`. `characterScript.UpdateWork` and `WORK_Game` lead to `taskGame.Work(float,int)`. `gameScript.CalcReview` also calculates preliminary scores. | Modify development points in `taskGame.Work` for `what` values 0–3. A patch on `gameScript.SetOnMarket` that checks for a state transition can report player and NPC releases. Save loading also calls the `games.CreateNewGame` factory. |
| Staff | `Menu_Arbeitsmarkt.BUTTON_Einstellen` creates an employee, copies candidate data and removes the candidate from the pool. `characterScript.UpdateWork` assigns work. `GetGehalt` and `Monatskosten` calculate salaries. | A hiring event must verify that a hire occurred because world restoration also creates employee objects. |
| Companies | `publisher.LoadPublisher` initializes companies from a prefab. `publisherScript.CreateNewGame2` starts NPC projects and `ReleaseGameInDevelopment` releases them. Subsidiaries use `SetAsTochterfirma`, `IsMyTochterfirma` and `VerwaltungskostenBezahlen`. | Useful API features include stable company IDs, ownership queries and events tied to verified actions. Multiplayer changes how simulation and replication work. |
| Consoles and engines | `platforms.CreatePlatform`, `LoadPlatforms`, `UpdatePlatformSells`, `engineFeatures.CreateEngine`, `taskKonsole`, `taskEngine`, `savegameScript.LoadPlatforms` and `LoadEngines` | Loading a save reuses the factories for regular platforms and engines. Adding a hardware category requires changes to fixed-size tables and the UI. |

## Content catalogs and localization

When creating a game, `mainScript.LoadContent` reads `Contents/Extern/Text/DATA`. It loads genres before `textScript.LoadContent_Themes`. The verified catalogs contain 19 genres, 303 topics in each of 20 locales, 75 gameplay technologies, 67 engine technologies, 172 hardware components, 30 hardware features, 40 NPC engines, 133 platforms and 100 publishers.

The game files use a mix of UTF-8 and UTF-16 encodings with byte order marks. `StreamReader` detects the encoding from the BOM. External PNGs reside in `Extern/CompanyLogos`, `Icons_Genres`, `Icons_EngineFeatures`, `Icons_GameplayFeatures`, `Icons_Hardware` and `Icons_Platforms`. Scene data, prefabs and some graphics reside in `resources.assets` and `sharedassets*.assets`.

- `genres.LoadGenres` counts `[ID]` entries and allocates matrices for combinations, groups, focus, directions and sales. `gameplayFeatures.LoadGameplayFeatures` sizes its matrices using the genre count and five fixed platform categories. Adding genres requires updating the related matrices together.
- `textScript.LoadContent_Themes` loads localized names and calls `themes.Init`, `Load_FITGENRE` and `Load_THEMES_MGSR`. `Menu_DevGame_Theme.SetData` iterates up to `themes_LEVEL.Length`, checks research status and displays `textScript.GetThemes(index)`. To add a JSON topic, append a matching entry to every language and numeric array and extend the genre compatibility matrix. Mod and topic IDs must remain stable across restarts and map to the game's numeric index. The language settings use index `0` for English and `9` for Russian.
- A standalone mechanic can use events, its own state, game notifications and mod UI. The game dispatches built-in tasks and rooms explicitly in `roomScript`, `characterScript.UpdateWork` and `savegameScript.SaveTasks` / `LoadTasks`. Integrating a new task type requires coordinating the UI, simulation, save restoration and IDs. Built-in `globalEvent` entries face a similar constraint because separate numeric branches select them.

## Saves and compatibility

`savegameScript.Save(int)` and `Load(int)` use Easy Save 3. The first group of keys contains global data and a numeric format version (`saveGameVersion = 17`). The game then writes catalogs, rooms, objects, employees, companies, platforms, engines, games, tasks and history. Loading follows dependency order and recalculates caches, charts and platforms. `Save` deletes the existing slot file before opening the writer. Even the original save method requires precautions to protect existing saves.

`SaveThemes` stores arrays for points, levels, saturation and usage. `LoadThemes` rebuilds names and compatibility from the current files, then applies the ES3 arrays. A length mismatch can trigger a branch that resets usage and MGSR arrays. Adding topics requires preserving the original array prefixes, reconciling the restored matrix and validating the exact order of custom IDs against the list in the same save file.

`SaveGlobals`, `SaveGames` and tasks refer to topics by numeric index. If a required mod is missing, validation must stop loading before the world changes. Both the load menu and Continue use `Menu_LoadGame.BUTTON_LoadGame`. An older unmodified save remains usable if its indices stay intact. Tests should cover a vanilla save, a complete modded save and reload, and rejection when a required topic is missing. Network synchronization uses a separate format and requires its own compatibility protocol.

On macOS the game stores data in `~/Library/Application Support/Eggcode/Mad Games Tycoon 2`. `GetSavegameTitle` distinguishes `savegame` from `mp`. Autosave can overwrite `savegame0.sav`, so use a separate profile for new-game tests. Check `ES3Settings.FullPath` and `ES3IO.persistentDataPath` to confirm path isolation before reading or writing a slot. The initial launch check reached the menu and confirmed the displayed version.

## Community mods and tools

- MGT2 Mod Tool edits the game's catalogs, exports packages and documents how to add genres. It demonstrates data-driven modding and identifies files that affect compatibility. [Project](https://github.com/LMH01/MGT2_Mod_Tool) · [Mod creator guide](https://github.com/LMH01/MGT2_Mod_Tool/blob/master/docs/documentation_for_mod_creators.md)
- Realism Mod and its derivatives ship files for the game directory. These packages rely on the built-in parsers and replace resources. [Dax’s Abhorrent Realism Mod Adjustments](https://www.nexusmods.com/madgamestycoon2/mods/23)
- MoreContractWork uses a Harmony postfix on `contractWorkMain.UpdateContractWork` and accesses fields through reflection. In this build, the target method takes `bool forceNewContract`. [Source](https://github.com/blumenkohlbinary/MoreContractWork/blob/master/MoreContractWork.cs)
- ObjectCollisionRemoverReloaded patches `objectScript.OnCollisionEnter`, `OnCollisionStay` and `OnCollisionExit`. A reported load issue shows why tests should cover the first frame after object restoration. [Source](https://github.com/blumenkohlbinary/ObjectCollisionRemoverReloaded/blob/main/ObjectCollisionRemoverReloaded.cs)
- GameDev Assistant extends the development window, adds an assistant and uses BepInEx settings. It illustrates how mods can extend the game's UI. [Project](https://github.com/Aerin-the-Lion/MGT2mod.GameDev-Assistant)

## PineconeLoader startup

On macOS, Steam starts a wrapper that loads [UnityDoorstop](https://github.com/NeighTools/UnityDoorstop) and passes the loader assembly path to the game process. The Mono entry point registers a scene-load handler. After verifying the assembly hash, the loader applies Harmony patches. The experimental Windows and Proton adapter checks the Unity version and serialized game build label when `scene01` loads. [Verification results](verification.md)
