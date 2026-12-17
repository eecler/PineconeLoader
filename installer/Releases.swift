import CryptoKit
import Foundation

struct Release {
    private struct Metadata: Decodable {
        struct Asset: Decodable {
            let name: String
            let digest: String?
            let size: Int
        }

        let tag_name: String
        let draft: Bool
        let prerelease: Bool
        let assets: [Asset]
    }

    private static let repository = "eecler/PineconeLoader"
    private static let filename = "PineconeLoader-macOS.zip"
    private static let limit = 64 * 1024 * 1024
    private static let invalid = InstallError.message(tr("Invalid release data.", "Некорректные данные релиза."))

    let tag: String
    private let digest: String
    private let size: Int

    private static func version(_ string: String) throws -> [Int] {
        let fields = string.split(separator: ".", omittingEmptySubsequences: false)
        guard fields.count == 3 else { throw invalid }
        return try fields.map { field in
            guard let number = Int(field), number >= 0, String(number) == field else { throw invalid }
            return number
        }
    }

    static func available(in data: Data, current: String) throws -> Release? {
        let metadata = try JSONDecoder().decode(Metadata.self, from: data)
        guard !metadata.draft, !metadata.prerelease else { return nil }
        let tag = metadata.tag_name
        let name = tag.hasPrefix("v") ? String(tag.dropFirst()) : tag
        let base = current.components(separatedBy: "-beta.")[0]
        let installed = try version(base)
        let stable = try version(name)
        guard installed.lexicographicallyPrecedes(stable) || (base != current && installed == stable) else { return nil }
        let candidates = metadata.assets.filter { $0.name == filename }
        guard candidates.count == 1, let asset = candidates.first,
              (1...limit).contains(asset.size), let digest = asset.digest,
              digest.hasPrefix("sha256:"), digest.count == 71,
              digest.dropFirst(7).allSatisfy({ $0.isASCII && $0.isHexDigit }) else { throw invalid }
        return Release(tag: tag, digest: digest.lowercased(), size: asset.size)
    }

    static func check(current: String) async throws -> Release? {
        let api = URL(string: "https://api.github.com/repos/\(repository)/releases/latest")!
        var request = URLRequest(url: api, cachePolicy: .reloadIgnoringLocalCacheData, timeoutInterval: 12)
        request.setValue("PineconeLoader/\(current)", forHTTPHeaderField: "User-Agent")
        request.setValue("application/vnd.github+json", forHTTPHeaderField: "Accept")
        let (data, response) = try await URLSession.shared.data(for: request)
        guard (response as? HTTPURLResponse)?.statusCode == 200 else { throw URLError(.badServerResponse) }
        return try available(in: data, current: current)
    }

    func download(progress: @MainActor (Double) -> Void) async throws -> URL {
        let url = URL(string: "https://github.com/\(Self.repository)/releases/download/\(tag)/\(Self.filename)")!
        let (bytes, response) = try await URLSession.shared.bytes(from: url)
        guard (response as? HTTPURLResponse)?.statusCode == 200, response.url?.scheme == "https" else {
            throw URLError(.badServerResponse)
        }
        var data = Data(capacity: size)
        for try await byte in bytes {
            guard data.count < size else { throw Self.invalid }
            data.append(byte)
            if data.count % 65536 == 0 {
                try Task.checkCancellation()
                await progress(Double(data.count) / Double(size))
            }
        }
        let folder = try FileManager.default.url(for: .downloadsDirectory, in: .userDomainMask, appropriateFor: nil, create: true)
        return try store(data, in: folder)
    }

    func store(_ data: Data, in folder: URL) throws -> URL {
        let hash = SHA256.hash(data: data).map { String(format: "%02x", $0) }.joined()
        guard data.count == size, "sha256:" + hash == digest else {
            throw InstallError.message(tr("SHA-256 mismatch. Download discarded.", "Ошибка проверки SHA-256. Архив отклонён."))
        }
        let output = folder.appendingPathComponent("PineconeLoader-\(tag)-macOS.zip")
        try data.write(to: output, options: .withoutOverwriting)
        return output
    }
}
