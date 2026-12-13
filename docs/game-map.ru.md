[English](game-map.md) | **Русский**

# Техническая карта Mad Games Tycoon 2

## Проверенная сборка

| Компонент | Результат | Источник |
| --- | --- | --- |
| Steam | App `1342330`, build `20855306`, macOS depot `1342332`, manifest `3113609012931274532` | `appmanifest_1342330.acf`, журнал проверки Steam |
| Версия игры | `BUILD REL-2025.04.08A` | Сериализованный `mainScript.buildVersion` в `level2`, затем надпись в запущенной игре |
| Unity | `2022.3.2f1` (`d74737c6db50`) | `Contents/Info.plist`, заголовок `globalgamemanagers` |
| Scripting backend | Unity Mono `6.13.0 (explicit/d801339b)` | Результат `mono_get_runtime_build_info()` из `libmonobdwgc-2.0.dylib` |
| Нативная архитектура | Mach-O x86‑64 у игры, UnityPlayer и Mono. Apple Silicon запускает их через Rosetta | `file`, `otool -L`, проверенный запуск через Steam |
| Подпись | Ad hoc, флаг `0x2` | `codesign -dv`, исполняемый файл связывает `UnityPlayer.dylib` через `@executable_path` |
| Managed-сборки | `Assembly-CSharp` — 973 файла C# из ILSpy, `Assembly-CSharp-firstpass` — 206 | ILSpy `10.1.0.8386`, локальный вывод в `.research/decompiled/` |

SHA-256 `Assembly-CSharp.dll` — `0e47b4877c5a75bc990a87b22a463edbef60a35f08ecd38179b7645f6ff83efa`. SHA-256 `Assembly-CSharp-firstpass.dll` — `e8712301bf88f771fb3151c8fc1862ec04a1d76ba7984a5bcc4d101710981030`. У обеих сборок metadata version `0.0.0.0`. Проверку совместимости следует привязать к игровой версии и отпечатку сборки. Значение `BUILD 2020.08.22A` в инициализаторе поля перекрывает сериализованная сцена.

`firstpass` содержит Easy Save 3, Vectrosity и вспомогательные классы. Среди поставляемых DLL есть A* Pathfinding, Newtonsoft.Json, Mirror и транспорты FizzySteamworks, Telepathy и KCP, Steamworks.NET и Heathen Steamworks, HBAO, Unity Purchasing и Unity UI. `steam_api.bundle` и `unitypurchasing.bundle` содержат x86‑64 и arm64, у процесса игры только x86‑64. Windows-архитектуру следует проверять по Windows depot. [Манифесты Steam](https://steamdb.info/patchnotes/20855306/)

## Запуск, сцены и UI

- `awakeScene` загружает `splash`. `splashScript` переходит в `scene01`. UnityPy `1.25.4` прочитал порядок `AwakeScene`, `splash`, `scene01`, затем `sceneOffice3`–`sceneOffice8` из `BuildSettings` объекта `globalgamemanagers`.
- `mainScript.Start` вызывает `RenameOldSaves` и `FindScripts`. `FindScripts` берёт сервисы с объекта с тегом `Main` и ищет `CanvasInGameMenu`, `CamMovement`, `SFX` и `NetworkManager`. `mainScript.LoadOffice` загружает офис аддитивно. `iInitScene` ждёт два конца кадра, инициализирует офис и выставляет `officeLoaded`.
- `loadSavegame.Start` активирует главное меню при обычном запуске и обрабатывает `LoadSavegame`/`LoadMPSavegame` при перезагрузке. Его `LoadSaveGameAfterOneFrame` ждёт `officeLoaded` и два конца кадра до `savegameScript.Load`. `Menu_NewGameSettings.BUTTON_OK` вызывает `LoadOffice` и `InitNewGame`. `WorldReady` для новой игры должен учитывать окончание обоих этапов.
- Хук меню — postfix `Menu_Start.Init`. Он срабатывает при активации и повторно при смене языка. У `Menu_Start.uiObjects[4]` найден `CanvasInGameMenu/Menu_StartMenu/Menue/Panel_Buttons_Main` с `VerticalLayoutGroup`. `Button_Optionen` предоставляет оригинальные стили `Image`, `Button`, `Shadow`, `Outline`, `Text`. Клону нужно назначить новый `ButtonClickedEvent`, поскольку `RemoveAllListeners` оставляет сериализованный обработчик. `setText` перезаписывает подпись, `setFont` выбирает шрифт для локали.
- Для окна пригодны визуальные компоненты `Menu_LoadGame/WindowMain`: фон `Fill_Window`, панель заголовка и `Scroll View`. При клонировании нельзя активировать штатный `Menu_LoadGame`, который читает слоты. `Menu_Start.OnDisable` закрывает меню и включает HUD, поэтому панель Mods должна работать внутри активного стартового меню. `GUI_Main.CreateTopNewsInfo` даёт API для игровых уведомлений и записи истории.

## Модель симуляции

| Подсистема | Проверенный путь | Точка расширения и ограничение |
| --- | --- | --- |
| Время | `mainScript.Update` → `UpdateTime` → `Autosave`, `WochenUpdates`, на границе месяца `MonatlicheUpdates` | Prefix фиксирует завершившуюся дату, postfix публикует событие. Внутри перехода номер недели может временно равняться 5. Те же методы вызываются сетевым клиентом. |
| Экономика | `mainScript.Pay(long,int)` и `Earn(long,int)` пишут баланс и категории; `games.SellAllGames` → `gameScript.SellGame`; месячный цикл списывает накладные расходы и зарплаты | Проводки можно публиковать как типизированные события. Часть веток меняет баланс напрямую, а sandbox восстанавливает его, поэтому поток проводок не является полным банковским журналом. |
| Разработка | `Menu_DevGame.BUTTON_Start` валидирует параметры, списывает расходы, создаёт игру и `GUI_Main.AddTask_Game`. `characterScript.UpdateWork`/`WORK_Game` ведёт к `taskGame.Work(float,int)`. `gameScript.CalcReview` рассчитывает и предварительные оценки. | Изменять очки разработки можно на `taskGame.Work` для `what` 0–3. Patching `gameScript.SetOnMarket` с проверкой перехода состояния даёт событие релиза игрока или NPC. Фабрика `games.CreateNewGame` также используется загрузчиком сохранения. |
| Персонал | `Menu_Arbeitsmarkt.BUTTON_Einstellen` создаёт сотрудника, копирует данные кандидата и убирает его из пула. `characterScript.UpdateWork` распределяет работу, `GetGehalt`/`Monatskosten` считают зарплату. | Событие найма требует семантической проверки действия. Создание объекта сотрудника встречается и при восстановлении мира. |
| Компании | `publisher.LoadPublisher` инициализирует компании через prefab. `publisherScript.CreateNewGame2` запускает проекты NPC, `ReleaseGameInDevelopment` выпускает их. Дочерние студии используют `SetAsTochterfirma`, `IsMyTochterfirma` и `VerwaltungskostenBezahlen`. | Для API полезны стабильный ID компании, чтение владения и контролируемые события. Multiplayer меняет путь симуляции и репликации. |
| Консоли и движки | `platforms.CreatePlatform`, `LoadPlatforms`, `UpdatePlatformSells`; `engineFeatures.CreateEngine`; `taskKonsole`/`taskEngine`; `savegameScript.LoadPlatforms` и `LoadEngines` | Обычные платформы и движки создаются теми же фабриками при загрузке. Новая категория оборудования меняет фиксированные размеры таблиц и UI. |

## Каталоги и локализация

`mainScript.LoadContent` читает `Contents/Extern/Text/DATA` при создании игры. Жанры загружаются перед `textScript.LoadContent_Themes`. Проверены 19 жанров, 303 тематики в каждой из 20 локалей, 75 геймплейных и 67 движковых технологий, 172 аппаратных компонента, 30 аппаратных функций, 40 NPC-движков, 133 платформы, 100 издателей. У штатных файлов смешанная BOM-кодировка UTF-8/UTF-16. `StreamReader` обнаруживает BOM. Внешние PNG лежат в `Extern/CompanyLogos`, `Icons_Genres`, `Icons_EngineFeatures`, `Icons_GameplayFeatures`, `Icons_Hardware` и `Icons_Platforms`. Данные сцен, префабы и часть графики находятся в `resources.assets` и `sharedassets*.assets`.

- `genres.LoadGenres` считает записи `[ID]`, выделяет матрицы сочетаний, групп, фокуса, направлений и продаж. `gameplayFeatures.LoadGameplayFeatures` выделяет матрицы на размер списка жанров и фиксированные пять категорий платформ. Расширение жанров требует синхронно обновлять смежные матрицы.
- `textScript.LoadContent_Themes` загружает локализованные имена, `themes.Init`, `Load_FITGENRE`, `Load_THEMES_MGSR`. `Menu_DevGame_Theme.SetData` перебирает `themes_LEVEL.Length`, проверяет исследование и выводит `textScript.GetThemes(index)`. Точка для новых JSON-тематик — добавление согласованной строки во все языковые и числовые массивы и расширение матрицы совместимости с жанрами. Идентификатор мода и ID темы должны переживать перезапуск и связываться с игровым индексом. Английский индекс настроек — `0`, русский — `9`.
- Независимая игровая механика может использовать события, отдельное состояние, штатные уведомления и UI мода. Нативные задачи и комнаты имеют явную диспетчеризацию в `roomScript`, `characterScript.UpdateWork` и `savegameScript.SaveTasks`/`LoadTasks`. Для встроенного нового типа задачи потребуется согласовать UI, симуляцию, восстановление и ID. То же ограничение есть у штатных `globalEvent`, которые выбираются отдельными числовыми ветками.

## Сохранения и совместимость

`savegameScript.Save(int)` и `Load(int)` используют Easy Save 3. Первая группа ключей содержит общие данные и числовую версию формата (`saveGameVersion = 17`). Дальше записываются каталоги, помещения, объекты, сотрудники, компании, платформы, движки, игры, задачи и история. Загрузка идёт в порядке зависимостей и пересчитывает кэши, чарты и платформы. `Save` удаляет прежний файл слота до открытия writer. Защита старых сохранений критична уже для штатного метода.

`SaveThemes` сохраняет массивы очков, уровней, насыщения и использований. `LoadThemes` восстанавливает имена и совместимость из текущих файлов, затем подставляет массивы ES3. При отличии длины есть ветка, которая сбрасывает массивы использований и MGSR. При добавлении тем нужно сохранить штатные префиксы, согласовать восстановленную матрицу и проверить точный порядок пользовательских ID из того же файла. `SaveGlobals`, `SaveGames` и задачи ссылаются на темы по числовому индексу. При отсутствующем моде проверка должна остановить загрузку до мутации мира (`Menu_LoadGame.BUTTON_LoadGame`; Continue идёт туда же). Старый ванильный файл допустим при сохранении его индексов. Проверка должна охватывать ванильный файл, полный круг модифицированной сессии и отказ при отсутствующей теме. Сетевая синхронизация имеет отдельный формат и требует отдельного протокола совместимости.

macOS хранит данные в `~/Library/Application Support/Eggcode/Mad Games Tycoon 2`. `GetSavegameTitle` различает `savegame` и `mp`. Автосохранение может перезаписать `savegame0.sav`; новая игра в обычном профиле непригодна для тестов. `ES3Settings.FullPath` и `ES3IO.persistentDataPath` позволяют проверить изоляцию путей до загрузки или записи слота. Стартовая проверка дошла до меню и подтвердила версию визуально.

## Открытые моды

- MGT2 Mod Tool редактирует штатные каталоги, экспортирует пакеты и документирует добавление жанров. Это подтверждает путь через данные и показывает, какие файлы затрагивает совместимость. [Проект](https://github.com/LMH01/MGT2_Mod_Tool) · [Инструкция автора модов](https://github.com/LMH01/MGT2_Mod_Tool/blob/master/docs/documentation_for_mod_creators.md)
- Realism Mod и производные поставляют файлы для игрового каталога. Такие наборы опираются на встроенные парсеры и замену ресурсов. [Dax’s Abhorrent Realism Mod Adjustments](https://www.nexusmods.com/madgamestycoon2/mods/23)
- MoreContractWork использует Harmony postfix `contractWorkMain.UpdateContractWork` и доступ к полям по reflection. В этой сборке целевой метод принимает `bool forceNewContract`. [Исходный код](https://github.com/blumenkohlbinary/MoreContractWork/blob/master/MoreContractWork.cs)
- ObjectCollisionRemoverReloaded патчит `objectScript.OnCollisionEnter`, `OnCollisionStay`, `OnCollisionExit`. Отчёт о проблеме загрузки показывает, почему проверка должна включать первый кадр после восстановления объектов. [Исходный код](https://github.com/blumenkohlbinary/ObjectCollisionRemoverReloaded/blob/main/ObjectCollisionRemoverReloaded.cs)
- GameDev Assistant расширяет окно разработки, добавляет помощника и использует настройки BepInEx. Это отдельный пример дополнения интерфейса. [Проект](https://github.com/Aerin-the-Lion/MGT2mod.GameDev-Assistant)

## Запуск PineconeLoader

На macOS Steam запускает обёртку, которая подключает [UnityDoorstop](https://github.com/NeighTools/UnityDoorstop) и передаёт процессу путь к сборке загрузчика. Вход в Mono регистрирует обработчик загрузки сцен. После сверки хеша загрузчик устанавливает патчи Harmony. В экспериментальном адаптере Windows и Proton загрузчик проверяет версию Unity и сериализованную метку игры при загрузке scene01. [Результаты проверки](verification.ru.md)
