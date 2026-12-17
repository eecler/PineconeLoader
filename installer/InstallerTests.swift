import Foundation

@main
struct InstallerTests {
    static func main() {
        do {
            try preserveOptionsAndUserData()
            try findAccountFromTimestamp()
            try removeInsertedFields()
            try rejectOtherLaunchWrapper()
            try undoPayloadWhenConfigChanges()
            try validateReleases()
            print("Installer fixtures passed.")
        } catch {
            FileHandle.standardError.write(Data((error.localizedDescription + "\n").utf8))
            exit(1)
        }
    }

    private static let fm = FileManager.default

    private static func validateReleases() throws {
        let digest = "sha256:ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad"
        func check(_ tag: String, current: String = "0.9.0", prerelease: Bool = false, hash: String = digest) throws -> Release? {
            let data = try JSONSerialization.data(withJSONObject: [
                "tag_name": tag, "draft": false, "prerelease": prerelease,
                "assets": [["name": "PineconeLoader-macOS.zip", "digest": hash, "size": 3]]
            ] as [String: Any])
            return try Release.available(in: data, current: current)
        }
        try expect(try check("v0.2.0", current: "0.2.0-beta.1") != nil, "Upgrade beta to stable")
        try expect(try check("v0.1.1", current: "0.2.0-beta.1") == nil, "Skip older stable release")
        try expect(try check("v0.9.0") == nil, "Equal release skipped")
        try expect(try check("v0.8.90") == nil, "Older release skipped")
        try expect(try check("v1.0.0", prerelease: true) == nil, "Prerelease skipped")
        try expectFailure { _ = try check("v1.2.3/../../test") }
        try expectFailure { _ = try check("v1.2.3", hash: "sha256:123") }
        guard let update = try check("v0.10.0") else { throw InstallError.message("Missing newer release") }
        let folder = fm.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try fm.createDirectory(at: folder, withIntermediateDirectories: false)
        defer { try? fm.removeItem(at: folder) }
        try expectFailure { _ = try update.store(Data("bad".utf8), in: folder) }
        let content = Data("abc".utf8)
        let file = try update.store(content, in: folder)
        try expect(try Data(contentsOf: file) == content, "Verified asset saved")
        try expectFailure { _ = try update.store(content, in: folder) }
    }

    private static func preserveOptionsAndUserData() throws {
        try fixture { steam, game, payload in
            let games = try steam.findGames().map(\.path)
            try expect(games == [game.resolvingSymlinksInPath().path], "Discovery from external Steam library (\(games))")
            try expect(try steam.activeAccount() == 42, "Most recent account chosen")
            let config = steam.localConfig(42)
            let original = "-logFile \"Мой лог.txt\" -screen-fullscreen 0"
            try write(configText(options: original), to: config)
            let installer = Installer(steam: steam, game: game, checkIdle: {})
            try installer.install(from: payload)
            try expect(installer.installed && fm.fileExists(atPath: installer.mods.path), "Ready for mod installation")
            let wrapper = "\"\(installer.loaderDirectory.path)/launch.sh\" %command%"
            try expect(try option(config) == wrapper + " " + original, "Existing flags preserved")
            try expect(fm.isExecutableFile(atPath: "\(installer.loaderDirectory.path)/launch.sh"), "Launcher executable")
            let addon = installer.loaderDirectory.appendingPathComponent("Mods/My Mod/mod.json")
            let settings = installer.loaderDirectory.appendingPathComponent("config/my-mod.json")
            try write("my mod", to: addon)
            try write("my settings", to: settings)
            try installer.install(from: payload)
            try expect(try option(config) == wrapper + " " + original, "Reinstall keeps a single launch wrapper")

            let changed = try Data(contentsOf: config)
            let differentOtherGame = String(decoding: changed, as: UTF8.self)
                .replacingOccurrences(of: "leave other game", with: "other game updated")
            try write(differentOtherGame, to: config)
            try installer.uninstall()
            try expect(try option(config) == original, "Original flags restored")
            try expect(try String(contentsOf: config, encoding: .utf8) == configText(options: original)
                .replacingOccurrences(of: "leave other game", with: "other game updated"), "Other Steam changes preserved byte for byte")
            try expect(try String(contentsOf: addon, encoding: .utf8) == "my mod", "Mods survive uninstall")
            try expect(try String(contentsOf: settings, encoding: .utf8) == "my settings", "Settings survive uninstall")
            try expect(!fm.fileExists(atPath: "\(installer.loaderDirectory.path)/launch.sh"), "Launcher removed")
            try expect(try String(contentsOf: game.appendingPathComponent("Contents/MacOS/\(SteamInstallation.gameName)"), encoding: .utf8) ==
                "#!/bin/sh\nexit 0\n", "Game executable unaffected")

            try installer.install(from: payload)
            try expect(try String(contentsOf: settings, encoding: .utf8) == "my settings", "Settings survive reinstall")
            try write(configText(options: wrapper + " -windowed"), to: config)
            try installer.uninstall()
            try expect(try option(config) == "-windowed", "Later user launch flag preserved")
        }
    }

    private static func removeInsertedFields() throws {
        try fixture { steam, game, payload in
            let config = steam.localConfig(42)
            let installer = Installer(steam: steam, game: game, checkIdle: {})
            for appExists in [false, true] {
                let text = configText(options: nil, appExists: appExists).replacingOccurrences(of: "\n", with: "\r\n")
                try write(text, to: config)
                try installer.install(from: payload)
                try expect(try option(config)?.contains("%command%") == true, "Option added to missing or existing app block")
                try installer.uninstall()
                try expect(try Data(contentsOf: config) == Data(text.utf8), "Inserted Steam field removed byte for byte")
            }
        }
    }

    private static func findAccountFromTimestamp() throws {
        try fixture { steam, _, _ in
            let login = steam.root.appendingPathComponent("config/loginusers.vdf")
            let id = SteamInstallation.steamIDBase
            try write("""
                "users"
                {
                    "\(id + 42)" { "timestamp" "103" }
                    "\(id + 43)" { "Timestamp" "102" }
                    "\(id + 44)" { "Timestamp" "104" }
                }
                """, to: login)
            try expect(try steam.activeAccount() == 42, "Latest timestamp among accounts with local config")
            let updated = try String(contentsOf: login, encoding: .utf8).replacingOccurrences(of: "\"102\"", with: "\"103\"")
            try write(updated, to: login)
            try expectFailure { _ = try steam.activeAccount() }
        }
    }

    private static func rejectOtherLaunchWrapper() throws {
        try fixture { steam, game, payload in
            let config = steam.localConfig(42)
            let text = configText(options: "\"/some/other/launcher\" %command% -windowed")
            try write(text, to: config)
            let installer = Installer(steam: steam, game: game, checkIdle: {})
            try expectFailure { try installer.install(from: payload) }
            try expect(try Data(contentsOf: config) == Data(text.utf8), "Other launcher left in place")
            try expect(!fm.fileExists(atPath: installer.loaderDirectory.path), "Other launcher blocks payload install")
        }
    }

    private static func undoPayloadWhenConfigChanges() throws {
        try fixture { steam, game, payload in
            let config = steam.localConfig(42)
            let original = configText(options: "-windowed")
            let updated = configText(options: "-fullscreen")
            try write(original, to: config)
            var calls = 0
            let installer = Installer(steam: steam, game: game, checkIdle: {
                calls += 1
                if calls == 3 { try write(updated, to: config) }
            })
            try expectFailure { try installer.install(from: payload) }
            try expect(try Data(contentsOf: config) == Data(updated.utf8), "Concurrent change respected")
            try expect(!fm.fileExists(atPath: installer.loaderDirectory.path), "Payload publication rolled back")
        }
    }

    private static func expect(_ implemented: @autoclosure () throws -> Bool, _ message: String) throws {
        guard try implemented() else { throw InstallError.message("Fixture failed: \(message)") }
    }

    private static func expectFailure(_ operation: () throws -> Void) throws {
        do {
            try operation()
        } catch {
            return
        }
        throw InstallError.message("Fixture unexpectedly succeeded.")
    }

    private static func configText(options: String?, appExists: Bool = true) -> String {
        var fields = "\"UserLocalConfigStore\"\n{\n\t\"Software\"\n\t{\n\t\t\"valve\"\n\t\t{\n\t\t\t\"Steam\"\n\t\t\t{\n\t\t\t\t\"apps\"\n\t\t\t\t{\n"
        fields += "\t\t\t\t\t// Unrelated Steam records\n\t\t\t\t\t\"777\" { \"LaunchOptions\" \"leave other game\" }\n"
        if appExists {
            fields += "\t\t\t\t\t\"1342330\"\n\t\t\t\t\t{\n\t\t\t\t\t\t\"LastPlayed\" \"1\"\n"
            if let options { fields += "\t\t\t\t\t\t\"LaunchOptions\"\t\t" + SteamVdf.quote(options) + "\n" }
            fields += "\t\t\t\t\t}\n"
        }
        return fields + "\t\t\t\t}\n\t\t\t}\n\t\t}\n\t}\n}\n"
    }

    private static func option(_ file: URL) throws -> String? {
        try SteamLaunchOptions(data: Data(contentsOf: file)).value
    }

    private static func write(_ text: String, to file: URL) throws {
        try fm.createDirectory(at: file.deletingLastPathComponent(), withIntermediateDirectories: true)
        try Data(text.utf8).write(to: file)
    }

    private static func fixture(_ run: (SteamInstallation, URL, URL) throws -> Void) throws {
        let base = fm.temporaryDirectory
            .appendingPathComponent("MGT2 Installer " + UUID().uuidString, isDirectory: true)
            .resolvingSymlinksInPath()
        defer { try? fm.removeItem(at: base) }
        let steam = SteamInstallation(root: base.appendingPathComponent("Steam"))
        let library = base.appendingPathComponent("External Game Library")
        let game = library.appendingPathComponent("steamapps/common/Folder from Manifest/Mad Games Tycoon 2.app")
        let content = game.appendingPathComponent("Contents")
        let gameExecutable = content.appendingPathComponent("MacOS/\(SteamInstallation.gameName)")
        try write("#!/bin/sh\nexit 0\n", to: gameExecutable)
        try fm.setAttributes([.posixPermissions: 0o755], ofItemAtPath: gameExecutable.path)
        try write("ASSEMBLY FIXTURE", to: content.appendingPathComponent("Resources/Data/Managed/Assembly-CSharp.dll"))
        let info = try PropertyListSerialization.data(fromPropertyList: [
            "CFBundleIdentifier": SteamInstallation.gameBundleID,
            "CFBundleExecutable": SteamInstallation.gameName
        ], format: .xml, options: 0)
        try info.write(to: content.appendingPathComponent("Info.plist"))
        try write("\"libraryfolders\" { \"1\" { \"path\" \(SteamVdf.quote(library.path)) } }",
                  to: steam.root.appendingPathComponent("steamapps/libraryfolders.vdf"))
        try write("\"AppState\" { \"installdir\" \"Folder from Manifest\" }",
                  to: library.appendingPathComponent("steamapps/appmanifest_1342330.acf"))
        try write("\"users\" { \"\(SteamInstallation.steamIDBase + 42)\" { \"MostRecent\" \"1\" } }",
                  to: steam.root.appendingPathComponent("config/loginusers.vdf"))
        try write(configText(options: "other account option"), to: steam.localConfig(43))
        let payload = base.appendingPathComponent("PineconeLoader")
        for file in ["launch.sh", "libdoorstop.dylib", "core/Mgt2.Loader.dll", "core/Mgt2.Api.dll", "core/0Harmony.dll"] {
            try write("PAYLOAD FIXTURE", to: payload.appendingPathComponent(file))
        }
        // The tests only edit their own temporary Steam tree.
        try write(configText(options: nil), to: steam.localConfig(42))
        try run(steam, game, payload)
    }
}
