import Foundation
import CryptoKit
import Security

struct Entry {
    let id: String
    let date: Date
    let text: String
    let status: String
    let hasAudio: Bool

    // Only the display label is localized; journal status codes are stable.
    var statusTitle: String {
        switch status {
        case "draft": return L10n.draft
        case "recording": return L10n.recording
        case "failed": return L10n.failed
        default: return ""
        }
    }
}

final class Store: @unchecked Sendable {
    private struct Record: Codable, Equatable {
        let id: String
        let date: Date
        var text: String
        var status: String
        var bytes: Int // encrypted file length, checkpointed with the index
    }

    private enum Failure: Error { case keychain(OSStatus), invalidEntry, noAudio, limit, damaged, test }
    private static let service = "org.rechdictation.desktop"
    private static let limit = 256 * 1024 * 1024
    private static let frameOverhead = 4 + 12 + 16 // length, GCM nonce, tag
    private static let day: TimeInterval = 86400
    private static let indexName = "index.gcm"
    private let root: URL
    private let key: SymmetricKey
    private let lock = NSLock()
    private var records: [Record] = [] // newest first
    private var needsSweep = true

    static func journalDirectory(create: Bool) throws -> URL {
        try FileManager.default.url(for: .applicationSupportDirectory, in: .userDomainMask,
                                    appropriateFor: nil, create: create)
            .appendingPathComponent(service).appendingPathComponent("Journal", isDirectory: true)
    }

    convenience init() throws {
        var dir = try Self.journalDirectory(create: true)
        let exists = FileManager.default.fileExists(atPath: dir.appendingPathComponent(Self.indexName).path)
        try self.init(root: dir, key: Self.loadKey(create: !exists))
        var flags = URLResourceValues()
        flags.isExcludedFromBackup = true
        try? dir.setResourceValues(flags)
    }

    convenience init(temporary root: URL) throws {
        try self.init(root: root, key: SymmetricKey(size: .bits256))
    }

    private static func loadKey(create: Bool) throws -> SymmetricKey {
        let query: [String: Any] = [kSecClass as String: kSecClassGenericPassword,
                                    kSecAttrService as String: service,
                                    kSecAttrAccount as String: "journal-v1"]
        var lookup = query
        lookup[kSecReturnData as String] = true
        var result: CFTypeRef?
        let status = SecItemCopyMatching(lookup as CFDictionary, &result)
        if status == errSecSuccess {
            guard let data = result as? Data, data.count == 32 else { throw Failure.damaged }
            return SymmetricKey(data: data)
        }
        guard status == errSecItemNotFound, create else { throw Failure.keychain(status) }
        let key = SymmetricKey(size: .bits256)
        var item = query
        item[kSecValueData as String] = key.withUnsafeBytes { Data($0) }
        item[kSecAttrAccessible as String] = kSecAttrAccessibleWhenUnlockedThisDeviceOnly
        let added = SecItemAdd(item as CFDictionary, nil)
        if added == errSecDuplicateItem { return try loadKey(create: false) }
        guard added == errSecSuccess else { throw Failure.keychain(added) }
        return key
    }

    private var indexURL: URL { root.appendingPathComponent(Self.indexName) }
    private func sound(_ id: String) -> URL { root.appendingPathComponent(id + ".pcm.gcm") }

    private init(root: URL, key: SymmetricKey) throws {
        self.root = root
        self.key = key
        let fm = FileManager.default
        try fm.createDirectory(at: root, withIntermediateDirectories: true, attributes: [.posixPermissions: 0o700])
        let exists = fm.fileExists(atPath: indexURL.path)
        if exists {
            let data = try open(Data(contentsOf: indexURL), "index")
            records = try JSONDecoder().decode([Record].self, from: data)
        }
        var next = records
        for i in next.indices {
            let r = next[i]
            let url = sound(r.id)
            if !fm.fileExists(atPath: url.path) {
                next[i].bytes = 0
            } else if r.status == "recording" {
                // Only an unfinished stream may extend past its last index checkpoint.
                let size = try readFrames(r, recovering: true).size
                let file = try FileHandle(forWritingTo: url)
                defer { try? file.close() }
                try file.truncate(atOffset: UInt64(size))
                next[i].bytes = size
            }
            if r.status == "recording" { next[i].status = "draft" }
        }
        if !exists || next != records { try commit(next) }
        try trim()
    }

    private func aad(_ context: String) -> Data { Data("\(Self.service)/journal/v1/\(context)".utf8) }

    private func pcmContext(_ id: String, _ offset: Int) -> String { "pcm/\(id)/\(offset)" }

    private func seal(_ data: Data, _ context: String) throws -> Data {
        let box = try AES.GCM.seal(data, using: key, authenticating: aad(context))
        guard let combined = box.combined else { throw Failure.damaged }
        return combined
    }

    private func open(_ data: Data, _ context: String) throws -> Data {
        try AES.GCM.open(AES.GCM.SealedBox(combined: data), using: key, authenticating: aad(context))
    }

    private func commit(_ next: [Record]) throws {
        try seal(JSONEncoder().encode(next), "index").write(to: indexURL, options: .atomic)
        records = next
    }

    // Commit removals first. A crash before unlink leaves only an orphan, swept on launch.
    private func sweep() throws {
        needsSweep = true
        let live = Set(records.filter { $0.bytes > 0 }.map { sound($0.id).lastPathComponent })
        let fm = FileManager.default
        for name in try fm.contentsOfDirectory(atPath: root.path) where name.hasSuffix(".pcm.gcm") {
            if !live.contains(name), UUID(uuidString: String(name.dropLast(8))) != nil {
                try fm.removeItem(at: root.appendingPathComponent(name))
            }
        }
        needsSweep = false
    }

    private func trim(reserving: Int = 0, now: Date = Date()) throws {
        var next = Array(records.filter { now.timeIntervalSince($0.date) < 30 * Self.day }.prefix(50))
        var used = reserving
        for i in next.indices where next[i].bytes > 0 {
            if now.timeIntervalSince(next[i].date) >= 3 * Self.day {
                next[i].bytes = 0
            } else {
                used += next[i].bytes
                if used > Self.limit { next[i].bytes = 0 } // evict oldest first
            }
        }
        if next != records {
            try commit(next)
            needsSweep = true
        }
        if needsSweep { try sweep() }
    }

    func prune() throws {
        lock.lock(); defer { lock.unlock() }
        needsSweep = true
        try trim()
    }

    func list() -> [Entry] {
        lock.lock(); defer { lock.unlock() }
        try? trim()
        let now = Date()
        return records.compactMap { r in
            let age = now.timeIntervalSince(r.date)
            guard age < 30 * Self.day else { return nil }
            return Entry(id: r.id, date: r.date, text: r.text, status: r.status,
                         hasAudio: r.bytes > 0 && age < 3 * Self.day)
        }
    }

    func begin() throws -> String {
        lock.lock(); defer { lock.unlock() }
        try trim()
        let id = UUID().uuidString
        var next = Array(records.prefix(49))
        for i in next.indices where next[i].status == "recording" { next[i].status = "draft" }
        next.insert(Record(id: id, date: Date(), text: "", status: "recording", bytes: 0), at: 0)
        try commit(next)
        if next.count == 50 { try sweep() }
        return id
    }

    // Frames: UInt32 big-endian length, then nonce | ciphertext | tag. The authenticated
    // byte offset prevents reordering or substituting frames from another dictation.
    private func readFrames(_ r: Record, recovering: Bool) throws -> (pcm: Data, size: Int) {
        let data = try Data(contentsOf: sound(r.id), options: .mappedIfSafe)
        guard data.count <= Self.limit, recovering || data.count == r.bytes else { throw Failure.damaged }
        var pcm = Data()
        if !recovering { pcm.reserveCapacity(data.count) }
        var offset = 0
        while offset + 4 <= data.count {
            let size: Int = data[offset..<(offset + 4)].reduce(0) { ($0 << 8) | Int($1) }
            let end = offset + 4 + size
            guard end - offset > Self.frameOverhead, end <= data.count else { break }
            let box = Data(data[(offset + 4)..<end])
            do {
                let chunk = try open(box, pcmContext(r.id, offset))
                if !recovering { pcm.append(chunk) }
            } catch {
                if recovering { break } // never return unauthenticated bytes
                throw error
            }
            offset = end
        }
        guard recovering || offset == data.count else { throw Failure.damaged }
        return (pcm, offset)
    }

    func append(_ id: String, _ bytes: Data) throws {
        lock.lock(); defer { lock.unlock() }
        guard let r = records.first, r.id == id, r.status == "recording" else { throw Failure.invalidEntry }
        guard !bytes.isEmpty else { return }
        let now = Date()
        guard now.timeIntervalSince(r.date) < 3 * Self.day,
              bytes.count <= Self.limit - r.bytes - Self.frameOverhead else { throw Failure.limit }
        let box = try seal(bytes, pcmContext(id, r.bytes))
        var length = UInt32(box.count).bigEndian
        var frame = withUnsafeBytes(of: &length) { Data($0) }
        frame.append(box)
        try trim(reserving: frame.count, now: now)
        let url = sound(id)
        if r.bytes == 0 {
            try frame.write(to: url, options: .atomic)
        } else {
            let file = try FileHandle(forWritingTo: url)
            defer { try? file.close() }
            guard try file.seekToEnd() == UInt64(r.bytes) else { throw Failure.damaged }
            do { try file.write(contentsOf: frame) } catch {
                try? file.truncate(atOffset: UInt64(r.bytes))
                throw error
            }
        }
        records[0].bytes += frame.count
    }

    func save(_ id: String, _ text: String, _ status: String) throws {
        lock.lock(); defer { lock.unlock() }
        try trim()
        guard let i = records.firstIndex(where: { $0.id == id }),
              ["recording", "done", "draft", "failed"].contains(status),
              status != "recording" || i == 0 else { throw Failure.invalidEntry }
        var next = records
        next[i].text = text
        next[i].status = status
        try commit(next)
    }

    func audio(_ id: String) throws -> Data {
        lock.lock(); defer { lock.unlock() }
        try trim()
        guard let r = records.first(where: { $0.id == id }), r.bytes > 0 else { throw Failure.noAudio }
        return try readFrames(r, recovering: false).pcm
    }

    func delete(_ id: String) throws {
        lock.lock(); defer { lock.unlock() }
        try commit(records.filter { $0.id != id })
        try sweep()
    }

    static func selfTest() throws {
        let fm = FileManager.default
        let dir = fm.temporaryDirectory.appendingPathComponent(UUID().uuidString, isDirectory: true)
        defer { try? fm.removeItem(at: dir) }
        let store = try Store(temporary: dir)
        let id = try store.begin()
        let pcm = Data([0, 1, 255, 0, 12, 34])
        try store.append(id, pcm.prefix(2))
        try store.append(id, pcm.dropFirst(2))
        guard try store.audio(id) == pcm else { throw Failure.test }
        // Simulate exit in the middle of the next frame, without saving a final status.
        let file = try FileHandle(forWritingTo: store.sound(id))
        _ = try file.seekToEnd()
        try file.write(contentsOf: Data([0, 0, 0, 40, 1]))
        try file.close()
        let recovered = try Store(root: dir, key: store.key)
        guard recovered.list().first?.status == "draft", try recovered.audio(id) == pcm else { throw Failure.test }
        try recovered.save(id, "", "failed")
        guard try recovered.audio(id) == pcm else { throw Failure.test }
        let text = "Проверка — test 🗣"
        try recovered.save(id, text, "done")
        let reopened = try Store(root: dir, key: store.key)
        guard let entry = reopened.list().first, entry.id == id, entry.text == text,
              entry.status == "done", entry.hasAudio, try reopened.audio(id) == pcm else { throw Failure.test }
        try reopened.trim(now: entry.date.addingTimeInterval(3 * day))
        guard reopened.list().first?.hasAudio == false else { throw Failure.test }
        try reopened.trim(now: entry.date.addingTimeInterval(30 * day))
        guard reopened.list().isEmpty else { throw Failure.test }
        let last = try reopened.begin()
        try reopened.append(last, pcm)
        let other = try reopened.begin()
        try reopened.append(other, pcm)
        // Same length and offset, different entry: authentication must fail.
        try Data(contentsOf: reopened.sound(last)).write(to: reopened.sound(other), options: .atomic)
        guard (try? reopened.audio(other)) == nil else { throw Failure.test }
        try reopened.delete(other)
        try reopened.delete(last)
        guard reopened.list().isEmpty, !fm.fileExists(atPath: reopened.sound(last).path) else { throw Failure.test }
        for n in 0..<51 {
            let key = try reopened.begin()
            try reopened.save(key, String(n), n % 2 == 0 ? "draft" : "done")
            guard reopened.list().count == min(50, n + 1) else { throw Failure.test }
        }
        let kept = try Store(root: dir, key: reopened.key).list()
        guard kept.count == 50, kept.first?.text == "50", kept.last?.text == "1" else { throw Failure.test }
        print("PASS retention: 51 mixed drafts and completed -> 50 after reopen")
    }
}
