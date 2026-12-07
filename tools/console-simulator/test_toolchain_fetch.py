"""The toolchain setup's package fetch (scripts/wsl_setup.sh), run for real against stand-in signed package archives served on this machine.

- a stale index already in the toolchain folder, naming a file the archive no longer has, is refreshed and the version the archive now lists
  is fetched;
- a refresh that fails (archive signed with another key, source unreachable, one of two sources missing) stops the setup before anything is
  fetched, and no earlier index is used instead;
- a file whose SHA-256 is not the one the refreshed index lists is refused, from the primary source and from every fallback mirror;
- primary and fallback fetches record exactly the version and SHA-256 the refreshed index lists;
- a complete toolchain folder needs no network; every apt-get and apt-cache call in the script reads the script's own index.

Linux only (WSL or a CI runner) with apt, gpg and dpkg-deb; nothing is installed, nothing outside one temporary folder is written. On Windows
it runs itself inside WSL.   python3 tools/console-simulator/test_toolchain_fetch.py"""
import email.utils, functools, gzip, hashlib, http.server, json, os, re, shutil, socket, subprocess, sys, tempfile, threading

HERE = os.path.dirname(os.path.abspath(__file__))
SETUP = os.path.join(HERE, "scripts", "wsl_setup.sh")

if os.name == "nt":
    p = subprocess.run(["wsl.exe", "-e", "wslpath", "-a", os.path.abspath(__file__)], capture_output=True, text=True).stdout.strip()
    sys.exit(subprocess.run(["wsl.exe", "-e", "python3", p]).returncode)

ARCH = subprocess.run(["dpkg", "--print-architecture"], capture_output=True, text=True, check=True).stdout.strip()
WORK = tempfile.mkdtemp(prefix="ccs-fetch-")
SERVED = os.path.join(WORK, "www")
os.makedirs(SERVED)
results = []


def run(cmd, **kw):
    return subprocess.run(cmd, capture_output=True, text=True, check=True, **kw).stdout


def sha256(path):
    return hashlib.sha256(open(path, "rb").read()).hexdigest()


class Key:   # one signing key in its own GnuPG home
    def __init__(self, name):
        self.home = os.path.join(WORK, "g" + name)
        os.makedirs(self.home, mode=0o700)
        self.gpg = ["gpg", "--homedir", self.home, "--batch", "--pinentry-mode", "loopback", "--passphrase", ""]
        run(self.gpg + ["--quick-gen-key", "CCS stand-in archive %s <archive-%s@example.invalid>" % (name, name.lower()), "ed25519", "sign", "never"])
        self.file = os.path.join(WORK, "key-%s.gpg" % name)
        open(self.file, "wb").write(subprocess.run(self.gpg + ["--export"], capture_output=True, check=True).stdout)

    def clearsign(self, src, dst):
        run(self.gpg + ["--yes", "--digest-algo", "SHA512", "--clearsign", "-o", dst, src])

    def close(self):
        subprocess.run(["gpgconf", "--homedir", self.home, "--kill", "gpg-agent"], capture_output=True)


def make_deb(pkg, ver, arch, marker):
    """a stand-in package: qemu-user carries a qemu-arm that answers --version; libc6-armhf-cross carries one file. `marker` changes the bytes."""
    root = os.path.join(WORK, "build", "%s-%s-%s" % (pkg, ver, marker))
    os.makedirs(os.path.join(root, "DEBIAN"))
    open(os.path.join(root, "DEBIAN", "control"), "w").write(
        "Package: %s\nVersion: %s\nArchitecture: %s\nMaintainer: CCS stand-in <archive@example.invalid>\n"
        "Description: stand-in package for the toolchain fetch test\n" % (pkg, ver, arch))
    if pkg == "qemu-user":
        f = os.path.join(root, "usr", "bin", "qemu-arm")
        os.makedirs(os.path.dirname(f))
        open(f, "w").write("#!/bin/sh\necho 'qemu-arm version %s stand-in (%s)'\n" % (ver, marker))
        os.chmod(f, 0o755)
    else:
        f = os.path.join(root, "usr", "arm-linux-gnueabihf", "lib", "STAND-IN.txt")
        os.makedirs(os.path.dirname(f))
        open(f, "w").write("stand-in %s %s\n" % (ver, marker))
    out = os.path.join(WORK, "build", "%s_%s_%s.%s.deb" % (pkg, ver.split(":")[-1], arch, marker))
    run(["dpkg-deb", "--root-owner-group", "-Zgzip", "--build", root, out])
    return out


def pool_name(pkg, ver, arch):
    return "pool/main/%s_%s_%s.deb" % (pkg, ver.split(":")[-1], arch)


def publish(name, key, debs, drop=(), replace=None):
    """an archive at SERVED/<name>: its signed index lists `debs` (pkg, ver, arch, file) with their real hashes; afterwards the pool loses the
    files named in `drop` and `replace` swaps listed files for other bytes, as an archive that removed or changed a file after indexing."""
    top = os.path.join(SERVED, name)
    shutil.rmtree(top, ignore_errors=True)
    bin_dir = os.path.join(top, "dists", "test", "main", "binary-" + ARCH)
    os.makedirs(bin_dir)
    os.makedirs(os.path.join(top, "pool", "main"))
    entries = []
    for pkg, ver, arch, f in debs:
        fn = pool_name(pkg, ver, arch)
        shutil.copyfile(f, os.path.join(top, fn))
        data = open(f, "rb").read()
        control = run(["dpkg-deb", "-f", f]).rstrip("\n")
        entries.append("%s\nFilename: %s\nSize: %d\nMD5sum: %s\nSHA256: %s\n" % (control, fn, len(data), hashlib.md5(data).hexdigest(),
                                                                                 hashlib.sha256(data).hexdigest()))
    packages = ("\n".join(entries)).encode()
    open(os.path.join(bin_dir, "Packages"), "wb").write(packages)
    open(os.path.join(bin_dir, "Packages.gz"), "wb").write(gzip.compress(packages, mtime=0))
    lines = []
    for rel in ("main/binary-%s/Packages" % ARCH, "main/binary-%s/Packages.gz" % ARCH):
        p = os.path.join(top, "dists", "test", rel)
        lines.append(" %s %d %s" % (sha256(p), os.path.getsize(p), rel))
    release = os.path.join(top, "dists", "test", "Release")
    open(release, "w").write("Origin: CCS stand-in archive\nLabel: CCS stand-in archive\nSuite: test\nCodename: test\nDate: %s\n"
                             "Architectures: %s\nComponents: main\nSHA256:\n%s\n" % (email.utils.formatdate(usegmt=True), ARCH, "\n".join(lines)))
    key.clearsign(release, os.path.join(top, "dists", "test", "InRelease"))
    for pkg, ver, arch in drop:
        os.remove(os.path.join(top, pool_name(pkg, ver, arch)))
    for (pkg, ver, arch), f in (replace or {}).items():
        shutil.copyfile(f, os.path.join(top, pool_name(pkg, ver, arch)))
    return top


def mirror(name, files):
    """a fallback mirror: {pool path: file}"""
    top = os.path.join(SERVED, name)
    shutil.rmtree(top, ignore_errors=True)
    for rel, f in files.items():
        os.makedirs(os.path.dirname(os.path.join(top, rel)), exist_ok=True)
        shutil.copyfile(f, os.path.join(top, rel))
    return "%s/%s" % (BASE, name)


def sources(name, stanzas):
    p = os.path.join(WORK, name + ".sources")
    open(p, "w").write("\n".join("Types: deb\nURIs: %s\nSuites: %s\nComponents: main\nArchitectures: %s\nSigned-By: %s\n" % (u, s, ARCH, k)
                                 for u, s, k in stanzas))
    return p


def new_prefix(name):
    tc = os.path.join(WORK, "tc-" + name)
    os.makedirs(os.path.join(tc, "zig"))
    z = os.path.join(tc, "zig", "zig")   # zig is not what this test is about: a stand-in that answers `version`
    open(z, "w").write("#!/bin/sh\necho 0.0.0-stand-in\n")
    os.chmod(z, 0o755)
    return tc


def setup(tc, src, mirrors):
    env = dict(os.environ, CCS_SIM_TOOLCHAIN=tc, CCS_SIM_APT_SOURCES=src, CCS_SIM_MIRRORS=" ".join(mirrors), no_proxy="127.0.0.1,localhost",
               NO_PROXY="127.0.0.1,localhost")
    p = subprocess.run(["bash", SETUP], env=env, capture_output=True, text=True, timeout=600)
    return p.returncode, p.stdout + p.stderr


def done(tc, pkg):
    p = os.path.join(tc, "deb", ".%s.done" % pkg)
    return open(p).read().strip() if os.path.exists(p) else None


def debs_in(tc, pkg):
    return sorted(n for n in os.listdir(os.path.join(tc, "dl")) if n.startswith(pkg + "_"))


def indexed_versions(tc, pkg):
    """the versions the toolchain folder's own index lists, read by apt-cache (no cache file written)"""
    a = os.path.join(tc, "apt")
    opts = ["-o", "Dir::State=%s/state" % a, "-o", "Dir::State::status=%s/state/status" % a, "-o", "Dir::Cache=%s/cache" % a, "-o", "Dir::Cache::pkgcache=",
            "-o", "Dir::Cache::srcpkgcache=", "-o", "Dir::Etc::sourcelist=%s/sources.list" % a, "-o", "Dir::Etc::sourceparts=%s/sources.list.d" % a]
    p = subprocess.run(["apt-cache"] + opts + ["show", pkg], capture_output=True, text=True)
    return re.findall(r"^Version: (\S+)$", p.stdout, re.M) if p.returncode == 0 else []


def lists_left(tc):
    d = os.path.join(tc, "apt", "state", "lists")
    return [n for n in os.listdir(d) if "Packages" in n or "Release" in n] if os.path.isdir(d) else []


def check(name, cond, detail=""):
    results.append((name, bool(cond)))
    print(("PASS " if cond else "FAIL ") + name + ("" if cond else "\n     " + detail.replace("\n", "\n     ")))


class Quiet(http.server.SimpleHTTPRequestHandler):
    def log_message(self, *a):
        pass


srv = http.server.ThreadingHTTPServer(("127.0.0.1", 0), functools.partial(Quiet, directory=SERVED))
threading.Thread(target=srv.serve_forever, daemon=True).start()
BASE = "http://127.0.0.1:%d" % srv.server_address[1]
s = socket.socket()
s.bind(("127.0.0.1", 0))
CLOSED = "http://127.0.0.1:%d" % s.getsockname()[1]   # bound, never listening: connections are refused
keyA, keyB = Key("A"), Key("B")
try:
    q1 = make_deb("qemu-user", "1:1.0-1", ARCH, "a")
    q2 = make_deb("qemu-user", "1:1.0-2", ARCH, "a")
    q3 = make_deb("qemu-user", "1:1.0-3", ARCH, "a")
    q3x = make_deb("qemu-user", "1:1.0-3", ARCH, "other-bytes")
    q4 = make_deb("qemu-user", "1:1.0-4", ARCH, "a")
    q4x = make_deb("qemu-user", "1:1.0-4", ARCH, "other-bytes")
    lc = make_deb("libc6-armhf-cross", "2.0-1", "all", "a")
    LC = ("libc6-armhf-cross", "2.0-1", "all", lc)
    NOWHERE = mirror("empty-mirror", {})

    # 1. primary fetch from a freshly refreshed index
    publish("main", keyA, [("qemu-user", "1:1.0-1", ARCH, q1), LC])
    srcA = sources("a", [(BASE + "/main", "test", keyA.file)])
    tc = new_prefix("primary")
    rc, out = setup(tc, srcA, [NOWHERE])
    man = json.load(open(os.path.join(tc, "manifest.json"))) if os.path.exists(os.path.join(tc, "manifest.json")) else {}
    rels = ((man.get("package_index") or {}).get("releases") or [])
    check("primary: setup completes", rc == 0, out)
    check("primary: both packages by apt-get download, SHA-256 matching the refreshed index",
          out.count("apt-get download, SHA-256 matches the refreshed index") == 2, out)
    check("primary: the record names the indexed version and the file's SHA-256",
          done(tc, "qemu-user") == "qemu-user 1:1.0-1 sha256=" + sha256(q1) and done(tc, "libc6-armhf-cross") == "libc6-armhf-cross 2.0-1 sha256=" + sha256(lc),
          "%s / %s" % (done(tc, "qemu-user"), done(tc, "libc6-armhf-cross")))
    check("primary: the extracted qemu-arm runs", "qemu-arm: qemu-arm version 1:1.0-1 stand-in (a)" in out, out)
    check("primary: the manifest records the packages and the signed index it came from",
          set(man.get("packages", {})) == {"qemu-user", "libc6-armhf-cross"} and any(r.get("Origin") == "CCS stand-in archive" and r.get("Suite") == "test" for r in rels),
          json.dumps(man, indent=1)[:1500])
    if rc != 0:
        raise SystemExit("the primary fetch failed; the later cases build on its toolchain folder")
    preloaded = os.path.join(WORK, "tc-preloaded")
    shutil.copytree(tc, preloaded, symlinks=True)   # a toolchain folder whose own index names qemu-user 1:1.0-1

    def from_preloaded(name):
        t = os.path.join(WORK, "tc-" + name)
        shutil.copytree(preloaded, t, symlinks=True)
        os.remove(os.path.join(t, "deb", ".qemu-user.done"))
        return t

    # 2. a stale preloaded index: the archive moved on to 1:1.0-2 and removed 1:1.0-1's file
    publish("main", keyA, [("qemu-user", "1:1.0-2", ARCH, q2), LC])
    tc = from_preloaded("stale")
    stale = indexed_versions(tc, "qemu-user")
    rc, out = setup(tc, srcA, [NOWHERE])
    check("stale index: the folder's own index named only the removed version before the run", stale == ["1:1.0-1"], str(stale))
    check("stale index: refreshed, and the version the archive now lists is fetched",
          rc == 0 and "refreshing the signed package index" in out and done(tc, "qemu-user") == "qemu-user 1:1.0-2 sha256=" + sha256(q2), out)
    check("stale index: the refreshed index names only the current version", indexed_versions(tc, "qemu-user") == ["1:1.0-2"],
          str(indexed_versions(tc, "qemu-user")))
    check("stale index: the complete package is not fetched again", "libc6-armhf-cross 2.0-1 sha256=%s (present)" % sha256(lc) in out, out)

    def refused(name, tc, src):
        """the folder's own index names 1:1.0-1 (still a valid signed index); the refresh fails; nothing may come of either"""
        before = sorted(os.listdir(os.path.join(tc, "dl")))
        had = indexed_versions(tc, "qemu-user")
        rc, out = setup(tc, src, [NOWHERE])
        check(name + ": stops with the refresh's own reason", rc == 5 and "refreshing the signed package index FAILED" in out
              and "could not refresh the signed package index: nothing was fetched" in out and "fetching qemu-user" not in out, "rc=%d\n%s" % (rc, out))
        check(name + ": nothing fetched or recorded, and the earlier index is gone rather than used",
              had == ["1:1.0-1"] and done(tc, "qemu-user") is None and sorted(os.listdir(os.path.join(tc, "dl"))) == before and lists_left(tc) == []
              and indexed_versions(tc, "qemu-user") == [] and not os.path.exists(os.path.join(tc, "apt", "refreshed.json")),
              "had %s; record %s; dl %s -> %s; lists %s" % (had, done(tc, "qemu-user"), before, sorted(os.listdir(os.path.join(tc, "dl"))), lists_left(tc)))
        return out

    # 3. the archive is signed with another key than the one the source trusts
    publish("signed-b", keyB, [("qemu-user", "1:1.0-2", ARCH, q2), LC])
    out = refused("wrong signing key", from_preloaded("wrong-key"), sources("b", [(BASE + "/signed-b", "test", keyA.file)]))
    check("wrong signing key: apt's signature error is shown", re.search(r"NO_PUBKEY|not signed|signature", out) is not None, out)

    # 4. the source cannot be reached
    refused("unreachable source", from_preloaded("unreachable"), sources("closed", [(CLOSED + "/main", "test", keyA.file)]))

    # 5. a partial refresh: one source fine, the other has no index
    refused("one of two sources missing", from_preloaded("partial"),
            sources("partial", [(BASE + "/main", "test", keyA.file), (BASE + "/main", "missing", keyA.file)]))

    # 6. the archive's file is not the one its index lists, and so is the only mirror's
    bad = publish("tampered", keyA, [("qemu-user", "1:1.0-3", ARCH, q3), LC], replace={("qemu-user", "1:1.0-3", ARCH): q3x})
    tc = new_prefix("bad-hash")
    rc, out = setup(tc, sources("tampered", [(BASE + "/tampered", "test", keyA.file)]),
                    [mirror("bad-mirror", {pool_name("qemu-user", "1:1.0-3", ARCH): q3x})])
    check("wrong file: refused from the primary source and the mirror", rc == 4 and "could not fetch qemu-user from any mirror" in out, "rc=%d\n%s" % (rc, out))
    check("wrong file: nothing kept, recorded or extracted",
          done(tc, "qemu-user") is None and debs_in(tc, "qemu-user") == [] and not os.path.exists(os.path.join(tc, "deb", "usr", "bin", "qemu-arm"))
          and not [n for n in os.listdir(os.path.join(tc, "dl")) if n.endswith(".part")], "%s %s" % (done(tc, "qemu-user"), os.listdir(os.path.join(tc, "dl"))))

    # 7. the archive lost the file; the first mirror lacks it, the second has other bytes, the third the right file
    publish("lost", keyA, [("qemu-user", "1:1.0-4", ARCH, q4), LC], drop=[("qemu-user", "1:1.0-4", ARCH)])
    tc = new_prefix("fallback")
    m_bad, m_good = mirror("m-bad", {pool_name("qemu-user", "1:1.0-4", ARCH): q4x}), mirror("m-good", {pool_name("qemu-user", "1:1.0-4", ARCH): q4})
    src_lost = sources("lost", [(BASE + "/lost", "test", keyA.file)])
    rc, out = setup(tc, src_lost, [NOWHERE, m_bad, m_good])
    check("fallback: the right file from the third mirror, SHA-256 matching the refreshed index",
          rc == 0 and ("qemu-user from %s: SHA-256 matches the refreshed index" % m_good) in out and ("qemu-user from %s:" % m_bad) not in out, out)
    check("fallback: the record names the indexed version and the file's SHA-256", done(tc, "qemu-user") == "qemu-user 1:1.0-4 sha256=" + sha256(q4),
          str(done(tc, "qemu-user")))
    check("fallback: only that file is kept", debs_in(tc, "qemu-user") == [os.path.basename(pool_name("qemu-user", "1:1.0-4", ARCH))],
          str(debs_in(tc, "qemu-user")))

    # 8. a complete folder: no refresh, no network
    rc, out = setup(tc, sources("closed2", [(CLOSED + "/main", "test", keyA.file)]), [NOWHERE])
    check("complete folder: no refresh needed, both packages present", rc == 0 and "refreshing" not in out and out.count("(present)") == 2, out)

    # 9. every apt-get / apt-cache call in the script reads the script's own index
    calls = bad_calls = 0
    for line in open(SETUP):
        code = re.sub(r'echo "[^"]*"', "", line.split(" # ")[0] if not line.lstrip().startswith("#") else "")
        for m in re.finditer(r"\bapt-(?:get|cache)\b", code):
            calls += 1
            if not code[m.end():].startswith(' "${APT_OPTS[@]}"'):
                bad_calls += 1
    check("every apt-get and apt-cache call passes the script's own index options (%d calls)" % calls, calls >= 3 and bad_calls == 0,
          "%d of %d calls without them" % (bad_calls, calls))
finally:
    srv.shutdown()
    s.close()
    keyA.close()
    keyB.close()
    shutil.rmtree(WORK, ignore_errors=True)

passed = sum(1 for _, ok in results if ok)
print("%d/%d passed" % (passed, len(results)))
sys.exit(0 if passed == len(results) else 1)
