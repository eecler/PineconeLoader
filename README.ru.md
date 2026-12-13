[English](README.md) | **Русский**

<img src="assets/PineconeLoader.png" alt="PineconeLoader" width="100">

# PineconeLoader

Загрузчик модов для **Mad Games Tycoon 2** в Steam. Устанавливает раздел **Моды / Mods** в главном меню. Поддерживает моды на C#, пакеты контента JSON, настройки, зависимости, проверку версии игры и безопасный запуск. Для игроков всё необходимое включено в установщик.

## Скачать

| Платформа | Пакет | Что проверено |
| --- | --- | --- |
| macOS 14+, Apple Silicon и Intel | [PineconeLoader.app](https://github.com/eecler/PineconeLoader/releases/latest/download/PineconeLoader-macOS.zip) | Универсальная сборка. Игра проверена на Apple Silicon через Rosetta |
| Linux x86-64, Steam Proton | [PineconeLoader-Linux](https://github.com/eecler/PineconeLoader/releases/latest/download/PineconeLoader-Linux.tar.gz) | Экспериментальная сборка. Нужна проверка в игре |
| Windows x64 | [PineconeLoader.exe](https://github.com/eecler/PineconeLoader/releases/latest/download/PineconeLoader-Windows.zip) | Экспериментальная сборка. Нужна проверка в игре |

[Все релизы](https://github.com/eecler/PineconeLoader/releases) · [Моды для знакомства](https://github.com/eecler/PineconeLoader/releases/latest/download/PineconeLoader-Samples.zip) · [SDK и шаблон C#](https://github.com/eecler/PineconeLoader/releases/latest/download/PineconeLoader-SDK.zip)

Совместимая сборка игры — `BUILD REL-2025.04.08A`, Steam build `20855306`. Моды рассчитаны на одиночную игру. Установщик macOS подписан локально, без нотаризации Apple. Windows-приложение без подписи издателя. Операционная система может предупредить о запуске.

## Установка

1. Один раз запустите MGT2 через Steam. На Linux используйте Proton для [Windows-версии игры](https://steamdb.info/app/1342330/depots/). Закройте игру и полностью выйдите из Steam.
2. Распакуйте архив и откройте PineconeLoader. На Linux при необходимости разрешите запуск файла в его свойствах. На macOS откроется окно приложения, на Linux и Windows — локальная страница в браузере. На Linux требуется рабочий стол с `xdg-open`.
3. Проверьте найденную папку игры, нажмите **Установить**, затем **Папка Mods**. Скопируйте туда папки нужных модов из архива примеров. В каждой папке должен быть свой `manifest.json`.
4. Запустите игру через Steam и откройте **Моды**. Выберите мод для просмотра описания, зависимостей, состояния, ошибок и настроек. После изменения состава модов перезапустите игру. На macOS для этого есть кнопка **Перезапуск**. На Windows и Linux выберите **Выйти из игры** и запустите игру через Steam.

Проверьте примеры на новой партии. **Northstar** в сборке с Content API добавляет жанр, тематику, компанию, платформу, технологии и оборудование. **Orbital Botany** добавляет тематику с локализацией. **Development Quality** меняет множитель очков качества собственной игры. По умолчанию множитель равен 1. **Weekly Milestones** считает недели, выводит уведомления и добавляет действие в меню.

### Сохранения и диагностика

Перед игрой с модами сделайте копию сохранений. Новые записи каталогов появляются при создании одиночной партии. Сохранение требует исходных ID добавленного контента. Если пакета нет, PineconeLoader блокирует загрузку и сообщает недостающий ID. Восстановите пакет и перезапустите игру. Загрузка такого слота после полного удаления загрузчика не защищена. Храните отдельные слоты для игры без модов.

Включите **Без модов** и перезапустите игру для диагностики. Если загрузка модов оборвалась, при следующем старте включится безопасный режим. Кнопка **Журнал** открывает `PineconeLoader/loader.log`. C#-моды имеют права игрового процесса. Используйте только доверенные пакеты. Перехват исключений в обработчиках не защищает от всех сбоев стороннего кода.

### Обновления и удаление

При открытии **установщик** проверяет последний стабильный релиз на GitHub. Нажмите **Скачать**, распакуйте проверенный архив, откройте новую версию и выберите **Переустановить**. Проверяются размер и SHA-256 из GitHub Releases. Приложение не запускает скачанный код автоматически. Локальная установка работает без сети.

Для удаления закройте игру и Steam, откройте PineconeLoader и выберите **Удалить**. Моды и настройки останутся в папке `PineconeLoader` рядом с игрой. Установщик не переписывает игровые DLL. На macOS и Linux он восстанавливает параметр запуска Steam для игры. Для Windows и Proton устанавливаются файлы UnityDoorstop `winhttp.dll` и `doorstop_config.ini`. Конфликтующие файлы стороннего загрузчика нужно убрать его штатным деинсталлятором.

## Разработка

- [Карта игры](docs/game-map.ru.md) и [результаты проверки](docs/verification.ru.md)
- [SDK, события и формат манифеста](docs/mod-development.ru.md)
- [Шаблон](templates/CSharpMod), [примеры C#](samples/CSharp) и [пример Content API](samples/Northstar/content.json)
- [Особенности macOS](installer/README.ru.md)

Сборка всех пакетов на macOS требует локальной копии игры, .NET SDK, Xcode Command Line Tools, Go 1.23+ и MinGW-w64 windres. Начните с чистой папки вывода `dist`. Для нестандартной библиотеки передайте `package.sh` путь к игровому приложению, а `sdk.sh` путь к его папке Managed.

```sh
./scripts/package.sh
./installer/test.sh
./installer/build.sh dist/PineconeLoader dist universal
ditto -c -k --norsrc --keepParent dist/PineconeLoader.app dist/PineconeLoader-macOS.zip
./scripts/portable.sh
./scripts/sdk.sh
```

Для тестов установщика Windows и Proton без игровых файлов выполните `cd portable && go test ./...`. Скрипт `portable.sh` дополнительно проверяет локальный HTTP-интерфейс и собирает исполняемые файлы со встроенным пакетом.

### Компоненты

В пакетах используются [UnityDoorstop 4.6.0](https://github.com/NeighTools/UnityDoorstop/tree/v4.6.0) ([исходный код](https://github.com/NeighTools/UnityDoorstop/archive/refs/tags/v4.6.0.zip), LGPL 2.1) и [Harmony 2.4.3](https://github.com/pardeike/Harmony) (MIT). Лицензии входят в папку `licenses`. Для загрузки не требуются BepInEx и MelonLoader. Игровые сборки и ресурсы не распространяются. PineconeLoader — независимый проект сообщества.
