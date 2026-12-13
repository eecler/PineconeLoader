import AppKit
import SwiftUI
import UniformTypeIdentifiers

// Command Line Tools may lack the SwiftUI.State macro plugin. Select the property wrapper.
private typealias ViewState<Value> = SwiftUI.State<Value>

@main
struct InstallerApp: App {
    var body: some Scene {
        Window("PineconeLoader", id: "installer") {
            InstallerView()
        }
        .windowResizability(.contentSize)
        .windowStyle(.hiddenTitleBar)
    }
}

private struct InstallerView: View {
    private let steam = SteamInstallation(root: FileManager.default.homeDirectoryForCurrentUser
        .appendingPathComponent("Library/Application Support/Steam", isDirectory: true))
    private let version = Bundle.main.infoDictionary!["CFBundleShortVersionString"] as! String
    @ViewState private var game: URL?
    @ViewState private var installed = false
    @ViewState private var hasModsFolder = false
    @ViewState private var message = ""
    @ViewState private var error = false
    @ViewState private var confirmRemoval = false
    @ViewState private var busy = false

    var body: some View {
        VStack(alignment: .leading, spacing: 20) {
            HStack(spacing: 16) {
                Image(nsImage: NSApp.applicationIconImage)
                    .resizable().scaledToFit().frame(width: 76, height: 76)
                VStack(alignment: .leading, spacing: 4) {
                    Text("PineconeLoader").font(.system(size: 28, weight: .bold, design: .rounded))
                    Text("Mad Games Tycoon 2   ·   Steam   ·   macOS").foregroundStyle(.secondary)
                }
                Spacer()
                Text("v" + version).font(.callout.monospacedDigit()).foregroundStyle(.secondary)
            }
            VStack(alignment: .leading, spacing: 12) {
                HStack {
                    Label(game == nil ? tr("Select game", "Выберите игру")
                          : installed ? tr("Loader installed", "Загрузчик установлен")
                          : tr("Game detected", "Игра найдена"),
                          systemImage: game == nil ? "folder" : "checkmark.circle.fill")
                        .font(.headline).foregroundStyle(game == nil ? Color.secondary : .green)
                    Spacer()
                    Button(tr("Browse…", "Выбрать…"), action: selectGame).disabled(busy)
                }
                Text(game?.path ?? tr("Select Mad Games Tycoon 2.app in your Steam library.",
                                      "Выберите Mad Games Tycoon 2.app в библиотеке Steam."))
                    .font(.callout).foregroundStyle(.secondary).lineLimit(2)
                    .truncationMode(.middle).textSelection(.enabled).help(game?.path ?? "")
            }
            .padding(16)
            .background(.background, in: RoundedRectangle(cornerRadius: 12))
            Label {
                Text(message.isEmpty ? tr("Quit the game and Steam before installing or removing the loader.",
                                        "Перед установкой или удалением закройте игру и полностью выйдите из Steam.") : message)
                    .fixedSize(horizontal: false, vertical: true).textSelection(.enabled)
            } icon: {
                Image(systemName: error ? "exclamationmark.triangle.fill" : "info.circle")
                    .foregroundStyle(error ? Color.orange : .secondary)
            }.frame(minHeight: 34, alignment: .leading)
            HStack {
                Button { if let installer { NSWorkspace.shared.open(installer.mods) } } label: {
                    Label(tr("Open Mods", "Папка Mods"), systemImage: "folder")
                }.disabled(!hasModsFolder)
                Spacer()
                if installed {
                    Button(tr("Remove", "Удалить"), role: .destructive) { confirmRemoval = true }
                }
                Button(installed ? tr("Reinstall", "Переустановить") : tr("Install", "Установить")) {
                    apply(removing: false)
                }.buttonStyle(.borderedProminent).disabled(game == nil)
            }.controlSize(.large).disabled(busy)
            Divider()
            UpdateRow(version: version)
        }
        .padding(26).frame(width: 560)
        .onAppear {
            NSApp.activate(ignoringOtherApps: true)
            do {
                let games = try steam.findGames()
                if games.count == 1 { configure(games[0]) }
            } catch { showError(error) }
        }
        .confirmationDialog(tr("Remove PineconeLoader?", "Удалить PineconeLoader?"),
                            isPresented: $confirmRemoval, titleVisibility: .visible) {
            Button(tr("Remove", "Удалить"), role: .destructive) { apply(removing: true) }
        } message: {
            Text(tr("Mods and their settings will be kept.", "Моды и их настройки сохранятся."))
        }
    }

    private var installer: Installer? {
        game.map { Installer(steam: steam, game: $0, checkIdle: checkIdle) }
    }

    private func configure(_ url: URL) {
        game = url
        installed = installer?.installed ?? false
        hasModsFolder = installer.map { FileManager.default.fileExists(atPath: $0.mods.path) } ?? false
        message = ""
        error = false
    }

    private func showError(_ failure: Error) {
        message = failure.localizedDescription
        error = true
    }

    private func checkIdle() throws {
        guard !NSWorkspace.shared.runningApplications.contains(where: {
            $0.bundleIdentifier == "com.valvesoftware.steam" ||
            $0.bundleIdentifier == SteamInstallation.gameBundleID ||
            $0.executableURL?.lastPathComponent == "steam_osx"
        }) else {
            throw InstallError.message(tr("Quit Mad Games Tycoon 2 and Steam completely, then try again.",
                                          "Закройте игру и выберите «Выйти из Steam» в меню Steam. Затем повторите попытку."))
        }
    }

    private func selectGame() {
        let chooser = NSOpenPanel()
        chooser.message = tr("Select Mad Games Tycoon 2.app in your Steam library.",
                             "Выберите Mad Games Tycoon 2.app в библиотеке Steam.")
        chooser.allowedContentTypes = [.applicationBundle]
        chooser.directoryURL = game?.deletingLastPathComponent()
        guard chooser.runModal() == .OK, let url = chooser.url?.resolvingSymlinksInPath() else { return }
        do {
            try steam.validateGame(url)
            configure(url)
        } catch { showError(error) }
    }

    private func apply(removing: Bool) {
        guard let installer, !busy else { return }
        busy = true
        defer { busy = false }
        do {
            if removing {
                try installer.uninstall()
            } else {
                guard let payload = Bundle.main.resourceURL?.appendingPathComponent(Installer.folderName) else {
                    throw InstallError.message(tr("Missing installer files.", "Не найдены файлы установщика."))
                }
                try installer.install(from: payload)
            }
            configure(installer.game)
            message = removing
                ? tr("Loader removed. Your mods and settings were kept.", "Загрузчик удалён. Моды и настройки сохранены.")
                : tr("Ready. Start the game in Steam and open Mods in the main menu.",
                     "Готово. Запустите игру через Steam и откройте Mods в главном меню.")
        } catch { showError(error) }
    }
}

private struct UpdateRow: View {
    let version: String
    @ViewState private var release: Release?
    @ViewState private var status = ""
    @ViewState private var busy = false
    @ViewState private var fraction: Double?

    var body: some View {
        HStack {
            if let fraction {
                ProgressView(value: fraction).frame(width: 78)
            } else if busy {
                ProgressView().controlSize(.small)
            } else {
                Image(systemName: "arrow.down.circle")
            }
            Text(status).font(.callout).foregroundStyle(.secondary)
                .fixedSize(horizontal: false, vertical: true)
            Spacer()
            Button(release == nil ? tr("Check again", "Проверить") : tr("Download", "Скачать")) {
                Task { await update() }
            }.disabled(busy)
        }.frame(minHeight: 30)
        .task { await update() }
    }

    private func update() async {
        guard !busy else { return }
        busy = true
        defer { busy = false; fraction = nil }
        do {
            if let candidate = release {
                status = tr("Downloading ", "Загрузка ") + candidate.tag
                fraction = 0
                let file = try await candidate.download { fraction = $0 }
                release = nil
                status = tr("Verified. Unzip the new installer and choose Reinstall.",
                            "Архив проверен. Распакуйте его и выберите «Переустановить» в новой версии.")
                NSWorkspace.shared.activateFileViewerSelecting([file])
            } else {
                status = tr("Checking GitHub for updates…", "Проверяем обновления на GitHub…")
                release = try await Release.check(current: version)
                status = release.map { tr("Available on GitHub · ", "Доступно на GitHub · ") + $0.tag }
                    ?? tr("Up to date", "Установлена актуальная версия приложения")
            }
        } catch {
            status = release == nil
                ? tr("Could not check GitHub. Offline installation works.", "GitHub недоступен. Установка работает без интернета.")
                : error.localizedDescription
        }
    }
}
