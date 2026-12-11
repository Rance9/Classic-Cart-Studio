// The bridge's request contract (../BRIDGE.md), checked before anything is read or changed, as the Android shell checks it (Bridge.java):
// one JSON object with exactly the fields its operation names, each of its type; a numbered request (id a whole number from 1); bytes as
// canonical base64 whose length is checked before it is decoded. A request that is not exactly that is refused, never guessed at: a
// missing or broken payload is never an empty write. An explicitly empty payload ("b64": "") is a valid empty file for put; an export is
// never empty. (JSONSerialization keeps the last of two fields with one name; the page never sends such a request.)
// UNBUILT SOURCE: no Swift compiler has checked this file (see README.md).
// Copyright (C) 2026 Rance9, GPL-3.0-or-later.
import Foundation

enum Bridge {
    static let write = 16 * 1024 * 1024
    static let exchangeMax: Int64 = 256 * 1024 * 1024 + 1024 * 1024
    static let maxID: Int64 = 9_007_199_254_740_991
    static let fields: [String: Set<String>] = [
        "open": ["key"], "limits": [], "list": [], "get": ["p"], "put": ["p", "b64"], "del": ["p"], "move": ["p", "to"],
        "export": ["b64"], "imports": [], "import-read": ["name"], "quit": [],
    ]
    static func b64Max(_ bytes: Int64) -> Int { Int(4 * ((bytes + 2) / 3)) }
    static let maxChars = b64Max(exchangeMax) + 4096

    struct Request { let id: Int64; let op: String; let q: [String: Any]; var bytes: Data? = nil; func str(_ k: String) -> String { q[k] as? String ?? "" } }
    struct Refused: Error { let why: String; let code: String; var id: Int64 = 0 }
    static func malformed(_ id: Int64 = 0) -> Refused { Refused(why: "Not a request this app answers.", code: "request", id: id) }

    /// a whole JSON number (not a boolean, not a fraction) within 1...maxID
    private static func wholeID(_ v: Any?) -> Int64? {
        guard let n = v as? NSNumber, CFGetTypeID(n) != CFBooleanGetTypeID(), !CFNumberIsFloatType(n) else { return nil }
        let x = n.int64Value; return x >= 1 && x <= maxID ? x : nil
    }
    static func parse(_ json: String) throws -> Request {
        guard json.utf8.count <= maxChars, let o = try? JSONSerialization.jsonObject(with: Data(json.utf8)), let q = o as? [String: Any] else { throw malformed() }
        guard let id = wholeID(q["id"]) else { throw malformed() }
        guard let op = q["op"] as? String, let want = fields[op] else { throw malformed(id) }
        guard Set(q.keys) == want.union(["id", "op"]) else { throw malformed(id) }   // exactly its fields: none missing, none extra
        for k in want where !(q[k] is String) { throw malformed(id) }
        var r = Request(id: id, op: op, q: q)
        if op == "put" { r.bytes = try decode(r.str("b64"), Int64(write), id, nonEmpty: false) }
        if op == "export" { r.bytes = try decode(r.str("b64"), exchangeMax, id, nonEmpty: true) }
        return r
    }
    /// canonical base64 of at most max bytes (its length checked before decoding)
    static func decode(_ s: String, _ max: Int64, _ id: Int64, nonEmpty: Bool) throws -> Data {
        guard s.utf8.count <= b64Max(max) else { throw Refused(why: NSLocalizedString("player.hosts_shared.save_too_large", comment: ""), code: "bounds", id: id) }
        guard s.utf8.count % 4 == 0, let d = Data(base64Encoded: s), d.base64EncodedString() == s else { throw malformed(id) }
        guard Int64(d.count) <= max else { throw Refused(why: NSLocalizedString("player.hosts_shared.save_too_large", comment: ""), code: "bounds", id: id) }
        if nonEmpty && d.isEmpty { throw Refused(why: NSLocalizedString("player.phone.nothing_to_export", comment: ""), code: "bounds", id: id) }
        return d
    }

    static func encode(_ o: [String: Any]) -> String { String(data: (try? JSONSerialization.data(withJSONObject: o)) ?? Data("{}".utf8), encoding: .utf8) ?? "{}" }
    static func ok(_ id: Int64, _ v: Any) -> String { encode(["id": id, "ok": true, "value": v]) }
    static func refused(_ id: Int64, _ why: String, _ code: String) -> String { encode(["id": id, "ok": false, "why": why, "code": code]) }
}

/// the one file the person chose to import: read once (at most an export's size), held until the page reads it by the name it was shown
final class Exchange {
    private var heldName: String? = nil, held: Data? = nil
    private let lock = NSLock()
    static func cleanName(_ shown: String?) -> String {
        var n = String((shown ?? "").unicodeScalars.filter { $0.value >= 0x20 && $0.value != 0x7f && $0 != "/" && $0 != "\\" }.prefix(116).map(Character.init)).trimmingCharacters(in: .whitespaces)
        if n.lowercased().hasSuffix(".zip") { n = String(n.dropLast(4)).trimmingCharacters(in: .whitespaces) }
        return (n.isEmpty ? NSLocalizedString("player.hosts_shared.chosen_file_name", comment: "") : n) + ".zip"
    }
    func hold(_ shown: String?, _ d: Data) throws -> [String: Any] {
        lock.lock(); defer { lock.unlock() }
        if d.isEmpty { throw Bridge.Refused(why: NSLocalizedString("player.phone.file_empty", comment: ""), code: "bounds") }
        if Int64(d.count) > Bridge.exchangeMax { throw Bridge.Refused(why: NSLocalizedString("player.hosts_shared.import_too_large", comment: ""), code: "bounds") }
        let n = Self.cleanName(shown); heldName = n; held = d
        return ["where": "this phone", "files": [["name": n, "size": d.count]]]
    }
    static func none() -> [String: Any] { ["where": "this phone", "files": [[String: Any]]()] }
    func take(_ name: String) throws -> Data {
        lock.lock(); defer { lock.unlock() }
        guard let d = held, heldName == name else { throw Bridge.Refused(why: NSLocalizedString("player.hosts_shared.import_not_chosen", comment: ""), code: "missing") }
        held = nil; heldName = nil; return d
    }
}
