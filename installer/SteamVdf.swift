import Foundation

func tr(_ english: String, _ russian: String) -> String {
    Locale.preferredLanguages.first?.hasPrefix("ru") == true ? russian : english
}

enum InstallError: LocalizedError {
    case message(String)

    var errorDescription: String? {
        switch self {
        case .message(let text): return text
        }
    }
}

struct SteamVdf {
    struct Entry {
        let key: String
        let range: Range<Int>
        let value: Value
    }

    indirect enum Value {
        case scalar(String, Range<Int>)
        case object([Entry], Int)

        var text: String? {
            guard case .scalar(let text, _) = self else { return nil }
            return text
        }

        var entries: [Entry]? {
            guard case .object(let entries, _) = self else { return nil }
            return entries
        }

        func child(_ key: String) throws -> Entry? {
            guard let entries else { throw InstallError.message(tr("Unexpected Steam configuration structure.", "Неизвестная структура настроек Steam.")) }
            let matches = entries.filter { $0.key.caseInsensitiveCompare(key) == .orderedSame }
            guard matches.count <= 1 else {
                throw InstallError.message(tr("Steam configuration contains duplicate entries for \(key).", "В настройках Steam повторяется поле \(key)."))
            }
            return matches.first
        }
    }

    let original: Data
    let root: Value

    init(_ original: Data) throws {
        var parser = Parser(bytes: Array(original))
        if parser.bytes.starts(with: [0xef, 0xbb, 0xbf]) { parser.position = 3 }
        self.original = original
        root = try parser.parse(depth: 0)
    }

    static func quote(_ text: String) -> String {
        "\"" + text
            .replacingOccurrences(of: "\\", with: "\\\\")
            .replacingOccurrences(of: "\"", with: "\\\"")
            .replacingOccurrences(of: "\r", with: "\\r")
            .replacingOccurrences(of: "\n", with: "\\n")
            .replacingOccurrences(of: "\t", with: "\\t") + "\""
    }

    private struct Parser {
        let bytes: [UInt8]
        var position = 0

        var next: UInt8? { position < bytes.count ? bytes[position] : nil }

        mutating func skipWhitespace() {
            while let value = next {
                if [9, 10, 13, 32].contains(value) {
                    position += 1
                } else if value == 47 && position + 1 < bytes.count && bytes[position + 1] == 47 {
                    while next != nil && next != 10 { position += 1 }
                } else {
                    return
                }
            }
        }

        mutating func parse(depth: Int) throws -> Value {
            guard depth < 64 else { throw malformed() }
            var entries: [Entry] = []
            while true {
                skipWhitespace()
                let start = position
                guard let value = next else {
                    guard depth == 0 else { throw malformed() }
                    return .object(entries, start)
                }
                if value == 125 {
                    guard depth > 0 else { throw malformed() }
                    position += 1
                    return .object(entries, start)
                }
                let key = try token()
                skipWhitespace()
                let valueStart = position
                if next == 123 {
                    position += 1
                    let value = try parse(depth: depth + 1)
                    entries.append(Entry(key: key, range: start..<position, value: value))
                } else {
                    let text = try token()
                    entries.append(Entry(key: key, range: start..<position, value: .scalar(text, valueStart..<position)))
                }
            }
        }

        mutating func token() throws -> String {
            if next == 34 {
                position += 1
                var result: [UInt8] = []
                while let value = next {
                    position += 1
                    if value == 34 { return String(decoding: result, as: UTF8.self) }
                    guard value == 92, let escaped = next else {
                        result.append(value)
                        continue
                    }
                    position += 1
                    switch escaped {
                    case 34, 92: result.append(escaped)
                    case 114: result.append(13)
                    case 110: result.append(10)
                    case 116: result.append(9)
                    default: result.append(contentsOf: [value, escaped])
                    }
                }
                throw malformed()
            }
            let start = position
            while let value = next, ![9, 10, 13, 32, 123, 125].contains(value) {
                position += 1
            }
            guard position > start else { throw malformed() }
            return String(decoding: bytes[start..<position], as: UTF8.self)
        }

        private func malformed() -> InstallError {
            .message(tr("Steam configuration is malformed near byte \(position).", "Ошибка в настройках Steam в районе байта \(position)."))
        }
    }
}

struct SteamLaunchOptions {
    static let appID = "1342330"
    private let vdf: SteamVdf
    private let app: SteamVdf.Entry?
    private let entry: SteamVdf.Entry?
    private let appsClose: Int

    init(data: Data) throws {
        vdf = try SteamVdf(data)
        var node = vdf.root
        for key in ["UserLocalConfigStore", "Software", "Valve", "Steam", "apps"] {
            guard let child = try node.child(key) else {
                throw InstallError.message(tr("Steam has no game configuration yet. Sign in, open MGT2 in your Steam Library, then quit Steam.", "В Steam ещё нет настроек игры. Войдите в Steam, откройте MGT2 в библиотеке и выйдите из Steam."))
            }
            node = child.value
        }
        guard case .object(_, let close) = node else {
            throw InstallError.message(tr("Steam game configuration has an unknown format.", "Неизвестный формат настроек игры в Steam."))
        }
        appsClose = close
        app = try node.child(Self.appID)
        entry = try app?.value.child("LaunchOptions")
        if let entry, entry.value.text == nil {
            throw InstallError.message(tr("Steam has an unexpected LaunchOptions entry for MGT2.", "Неизвестный формат поля LaunchOptions для MGT2."))
        }
    }

    var value: String? { entry?.value.text }
    var source: Data { vdf.original }

    func updating(to value: String?, removeEmptyApp: Bool = false) -> Data {
        var data = vdf.original
        if let entry, case .scalar(_, let range) = entry.value {
            if let value {
                data.replaceSubrange(range, with: SteamVdf.quote(value).utf8)
            } else if removeEmptyApp, let app, app.value.entries?.count == 1 {
                data.removeSubrange(fullLines(app.range))
            } else {
                data.removeSubrange(fullLines(entry.range))
            }
        } else if let value {
            let separator = data.firstIndex(of: 10).map { $0 > 0 && data[$0 - 1] == 13 } == true ? "\r\n" : "\n"
            let option = "\"LaunchOptions\"\t\t" + SteamVdf.quote(value)
            if let app, case .object(_, let close) = app.value {
                insert([option], before: close, newline: separator, in: &data)
            } else {
                insert(["\"\(Self.appID)\"", "{", "\t" + option, "}"], before: appsClose, newline: separator, in: &data)
            }
        }
        return data
    }

    var appWasMissing: Bool { app == nil }

    private func lineStart(for position: Int) -> Int {
        (vdf.original[..<position].lastIndex(of: 10) ?? -1) + 1
    }

    private func fullLines(_ range: Range<Int>) -> Range<Int> {
        let data = vdf.original
        let start = lineStart(for: range.lowerBound)
        guard let end = data[range.upperBound...].firstIndex(of: 10),
              data[start..<range.lowerBound].allSatisfy({ $0 == 9 || $0 == 32 }),
              data[range.upperBound..<end].allSatisfy({ $0 == 9 || $0 == 13 || $0 == 32 }) else {
            return range
        }
        return start..<(end + 1)
    }

    private func insert(_ lines: [String], before position: Int, newline: String, in data: inout Data) {
        let start = lineStart(for: position)
        let indentation = data[start..<position]
        if indentation.allSatisfy({ $0 == 9 || $0 == 32 }) {
            let prefix = String(decoding: indentation, as: UTF8.self) + "\t"
            data.insert(contentsOf: lines.flatMap { (prefix + $0 + newline).utf8 }, at: start)
        } else {
            data.insert(contentsOf: (" " + lines.joined(separator: " ") + " ").utf8, at: position)
        }
    }
}
