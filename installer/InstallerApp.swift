import AppKit
import Foundation
import UniformTypeIdentifiers

@main
@MainActor
struct InstallerApp {
    static func main() {
        let app = NSApplication.shared
        app.setActivationPolicy(.regular)
        app.activate(ignoringOtherApps: true)

        let action = NSAlert()
        action.messageText = "MGT2 Mod Loader"
        action.informativeText = "Install or remove the loader for Mad Games Tycoon 2 on Steam. Quit the game and Steam before making changes."
        action.addButton(withTitle: "Install")
        action.addButton(withTitle: "Uninstall")
        action.addButton(withTitle: "Cancel")
        let selection = action.runModal()
        guard selection == .alertFirstButtonReturn || selection == .alertSecondButtonReturn else { return }

        do {
            try checkIdle()
            let steam = SteamInstallation(
                root: FileManager.default.homeDirectoryForCurrentUser
                    .appendingPathComponent("Library/Application Support/Steam", isDirectory: true)
            )
            guard let game = try selectGame(in: steam) else { return }
            let installer = Installer(steam: steam, game: game, checkIdle: checkIdle)
            if selection == .alertFirstButtonReturn {
                guard let payload = Bundle.main.url(forResource: Installer.folderName, withExtension: nil) else {
                    throw InstallError.message("This installer package has no loader payload.")
                }
                try installer.install(from: payload)
                finish(
                    "MGT2 Mod Loader installed",
                    detail: "Open Steam and click Play in the Mad Games Tycoon 2 Library page.",
                    folder: installer.loaderDirectory
                )
            } else {
                try installer.uninstall()
                finish(
                    "MGT2 Mod Loader removed",
                    detail: "Steam will now launch the game directly. Your mods and their settings are still in the loader folder.",
                    folder: installer.loaderDirectory
                )
            }
        } catch {
            let alert = NSAlert()
            alert.alertStyle = .warning
            alert.messageText = "MGT2 Mod Loader"
            alert.informativeText = error.localizedDescription
            alert.addButton(withTitle: "OK")
            alert.runModal()
        }
    }

    static func checkIdle() throws {
        let running = NSWorkspace.shared.runningApplications
        guard !running.contains(where: {
            $0.bundleIdentifier == "com.valvesoftware.steam" ||
            $0.bundleIdentifier == SteamInstallation.gameBundleID ||
            $0.executableURL?.lastPathComponent == "steam_osx"
        }) else {
            throw InstallError.message("Quit Mad Games Tycoon 2 and Steam completely, then reopen the installer.")
        }
    }

    static func selectGame(in steam: SteamInstallation) throws -> URL? {
        let games = try steam.findGames()
        if games.count == 1 { return games[0] }

        let chooser = NSOpenPanel()
        chooser.message = games.isEmpty
            ? "Select Mad Games Tycoon 2.app from your Steam library."
            : "Select the Steam copy of Mad Games Tycoon 2 to use."
        chooser.prompt = "Select Game"
        chooser.canChooseFiles = true
        chooser.canChooseDirectories = false
        chooser.treatsFilePackagesAsDirectories = false
        chooser.allowsMultipleSelection = false
        chooser.allowedContentTypes = [.applicationBundle]
        chooser.directoryURL = games.first?.deletingLastPathComponent()
        guard chooser.runModal() == .OK, let game = chooser.url?.resolvingSymlinksInPath() else { return nil }
        try steam.validateGame(game)
        return game
    }

    static func finish(_ title: String, detail: String, folder: URL) {
        let alert = NSAlert()
        alert.messageText = title
        alert.informativeText = detail
        alert.addButton(withTitle: "Done")
        alert.addButton(withTitle: "Show Folder")
        if alert.runModal() == .alertSecondButtonReturn {
            NSWorkspace.shared.activateFileViewerSelecting([folder])
        }
    }
}
