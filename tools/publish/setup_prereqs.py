"""Microsoft's installers that Classic Cart Studio's three Setup downloads carry.

  offline  (one file for x64 and Arm64 Windows): the Microsoft Edge WebView2 Runtime's Evergreen Standalone installers for x64 and ARM64,
           the .NET Framework 4.8 offline installer (x64 Windows) and the .NET Framework 4.8.1 offline installer (Windows 11 on Arm); it
           needs no download on any supported computer.
  x64      (Intel/AMD Windows): the WebView2 Evergreen Bootstrapper and the .NET Framework 4.8 web installer, a few MB together; each
           fetches the large part from Microsoft only on a computer that lacks it.
  arm64    (Windows 11 on Arm): the WebView2 Evergreen Bootstrapper and the .NET Framework 4.8.1 web installer, likewise.
The Arm64 Workbench needs .NET Framework 4.8.1, the first with a native Arm64 runtime. Windows 11 includes it from version 22H2; on the
first Windows 11 (build 22000) Microsoft's 4.8.1 installers add it (their Arm64 package, KB5011048, applies to that build: the web
installer downloads it, the offline installer carries it). Windows 10 on Arm cannot run Classic Cart Studio (installer.iss).

Each file comes from Microsoft's official download link (https://developer.microsoft.com/microsoft-edge/webview2/,
https://dotnet.microsoft.com/download/dotnet-framework/net48 and .../net481), followed only to Microsoft's own download hosts, or is a copy already
downloaded from there; it is kept only when Windows reports its Authenticode signature Valid, embedded, timestamped and by Microsoft
Corporation (tools/companion/authenticode.py). setup-prereqs.json beside them records each file's source, version, size, SHA-256 and
signature; the Setup that carries a file installs that record in its legal folder.
   python setup_prereqs.py <out_dir> --setup offline|x64|arm64 [--from NAME=PATH ...]   (NAME: webview2-x64, webview2-arm64,
       webview2-bootstrapper, netfx48-web, netfx48-offline, netfx481-web, netfx481-offline; a name without --from is downloaded)
Part of Classic Cart Studio: GNU GPL v3 or later."""
from __future__ import annotations
import argparse, ctypes, hashlib, importlib.util, json, os, shutil, sys, time, urllib.request

HERE = os.path.dirname(os.path.abspath(__file__))
_s = importlib.util.spec_from_file_location("ccs_authenticode", os.path.join(HERE, "..", "companion", "authenticode.py")); A = importlib.util.module_from_spec(_s); _s.loader.exec_module(A)
FILES = {
    "webview2-x64": ("MicrosoftEdgeWebView2RuntimeInstallerX64.exe", "https://go.microsoft.com/fwlink/?linkid=2124701"),
    "webview2-arm64": ("MicrosoftEdgeWebView2RuntimeInstallerARM64.exe", "https://go.microsoft.com/fwlink/?linkid=2099616"),
    "webview2-bootstrapper": ("MicrosoftEdgeWebview2Setup.exe", "https://go.microsoft.com/fwlink/p/?LinkId=2124703"),
    "netfx48-web": ("ndp48-web.exe", "https://go.microsoft.com/fwlink/?LinkId=2085155"),
    "netfx48-offline": ("NDP48-x86-x64-AllOS-ENU.exe", "https://go.microsoft.com/fwlink/?linkid=2088631"),
    "netfx481-web": ("NDP481-Web.exe", "https://go.microsoft.com/fwlink/?LinkId=2203304"),
    "netfx481-offline": ("NDP481-x86-x64-AllOS-ENU.exe", "https://go.microsoft.com/fwlink/?linkid=2203305"),
}
SETUPS = {"offline": ("webview2-x64", "webview2-arm64", "netfx48-offline", "netfx481-offline"),
          "x64": ("webview2-bootstrapper", "netfx48-web"),
          "arm64": ("webview2-bootstrapper", "netfx481-web")}
PUBLISHER = ["Microsoft Corporation"]
ALLOWED_HOSTS = ("go.microsoft.com", "msedge.sf.dl.delivery.mp.microsoft.com", "msedge.b.tlu.dl.delivery.mp.microsoft.com", "download.microsoft.com",
                 "download.visualstudio.microsoft.com")


def file_version(path: str) -> str:
    """the file's own version resource (FileVersion), read by Windows (version.dll)"""
    v = ctypes.windll.version; n = v.GetFileVersionInfoSizeW(path, None)
    if not n: return ""
    buf = ctypes.create_string_buffer(n)
    if not v.GetFileVersionInfoW(path, 0, n, buf): return ""
    p = ctypes.c_void_p(); ln = ctypes.c_uint()
    if not v.VerQueryValueW(buf, "\\", ctypes.byref(p), ctypes.byref(ln)): return ""
    ms, ls = ctypes.cast(p.value + 8, ctypes.POINTER(ctypes.c_uint32))[0], ctypes.cast(p.value + 12, ctypes.POINTER(ctypes.c_uint32))[0]
    return f"{ms >> 16}.{ms & 0xFFFF}.{ls >> 16}.{ls & 0xFFFF}"


def download(url: str, dest: str) -> str:
    """Microsoft's link, followed only to Microsoft's own download hosts; returns the final URL"""
    class NoForeign(urllib.request.HTTPRedirectHandler):
        def redirect_request(self, req, fp, code, msg, hdrs, newurl):
            host = urllib.request.urlparse(newurl).hostname or ""
            if not newurl.startswith("https://") or host not in ALLOWED_HOSTS: raise SystemExit(f"refusing a redirect away from Microsoft: {newurl}")
            return super().redirect_request(req, fp, code, msg, hdrs, newurl)
    op = urllib.request.build_opener(NoForeign); final = url
    with op.open(urllib.request.Request(url, headers={"User-Agent": "ClassicCartStudio-build"}), timeout=300) as r, open(dest, "wb") as f:
        final = r.geturl(); shutil.copyfileobj(r, f, 1 << 20)
    return final


def main() -> int:
    ap = argparse.ArgumentParser(); ap.add_argument("out"); ap.add_argument("--setup", required=True, choices=sorted(SETUPS))
    ap.add_argument("--from", dest="src", action="append", default=[]); a = ap.parse_args()
    given = dict(x.split("=", 1) for x in a.src); unknown = set(given) - set(FILES)
    if unknown: raise SystemExit(f"unknown names: {sorted(unknown)}")
    os.makedirs(a.out, exist_ok=True); rec = {"schema": "ccs-setup-prereqs/1", "setup": a.setup, "files": {}}
    for key in SETUPS[a.setup]:
        name, url = FILES[key]; dest = os.path.join(a.out, name); part = dest + ".part"
        # the installed record names the source without a Microsoft download link: a cautious reading of the WebView2 Runtime license's
        # 2(c)(iii) (download sites or shortcuts), while Microsoft's distribution guide describes such links; open for legal
        # review, and not by itself the whole of the license's distribution terms. The link stays in this tool
        if key in given: shutil.copyfile(given[key], part); src = {"source": "acquired directly from Microsoft (a copy of its official download)", "from": os.path.basename(given[key])}
        else: download(url, part); src = {"source": "acquired directly from Microsoft (its official download)", "at": time.strftime("%Y-%m-%dT%H:%M:%SZ", time.gmtime())}
        sig = A.inspect([part])[0]; bad = A.problems(sig, PUBLISHER)
        if bad: os.remove(part); raise SystemExit(f"{name}: not accepted: {'; '.join(bad)}")
        os.replace(part, dest); b = open(dest, "rb").read()
        rec["files"][key] = dict(src, file=name, size=len(b), sha256=hashlib.sha256(b).hexdigest(), file_version=file_version(dest),
                                 signature={"status": sig.get("status"), "subject": sig.get("subject"), "timestamped": sig.get("timestamped"), "not_after": sig.get("not_after")})
        print(f"{key}: {name} {len(b):,} B sha256 {rec['files'][key]['sha256']} version {rec['files'][key]['file_version']} signature {sig.get('status')} ({sig.get('subject')})", flush=True)
    json.dump(rec, open(os.path.join(a.out, "setup-prereqs.json"), "w", encoding="utf-8"), indent=1)
    return 0


if __name__ == "__main__": sys.exit(main())
