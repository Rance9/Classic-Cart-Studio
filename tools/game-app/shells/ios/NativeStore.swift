// The game's storage for the page (../BRIDGE.md): the app's own Application Support/CCS/<storage key>/Local/data, with the same rules the
// Windows store applies (save-store.js): plain names only, no symbolic link anywhere, at most 4000 files and 256 MiB, 16 MiB a write, and a
// write completed to "<name>.writing", flushed, then moved over the file. Only the game this app carries may be opened (its storage key,
// read from the app's own packaged game). Requests reach it already checked (Bridge.parse).
// UNBUILT SOURCE: no Swift compiler has checked this file (see README.md).
// Copyright (C) 2026 Rance9, GPL-3.0-or-later.
import Foundation

final class NativeStore {
    static let files = 4000, bytes: Int64 = 256 * 1024 * 1024, depth = 8
    private static func re(_ p: String, _ o: NSRegularExpression.Options = []) -> NSRegularExpression { try! NSRegularExpression(pattern: p, options: o) }
    private static let seg = re("^[A-Za-z0-9][A-Za-z0-9._-]*$"), key = re("^[a-z0-9](?:[a-z0-9-]{0,46}[a-z0-9])?$")
    private static let reserved = re("^(con|prn|aux|nul|com[0-9]|lpt[0-9])(\\..*)?$", .caseInsensitive)
    private static func m(_ r: NSRegularExpression, _ s: String) -> Bool { r.firstMatch(in: s, range: NSRange(s.startIndex..., in: s)) != nil }
    private let fm = FileManager.default
    private let packagedKey: String
    private var data: URL? = nil
    private let lock = NSLock()
    init(packagedKey: String) { self.packagedKey = packagedKey }

    private func no(_ why: String, _ code: String) -> Bridge.Refused { Bridge.Refused(why: why, code: code) }

    /// one checked request: open, limits, list, get, put, del, move, quit
    func handle(_ r: Bridge.Request) throws -> Any {
        lock.lock(); defer { lock.unlock() }   // one request at a time: the room counted for a write is the room it uses
        switch r.op {
        case "open": try open(r.str("key")); return NSNull()
        case "limits": try need(); return ["files": Self.files, "bytes": Self.bytes]
        case "list": try need(); return try list().map { ["path": $0.0, "size": $0.1] }
        case "get": try need(); if let f = try file(r.str("p"), create: false), fm.fileExists(atPath: f.path) { return try read(f, Int64(Bridge.write)).base64EncodedString() }; return NSNull()
        case "put": try need(); guard let b = r.bytes else { throw Bridge.malformed(r.id) }; return try put(r.str("p"), b)
        case "del": try need(); if let f = try file(r.str("p"), create: false), fm.fileExists(atPath: f.path) { try fm.removeItem(at: f) }; return true
        case "move": try need(); return try move(r.str("p"), r.str("to"))
        case "quit": return true
        default: throw Bridge.malformed(r.id)
        }
    }

    private func open(_ k: String) throws {
        guard Self.m(Self.key, k) else { throw no("This game's storage name is not one the app uses.", "name") }
        guard k == packagedKey else { throw no("This app keeps the saves of its own game only.", "name") }
        if data != nil { return }
        let support = try fm.url(for: .applicationSupportDirectory, in: .userDomainMask, appropriateFor: nil, create: true)
        data = try realDirs(support, ["CCS", k, "Local", "data"], create: true)
    }
    private func need() throws { if data == nil { throw no("No save folder is open.", "store") } }
    private func isLink(_ u: URL) -> Bool { ((try? fm.attributesOfItem(atPath: u.path))?[.type] as? FileAttributeType) == .typeSymbolicLink }
    private func isDir(_ u: URL) -> Bool { ((try? fm.attributesOfItem(atPath: u.path))?[.type] as? FileAttributeType) == .typeDirectory }
    /// base/a/b each a real folder (made when missing when create is set); a link anywhere is refused, never followed
    private func realDirs(_ base: URL, _ segs: [String], create: Bool) throws -> URL? {
        var p = base
        for s in segs {
            p = p.appendingPathComponent(s)
            if isLink(p) { throw no("This game's save folder leads somewhere else through a link, so the app does not use it. Nothing was read or changed there.", "redirect") }
            if !fm.fileExists(atPath: p.path) { if !create { return nil }; try fm.createDirectory(at: p, withIntermediateDirectories: false) }
            if !isDir(p) { throw no("This game's save folder has a file where a folder belongs.", "notdir") }
        }
        return p
    }
    private func file(_ p: String, create: Bool) throws -> URL? {
        guard p.hasPrefix("/data/"), p.count <= 400 else { throw no("This save path is not one the player uses.", "name") }
        let segs = p.dropFirst(6).split(separator: "/", omittingEmptySubsequences: false).map(String.init)
        guard !segs.isEmpty, segs.count <= Self.depth, segs.allSatisfy({ Self.m(Self.seg, $0) && !$0.hasSuffix(".") && !Self.m(Self.reserved, $0) && !$0.hasSuffix(".writing") })
        else { throw no("This save path is not one the player uses.", "name") }
        guard let root = data else { throw no("No save folder is open.", "store") }
        guard let dir = segs.count > 1 ? try realDirs(root, Array(segs.dropLast()), create: create) : root else { return nil }
        let f = dir.appendingPathComponent(segs.last!)
        if isLink(f) { throw no("This save leads somewhere else through a link, so the app does not use it.", "redirect") }
        if fm.fileExists(atPath: f.path) && isDir(f) { throw no("This save is not a plain file.", "notfile") }
        return f
    }
    private func list() throws -> [(String, Int64)] {
        var out: [(String, Int64)] = [], total: Int64 = 0
        func walk(_ d: URL, _ rel: String, _ depth: Int) throws {
            for n in try fm.contentsOfDirectory(atPath: d.path) {
                let c = d.appendingPathComponent(n), shown = rel + "/" + n
                if isLink(c) { throw no("This game's save folder holds a link, so the app does not read it. Nothing was read or changed there.", "redirect") }
                if isDir(c) { if depth >= Self.depth { throw no("This game's save folder is nested too deeply.", "bounds") }; try walk(c, shown, depth + 1); continue }
                if n.hasSuffix(".writing") { continue }
                let sz = ((try fm.attributesOfItem(atPath: c.path))[.size] as? NSNumber)?.int64Value ?? 0; total += sz
                if out.count >= Self.files || total > Self.bytes { throw no("This game's save folder holds more than the player reads.", "bounds") }
                out.append(("/data" + shown, sz))
            }
        }
        guard let root = data else { throw no("No save folder is open.", "store") }
        try walk(root, "", 1); return out
    }
    private func put(_ p: String, _ b: Data) throws -> Bool {
        guard b.count <= Bridge.write else { throw no("This save is larger than the player writes.", "bounds") }
        let now = try list(), total = now.reduce(Int64(0)) { $0 + $1.1 }
        guard let f = try file(p, create: true) else { throw no("This save path is not one the player uses.", "name") }
        let old = now.first(where: { $0.0 == p })?.1
        if now.count + (old == nil ? 1 : 0) > Self.files || total - (old ?? 0) + Int64(b.count) > Self.bytes { throw no("This game's save folder has no room for this save, so it was not written. The previous save is kept.", "full") }
        let tmp = f.deletingLastPathComponent().appendingPathComponent(f.lastPathComponent + ".writing")
        try? fm.removeItem(at: tmp)
        guard fm.createFile(atPath: tmp.path, contents: nil) else { throw no("This save could not be written. The previous save is kept.", "write") }
        do { let h = try FileHandle(forWritingTo: tmp); try h.write(contentsOf: b); try h.synchronize(); try h.close() } catch { try? fm.removeItem(at: tmp); throw error }
        if fm.fileExists(atPath: f.path) { _ = try fm.replaceItemAt(f, withItemAt: tmp) } else { try fm.moveItem(at: tmp, to: f) }
        return true
    }
    private func move(_ a: String, _ b: String) throws -> Bool {
        guard let fa = try file(a, create: false), fm.fileExists(atPath: fa.path) else { throw no("This save is not there.", "missing") }
        guard let fb = try file(b, create: true) else { throw no("This save path is not one the player uses.", "name") }
        if fm.fileExists(atPath: fb.path) { throw no("A save with that name already exists.", "exists") }
        try fm.moveItem(at: fa, to: fb); return true
    }
    private func read(_ f: URL, _ max: Int64) throws -> Data {
        let sz = ((try fm.attributesOfItem(atPath: f.path))[.size] as? NSNumber)?.int64Value ?? 0
        if sz > max { throw no("This save is larger than the player reads.", "bounds") }
        return try Data(contentsOf: f)
    }
}
