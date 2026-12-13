import Darwin
import Foundation

struct SteamInstallation {
    static let gameName = "Mad Games Tycoon 2"
    static let gameBundleID = "com.Eggcode.Mad-Games-Tycoon-2"
    static let steamIDBase: UInt64 = 76561197960265728

    let root: URL
    private let fm = FileManager.default

    func findGames() throws -> [URL] {
        var libraries = [root]
        let list = root.appendingPathComponent("steamapps/libraryfolders.vdf")
        if let data = try? Data(contentsOf: list),
           let vdf = try? SteamVdf(data),
           let entries = try vdf.root.child("libraryfolders")?.value.entries {
            for entry in entries where UInt32(entry.key) != nil {
                let path = try entry.value.entries == nil ? entry.value.text : entry.value.child("path")?.value.text
                if let path, path.hasPrefix("/") {
                    libraries.append(URL(fileURLWithPath: path, isDirectory: true))
                }
            }
        }
        var seen: Set<URL> = []
        var games: [URL] = []
        for library in libraries {
            let steamApps = library.appendingPathComponent("steamapps")
            let manifest = steamApps.appendingPathComponent("appmanifest_\(SteamLaunchOptions.appID).acf")
            let manifestVdf = try? SteamVdf(Data(contentsOf: manifest))
            let directory = try manifestVdf?.root.child("AppState")?.value.child("installdir")?.value.text ?? Self.gameName
            guard !directory.isEmpty, directory != ".", directory != "..", !directory.contains("/") else { continue }
            let game = steamApps.appendingPathComponent("common")
                .appendingPathComponent(directory)
                .appendingPathComponent(Self.gameName + ".app")
                .resolvingSymlinksInPath()
            if seen.insert(game).inserted && (try? validateGame(game)) != nil {
                games.append(game)
            }
        }
        return games
    }

    func validateGame(_ game: URL) throws {
        let data = try? Data(contentsOf: game.appendingPathComponent("Contents/Info.plist"))
        let info = data.flatMap { try? PropertyListSerialization.propertyList(from: $0, format: nil) as? [String: Any] }
        guard info?["CFBundleIdentifier"] as? String == Self.gameBundleID,
              info?["CFBundleExecutable"] as? String == Self.gameName,
              fm.isExecutableFile(atPath: game.appendingPathComponent("Contents/MacOS/\(Self.gameName)").path),
              fm.fileExists(atPath: game.appendingPathComponent("Contents/Resources/Data/Managed/Assembly-CSharp.dll").path) else {
            throw InstallError.message(tr("Select the Steam macOS installation of Mad Games Tycoon 2.", "Выберите приложение Mad Games Tycoon 2 из библиотеки Steam на macOS."))
        }
    }

    func activeAccount() throws -> UInt32 {
        let file = root.appendingPathComponent("config/loginusers.vdf")
        if let data = try? Data(contentsOf: file) {
            let users = try SteamVdf(data).root.child("users")?.value.entries ?? []
            let recent = try users.filter { try $0.value.child("MostRecent")?.value.text == "1" }
            if recent.count == 1, let account = knownAccount(recent[0].key) {
                return account
            }
            if recent.isEmpty {
                let timestamped = try users.compactMap { entry -> (account: UInt32, date: UInt64)? in
                    guard let account = knownAccount(entry.key),
                          let text = try entry.value.child("Timestamp")?.value.text,
                          let date = UInt64(text), date > 0 else { return nil }
                    return (account, date)
                }
                if let latest = timestamped.max(by: { $0.date < $1.date }),
                   timestamped.filter({ $0.date == latest.date }).count == 1 {
                    return latest.account
                }
            }
        }
        let userdata = root.appendingPathComponent("userdata")
        let files = (try? fm.contentsOfDirectory(atPath: userdata.path)) ?? []
        let available = files.compactMap { UInt32($0) }.filter { fm.fileExists(atPath: localConfig($0).path) }
        if available.count == 1 { return available[0] }
        throw InstallError.message(tr("Open MGT2 in the intended Steam account, quit Steam, and try again. The installer could not identify a unique active account.", "Не удалось определить аккаунт. Откройте MGT2 в нужном аккаунте, выйдите из Steam и повторите попытку."))
    }

    func localConfig(_ account: UInt32) -> URL {
        root.appendingPathComponent("userdata/\(account)/config/localconfig.vdf")
    }

    private func knownAccount(_ text: String) -> UInt32? {
        guard let steamID = UInt64(text), steamID >= Self.steamIDBase,
              let account = UInt32(exactly: steamID - Self.steamIDBase),
              fm.fileExists(atPath: localConfig(account).path) else { return nil }
        return account
    }
}

struct Installer {
    static let folderName = "PineconeLoader"
    private static let receiptName = ".installer.json"
    private static let payloadEntries = ["launch.sh", "libdoorstop.dylib", "core", "licenses"]
    private static let requiredFiles = [
        "launch.sh", "libdoorstop.dylib", "core/Mgt2.Loader.dll", "core/Mgt2.Api.dll", "core/0Harmony.dll"
    ]

    private struct Receipt: Codable {
        let account: UInt32
        let wrapper: String
        let previous: String?
        let addedAppEntry: Bool
    }

    let steam: SteamInstallation
    let game: URL
    let checkIdle: () throws -> Void
    private let fm = FileManager.default

    var loaderDirectory: URL {
        game.deletingLastPathComponent().appendingPathComponent(Self.folderName, isDirectory: true)
    }

    var installed: Bool { fm.fileExists(atPath: loaderDirectory.appendingPathComponent(Self.receiptName).path) }
    var mods: URL { loaderDirectory.appendingPathComponent("Mods", isDirectory: true) }

    func install(from payload: URL) throws {
        try withInstallLock {
            try checkIdle()
            try steam.validateGame(game)
            try validatePayload(payload)
            let oldReceipt = try readReceipt()
            let account = try steam.activeAccount()
            if let oldReceipt, oldReceipt.account != account {
                throw InstallError.message(tr("This loader was installed for another Steam account. Remove it before installing for this account.", "Загрузчик уже установлен для другого аккаунта Steam. Сначала удалите его."))
            }
            let config = steam.localConfig(account)
            let current = try readConfig(config)
            let path = loaderDirectory.appendingPathComponent("launch.sh").path
            guard !path.contains("\""), !path.contains("\\"), !path.contains("%command%"),
                  path.unicodeScalars.allSatisfy({ $0.value >= 32 && $0.value != 127 }) else {
                throw InstallError.message(tr("The game folder path contains characters Steam cannot safely pass to the launcher.", "Путь к игре содержит символы, которые Steam не сможет безопасно передать загрузчику."))
            }
            let wrapper = "\"\(path)\" %command%"
            let receipt: Receipt
            let desired: String
            if let oldReceipt, let currentValue = current.value,
               stripWrapper(oldReceipt.wrapper, from: currentValue) != nil {
                guard oldReceipt.wrapper == wrapper else {
                    throw InstallError.message(tr("The Steam library has moved. Remove the old launcher option before installing in the new location.", "Библиотека Steam перемещена. Удалите старый параметр запуска перед установкой в новой папке."))
                }
                receipt = oldReceipt
                desired = currentValue
            } else {
                let previous = current.value
                if previous?.range(of: "%command%", options: .caseInsensitive) != nil {
                    throw InstallError.message(tr("MGT2 already has a Steam launch wrapper. Remove it in the game's Steam properties before installing.", "У MGT2 уже есть сторонняя команда запуска. Удалите её в свойствах игры в Steam перед установкой."))
                }
                receipt = Receipt(account: account, wrapper: wrapper, previous: previous, addedAppEntry: current.appWasMissing)
                desired = wrapper + (previous.map { " " + $0 } ?? "")
            }
            let stage = try prepareStage(installed: oldReceipt != nil)
            var preserveStage = false
            defer { if !preserveStage { try? fm.removeItem(at: stage) } }
            let modsDirectory = stage.appendingPathComponent("Mods")
            if let type = try entryType(modsDirectory) {
                guard type == .typeDirectory else {
                    throw InstallError.message(tr("Mods must be a directory.", "Путь Mods должен указывать на папку."))
                }
            } else {
                try fm.createDirectory(at: modsDirectory, withIntermediateDirectories: false)
            }
            for name in Self.payloadEntries {
                let source = payload.appendingPathComponent(name)
                if try entryType(source) != nil {
                    try fm.copyItem(at: source, to: stage.appendingPathComponent(name))
                }
            }
            let launcher = stage.appendingPathComponent("launch.sh")
            try fm.setAttributes([.posixPermissions: 0o755], ofItemAtPath: launcher.path)
            try writeReceipt(receipt, to: stage.appendingPathComponent(Self.receiptName))
            try checkIdle()
            let existed = try entryType(loaderDirectory) != nil
            try publish(stage, replacing: existed)
            do {
                try updateConfig(config, from: current, to: desired)
            } catch {
                do {
                    if existed {
                        try publish(stage, replacing: true)
                    } else {
                        try fm.moveItem(at: loaderDirectory, to: stage)
                    }
                } catch {
                    preserveStage = true
                    throw InstallError.message(tr("The Steam option was unchanged, and automatic rollback of the loader folder failed. Keep \(stage.path) for recovery.", "Параметры Steam не изменились. Не удалось восстановить прежнюю папку загрузчика. Сохраните \(stage.path) для восстановления."))
                }
                throw error
            }
        }
    }

    func uninstall() throws {
        try withInstallLock {
            try checkIdle()
            guard let receipt = try readReceipt() else {
                throw InstallError.message(tr("No loader installation receipt was found. Your mod files have been left in place.", "Не найдена квитанция установки. Ваши моды оставлены на месте."))
            }
            let config = steam.localConfig(receipt.account)
            let current = try readConfig(config)
            var desired = current.value
            if let value = current.value, let remainder = stripWrapper(receipt.wrapper, from: value) {
                let originallyInstalled = receipt.wrapper + (receipt.previous.map { " " + $0 } ?? "")
                desired = value == originallyInstalled ? receipt.previous : remainder
            } else if let value = current.value, value.contains("/\(Self.folderName)/launch.sh") {
                throw InstallError.message(tr("MGT2's Steam launch wrapper was edited. Remove the loader reference from the game's Steam properties before uninstalling.", "Команда запуска MGT2 была изменена. Уберите ссылку на загрузчик в свойствах игры в Steam перед удалением."))
            }
            let stage = try prepareStage(installed: true)
            defer { try? fm.removeItem(at: stage) }
            try updateConfig(config, from: current, to: desired, removeEmptyApp: receipt.addedAppEntry)
            // A failed publish still leaves the receipt and payload. Retrying is safe after Steam is closed.
            try publish(stage, replacing: true)
        }
    }

    private func stripWrapper(_ wrapper: String, from value: String) -> String?? {
        if value == wrapper { return .some(nil) }
        let prefix = wrapper + " "
        guard value.hasPrefix(prefix) else { return nil }
        return .some(String(value.dropFirst(prefix.count)))
    }

    private func readReceipt() throws -> Receipt? {
        guard let type = try entryType(loaderDirectory) else { return nil }
        guard type == .typeDirectory else {
            throw InstallError.message(tr("The loader directory is occupied by a file or symbolic link.", "На месте папки загрузчика находится файл или символическая ссылка."))
        }
        let file = loaderDirectory.appendingPathComponent(Self.receiptName)
        guard let fileType = try entryType(file) else { return nil }
        guard fileType == .typeRegular else { throw InstallError.message(tr("Invalid loader receipt.", "Некорректная квитанция установки.")) }
        let receipt = try JSONDecoder().decode(Receipt.self, from: Data(contentsOf: file))
        guard receipt.wrapper.hasPrefix("\"/"), receipt.wrapper.hasSuffix("/\(Self.folderName)/launch.sh\" %command%") else {
            throw InstallError.message(tr("Invalid loader receipt.", "Некорректная квитанция установки."))
        }
        return receipt
    }

    private func writeReceipt(_ receipt: Receipt, to url: URL) throws {
        try JSONEncoder().encode(receipt).write(to: url, options: .withoutOverwriting)
        try fm.setAttributes([.posixPermissions: 0o600], ofItemAtPath: url.path)
    }

    private func validatePayload(_ payload: URL) throws {
        for file in Self.requiredFiles {
            if try entryType(payload.appendingPathComponent(file)) != .typeRegular {
                throw InstallError.message(tr("The installer package is missing \(file). Use a complete release.", "Отсутствует файл \(file). Скачайте полный архив релиза."))
            }
        }
        for directory in ["core", "licenses"] {
            if let type = try entryType(payload.appendingPathComponent(directory)), type != .typeDirectory {
                throw InstallError.message(tr("The installer package contains an invalid \(directory) directory.", "Повреждена папка \(directory) в установщике."))
            }
        }
    }

    private func prepareStage(installed: Bool) throws -> URL {
        let stage = loaderDirectory.deletingLastPathComponent()
            .appendingPathComponent(".mgt2-loader-" + UUID().uuidString, isDirectory: true)
        try fm.createDirectory(at: stage, withIntermediateDirectories: false, attributes: [.posixPermissions: 0o700])
        do {
            if try entryType(loaderDirectory) != nil {
                for url in try fm.contentsOfDirectory(at: loaderDirectory, includingPropertiesForKeys: nil) {
                    let name = url.lastPathComponent
                    if Self.payloadEntries.contains(name) || name == Self.receiptName {
                        guard installed else {
                            throw InstallError.message(tr("An existing loader file has no receipt. Use the original uninstaller or move the old loader directory before continuing.", "Установочные файлы без квитанции. Воспользуйтесь прежним установщиком для удаления или переместите старую папку."))
                        }
                        continue
                    }
                    try fm.copyItem(at: url, to: stage.appendingPathComponent(name))
                }
            }
            return stage
        } catch {
            try? fm.removeItem(at: stage)
            throw error
        }
    }

    private func publish(_ stage: URL, replacing: Bool) throws {
        if replacing {
            let result = stage.path.withCString { source in
                loaderDirectory.path.withCString { destination in
                    renamex_np(source, destination, UInt32(RENAME_SWAP))
                }
            }
            if result != 0 {
                throw InstallError.message(tr("Could not replace the loader folder: \(String(cString: strerror(errno))).", "Не удалось заменить папку загрузчика. \(String(cString: strerror(errno)))"))
            }
        } else {
            try fm.moveItem(at: stage, to: loaderDirectory)
        }
    }

    private func entryType(_ url: URL) throws -> FileAttributeType? {
        do {
            return try fm.attributesOfItem(atPath: url.path)[.type] as? FileAttributeType
        } catch let error as NSError where error.domain == NSCocoaErrorDomain &&
            [NSFileNoSuchFileError, NSFileReadNoSuchFileError].contains(error.code) {
            return nil
        }
    }

    private func readConfig(_ url: URL) throws -> SteamLaunchOptions {
        guard try entryType(url) == .typeRegular else {
            throw InstallError.message(tr("Steam's local configuration file could not be found.", "Локальный файл настроек Steam не найден."))
        }
        return try SteamLaunchOptions(data: Data(contentsOf: url))
    }

    private func updateConfig(_ url: URL, from current: SteamLaunchOptions, to desired: String?, removeEmptyApp: Bool = false) throws {
        try checkIdle()
        guard desired != current.value else { return }
        let changes = current.updating(to: desired, removeEmptyApp: removeEmptyApp)
        guard try Data(contentsOf: url) == current.source else {
            throw InstallError.message(tr("Steam configuration changed during installation. Quit Steam and try again.", "Настройки Steam изменились во время установки. Выйдите из Steam и повторите попытку."))
        }
        let stage = url.deletingLastPathComponent().appendingPathComponent(".mgt2-options-" + UUID().uuidString)
        defer { try? fm.removeItem(at: stage) }
        try fm.copyItem(at: url, to: stage)
        let handle = try FileHandle(forWritingTo: stage)
        do {
            try handle.truncate(atOffset: 0)
            try handle.write(contentsOf: changes)
            try handle.synchronize()
            try handle.close()
        } catch {
            try? handle.close()
            throw error
        }
        try checkIdle()
        guard try entryType(url) == .typeRegular, try Data(contentsOf: url) == current.source else {
            throw InstallError.message(tr("Steam configuration changed while the update was being prepared.", "Настройки Steam изменились во время обновления. Выйдите из Steam и повторите попытку."))
        }
        let result = stage.path.withCString { source in
            url.path.withCString { destination in rename(source, destination) }
        }
        if result != 0 {
            throw InstallError.message(tr("Could not save the Steam launch option: \(String(cString: strerror(errno))).", "Не удалось записать параметры запуска Steam. \(String(cString: strerror(errno)))"))
        }
    }

    private func withInstallLock(_ action: () throws -> Void) throws {
        let fd = open(steam.root.path, O_RDONLY | O_CLOEXEC)
        guard fd >= 0 else { throw InstallError.message(tr("Steam's local directory could not be opened.", "Не удалось открыть локальную папку Steam.")) }
        defer { close(fd) }
        guard flock(fd, LOCK_EX | LOCK_NB) == 0 else {
            throw InstallError.message(tr("Another MGT2 installer is already running.", "Уже запущен другой установщик PineconeLoader."))
        }
        try action()
    }
}
