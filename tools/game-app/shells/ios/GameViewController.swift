// The iPhone shell of one game's app: the game's web bundle (the app's "www" resource folder, from build_game_web.py --mode ios) in the
// phone's own WKWebView at one fixed origin (ccs-app://player), with one reply handler for the game's storage (../BRIDGE.md). Nothing here
// plays the game, draws its screens or reads its saves' contents: the shared page and player do that. No network: every request is
// answered from the app's own resources or refused, and the page cannot navigate anywhere else. Saved progress is brought in or carried
// out only through the system document picker, one file the person chooses.
// UNBUILT SOURCE: no Swift compiler has checked this file and no iPhone has run it (see README.md).
// Copyright (C) 2026 Rance9, GPL-3.0-or-later.
import UIKit
import WebKit
import UniformTypeIdentifiers

final class GameViewController: UIViewController, WKNavigationDelegate, WKScriptMessageHandlerWithReply, UIDocumentPickerDelegate {
    static let scheme = "ccs-app", host = "player"
    private var web: WKWebView!
    private let store = NativeStore(packagedKey: GameViewController.packagedKey())
    private let exchange = Exchange()
    private let queue = DispatchQueue(label: "ccs-bridge")                  // requests answered one after another, in order, off the main thread
    private var picking: (op: String, id: Int64, reply: (Any?, String?) -> Void, temp: URL?)? = nil
    private var background: UIBackgroundTaskIdentifier = .invalid

    /// the storage key of the game this app carries: from its own packaged www/game/manifest.json (written by build_game_web.py)
    static func packagedKey() -> String {
        guard let u = Bundle.main.resourceURL?.appendingPathComponent("www/game/manifest.json"), let d = try? Data(contentsOf: u), d.count <= 4 * 1024 * 1024,
              let o = (try? JSONSerialization.jsonObject(with: d)) as? [String: Any], let m = o["manifest"] as? [String: Any],
              let g = m["game"] as? [String: Any], let k = g["storage_key"] as? String else { return "" }   // no packaged game: every open is refused
        return k
    }

    override func loadView() {
        let conf = WKWebViewConfiguration()
        conf.setURLSchemeHandler(BundleSchemeHandler(), forURLScheme: Self.scheme)
        conf.allowsInlineMediaPlayback = true
        conf.mediaTypesRequiringUserActionForPlayback = .all          // sound starts on the person's first touch, as in a browser
        conf.websiteDataStore = .nonPersistent()                     // the saves are the shell's own files, not web storage
        conf.userContentController.addScriptMessageHandler(self, contentWorld: .page, name: "ccsBridge")
        web = WKWebView(frame: .zero, configuration: conf)
        web.navigationDelegate = self
        web.scrollView.contentInsetAdjustmentBehavior = .never          // the page places itself within the safe areas (env(safe-area-inset-*))
        web.isOpaque = false; web.backgroundColor = .black
        view = web
    }
    override func viewDidLoad() {
        super.viewDidLoad()
        web.load(URLRequest(url: URL(string: "\(Self.scheme)://\(Self.host)/index.html?shell=ios")!))
        let nc = NotificationCenter.default
        nc.addObserver(self, selector: #selector(away), name: UIApplication.willResignActiveNotification, object: nil)   // a call, the lock screen, another app
        nc.addObserver(self, selector: #selector(back), name: UIApplication.didBecomeActiveNotification, object: nil)
    }
    override var prefersStatusBarHidden: Bool { true }
    override var prefersHomeIndicatorAutoHidden: Bool { true }

    // the page is told the app went away; it pauses the game and writes its cartridge save. A short background time is asked for so that
    // save can finish if the app is then sent to the background (iOS may still end it; what was saved before stays)
    @objc private func away() {
        if background == .invalid { background = UIApplication.shared.beginBackgroundTask(withName: "ccs-save") { [weak self] in self?.endBackground() } }
        web.evaluateJavaScript("window.__ccsShellEvent&&window.__ccsShellEvent({event:'away'})", completionHandler: nil)
        DispatchQueue.main.asyncAfter(deadline: .now() + 10) { [weak self] in self?.endBackground() }
    }
    @objc private func back() { endBackground() }   // the game waits for the person (Keep Playing)
    private func endBackground() { if background != .invalid { UIApplication.shared.endBackgroundTask(background); background = .invalid } }

    // only this app's own origin may be shown, in the main frame; anything else is not loaded
    func webView(_ v: WKWebView, decidePolicyFor a: WKNavigationAction, decisionHandler: @escaping (WKNavigationActionPolicy) -> Void) {
        let u = a.request.url
        decisionHandler(u?.scheme == Self.scheme && u?.host == Self.host && u?.port == nil && (a.targetFrame?.isMainFrame ?? false) ? .allow : .cancel)
    }

    // one request from the page, answered only for this app's own game page (index.html) in its main frame
    func userContentController(_ c: WKUserContentController, didReceive m: WKScriptMessage, replyHandler: @escaping (Any?, String?) -> Void) {
        let o = m.frameInfo.securityOrigin
        guard m.frameInfo.isMainFrame, o.protocol == Self.scheme, o.host == Self.host, o.port == 0,
              m.frameInfo.request.url?.path == "/index.html", let json = m.body as? String else { replyHandler(nil, "refused"); return }
        queue.async {
            let r: Bridge.Request
            do { r = try Bridge.parse(json) } catch let e as Bridge.Refused { DispatchQueue.main.async { replyHandler(Bridge.refused(e.id, e.why, e.code), nil) }; return }
            catch { DispatchQueue.main.async { replyHandler(Bridge.refused(0, "Not a request this app answers.", "request"), nil) }; return }
            let answer: String
            do {
                switch r.op {
                case "export", "imports": DispatchQueue.main.async { self.pick(r, replyHandler) }; return
                case "import-read": answer = Bridge.ok(r.id, try self.exchange.take(r.str("name")).base64EncodedString())
                default: answer = Bridge.ok(r.id, try self.store.handle(r))
                }
            } catch let e as Bridge.Refused { answer = Bridge.refused(r.id, e.why, e.code) }
            catch { answer = Bridge.refused(r.id, NSLocalizedString("player.game_view_controller.store_failed", comment: ""), "write") }
            DispatchQueue.main.async {
                if r.op == "quit" { self.web.reload() }   // an iPhone app does not quit itself: the game starts again at its splash
                replyHandler(answer, nil)
            }
        }
    }

    // the system document picker: the person chooses where an export goes, or which file to import
    private func pick(_ r: Bridge.Request, _ reply: @escaping (Any?, String?) -> Void) {
        if picking != nil { reply(Bridge.refused(r.id, NSLocalizedString("player.phone.picker_busy", comment: ""), "busy"), nil); return }
        let p: UIDocumentPickerViewController; var temp: URL? = nil
        if r.op == "export" {
            let fmt = DateFormatter(); fmt.locale = Locale(identifier: "en_US_POSIX"); fmt.dateFormat = "yyyy-MM-dd HHmmss"
            let dir = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
            do { try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: false)
                 let f = dir.appendingPathComponent(String(format: NSLocalizedString("player.hosts_shared.export_file_name", comment: ""), fmt.string(from: Date())) + ".zip"); try (r.bytes ?? Data()).write(to: f, options: [.withoutOverwriting]); temp = f }
            catch { reply(Bridge.refused(r.id, NSLocalizedString("player.game_view_controller.export_not_prepared", comment: ""), "write"), nil); return }
            p = UIDocumentPickerViewController(forExporting: [temp!], asCopy: true)
        } else {
            p = UIDocumentPickerViewController(forOpeningContentTypes: [UTType.zip], asCopy: true)
        }
        p.delegate = self; p.allowsMultipleSelection = false
        picking = (r.op, r.id, reply, temp)
        present(p, animated: true)
    }
    func documentPicker(_ c: UIDocumentPickerViewController, didPickDocumentsAt urls: [URL]) { finishPick(urls.first) }
    func documentPickerWasCancelled(_ c: UIDocumentPickerViewController) { finishPick(nil) }
    private func finishPick(_ u: URL?) {
        guard let p = picking else { return }; picking = nil
        if let t = p.temp { try? FileManager.default.removeItem(at: t.deletingLastPathComponent()) }
        queue.async {
            let answer: String
            if p.op == "export" {
                answer = u == nil ? Bridge.refused(p.id, NSLocalizedString("player.hosts_shared.export_no_place", comment: ""), "cancelled") : Bridge.ok(p.id, ["where": "the place you chose", "name": Exchange.cleanName(u!.lastPathComponent)])
            } else if let u = u {
                do {
                    let size = ((try FileManager.default.attributesOfItem(atPath: u.path))[.size] as? NSNumber)?.int64Value ?? 0
                    if size > Bridge.exchangeMax { throw Bridge.Refused(why: NSLocalizedString("player.hosts_shared.import_too_large", comment: ""), code: "bounds") }
                    answer = Bridge.ok(p.id, try self.exchange.hold(u.lastPathComponent, try Data(contentsOf: u)))
                } catch let e as Bridge.Refused { answer = Bridge.refused(p.id, e.why, e.code) }
                catch { answer = Bridge.refused(p.id, NSLocalizedString("player.hosts_shared.import_read_failed", comment: ""), "write") }
                try? FileManager.default.removeItem(at: u)   // the picker's own copy (asCopy) is not kept
            } else { answer = Bridge.ok(p.id, Exchange.none()) }
            DispatchQueue.main.async { p.reply(answer, nil) }
        }
    }
}

// the app's own files under www/ at ccs-app://player/<path>: plain names only, nothing else
final class BundleSchemeHandler: NSObject, WKURLSchemeHandler {
    private static let seg = try! NSRegularExpression(pattern: "^[A-Za-z0-9][A-Za-z0-9._-]*$")
    func webView(_ v: WKWebView, start t: WKURLSchemeTask) {
        guard let url = t.request.url, url.host == GameViewController.host, url.port == nil, t.request.httpMethod ?? "GET" == "GET",
              let root = Bundle.main.resourceURL?.appendingPathComponent("www") else { fail(t); return }
        var path = url.path; if path.isEmpty || path == "/" { path = "/index.html" }
        let segs = path.dropFirst().split(separator: "/", omittingEmptySubsequences: false).map(String.init)
        guard !segs.isEmpty, segs.count <= 8, segs.allSatisfy({ s in !s.hasSuffix(".") && Self.seg.firstMatch(in: s, range: NSRange(s.startIndex..., in: s)) != nil }) else { fail(t); return }
        let f = segs.reduce(root) { $0.appendingPathComponent($1) }
        guard let data = try? Data(contentsOf: f) else { fail(t); return }
        let r = HTTPURLResponse(url: url, statusCode: 200, httpVersion: "HTTP/1.1", headerFields: ["Content-Type": Self.type(f.pathExtension), "Cache-Control": "no-store", "X-Content-Type-Options": "nosniff"])!
        t.didReceive(r); t.didReceive(data); t.didFinish()
    }
    func webView(_ v: WKWebView, stop t: WKURLSchemeTask) {}
    private func fail(_ t: WKURLSchemeTask) { t.didFailWithError(NSError(domain: NSURLErrorDomain, code: NSURLErrorFileDoesNotExist)) }
    static func type(_ ext: String) -> String {
        switch ext.lowercased() { case "html": return "text/html"; case "js": return "text/javascript"; case "css": return "text/css"; case "wasm": return "application/wasm"
        case "json": return "application/json"; case "png": return "image/png"; case "txt", "md": return "text/plain"; default: return "application/octet-stream" }
    }
}
