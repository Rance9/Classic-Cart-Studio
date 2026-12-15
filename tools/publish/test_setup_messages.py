"""Setup's words come from the message contract: every setup.installer.* message is used by installer.iss ({cm:name} in the sections,
CustomMessage('name') or FmtMessage(CustomMessage('name'), [...]) in the code, {#Msg("name")} for the Setup directives and message overrides
read while the script is compiled), every name the script uses is in the generated installer-l10n.iss, the compiled-in messages are plain
ASCII on one line (Windows' INI reader), each FmtMessage gets one argument per placeholder, no word a person reads is left in the code as a
literal, and the window's title is the app's own title form ("Classic Cart Studio — v<version>", " (Preview)" in a preview release) from the
build's version and the repository's CHANNEL file. Checked from the files alone; no installer is built here.   python tools/publish/test_setup_messages.py   GNU GPL v3 or later."""
from __future__ import annotations
import os, re, sys, unittest
HERE = os.path.dirname(os.path.abspath(__file__)); REPO = os.path.normpath(os.path.join(HERE, "..", ".."))
sys.path.insert(0, os.path.join(REPO, "tools", "l10n")); import l10n as L
ISS = os.path.join(REPO, "tools", "companion", "installer.iss"); INC = os.path.join(REPO, "tools", "companion", "installer-l10n.iss")
def rd(p):
    with open(p, encoding="utf-8-sig") as f: return f.read()

class T(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.s, cls.inc, cls.E = rd(ISS), dict(re.findall(r"^english\.([A-Za-z0-9_]+)=(.*)$", rd(INC), re.M)), L.load()
        cls.setup = {k: e for k, e in cls.E.items() if k.startswith("setup.installer.")}
    def names(self):
        s = self.s
        cm = set(re.findall(r"\{cm:([A-Za-z0-9_]+)\}", s)) | set(re.findall(r"CustomMessage\('([A-Za-z0-9_]+)'\)", s))
        msg = set(re.findall(r'\{#Msg\("([A-Za-z0-9_]+)"\)\}', s))
        prefixed = set(re.findall(r'\{#Msg\("([A-Za-z0-9_]+_)" \+ Edition\)\}', s))
        return cm, msg, prefixed
    def test_every_setup_message_is_used_and_every_used_name_exists(self):
        cm, msg, prefixed = self.names()
        for k, e in self.setup.items():
            u = k.replace(".", "_")
            if isinstance(e["en"], dict):
                self.assertIn(u + "_", prefixed, k)
                for b in L.branches(e["en"]): self.assertIn(u + "_" + b, self.inc, k)
            else: self.assertIn(u, cm | msg, k + " is not used by installer.iss")
        for n in cm | msg: self.assertIn(n, self.inc, n + " is not in installer-l10n.iss")
        self.assertIn('#include "installer-l10n.iss"', self.s)
    def test_compiled_in_messages_are_plain_ascii_on_one_line(self):
        cm, msg, prefixed = self.names()
        vals = [(n, self.inc[n]) for n in msg] + [(n, v) for n, v in self.inc.items() if any(n.startswith(p) for p in prefixed)]
        for n, v in vals:
            self.assertTrue(all(32 <= ord(c) < 127 for c in v), n); self.assertEqual(v, v.strip(), n)
            self.assertFalse(v.startswith('"') and v.endswith('"'), n)
    def test_each_fmtmessage_fills_every_placeholder(self):
        for m in re.finditer(r"FmtMessage\(CustomMessage\('setup_installer_([a-z0-9_]+)'\), \[([^\]]*)\]\)", self.s):
            e = self.setup["setup.installer." + m.group(1)]; n = len(e.get("placeholders") or {})
            args = [a for a in re.split(r",\s*(?![^()]*\))", m.group(2)) if a.strip()]
            self.assertEqual(len(args), n, m.group(0)); self.assertTrue(n > 0, m.group(0))
        for name in set(re.findall(r"(?<!FmtMessage\()CustomMessage\('setup_installer_([a-z0-9_]+)'\)", self.s)):
            self.assertFalse(self.setup["setup.installer." + name].get("placeholders"), name + " has placeholders but is not filled by FmtMessage")
    def test_no_visible_literal_left_in_the_code(self):
        code = self.s.split("\n[Code]", 1)[1]
        code = "\n".join(l for l in code.splitlines() if not l.lstrip().startswith("//") and "Log(" not in l and "CompLog(" not in l)
        lits = [x for l in code.splitlines() for x in re.findall(r"'((?:[^']|'')*)'", l.split(" // ")[0])]
        # sentences or labels: two words with a capital letter, outside machine text (paths, JSON, registry, API names, switches, URLs)
        words = [x for x in lits if re.search(r"[A-Z][a-z]+ [a-z]+", x) and not re.search(r"[\\{}\"@:]|Standard Time", x)]
        self.assertEqual(words, [], "visible text in the code that is not a message")
    def test_window_title_is_the_apps_title_form(self):
        s = self.s; code = s.split("\n[Code]", 1)[1]
        self.assertRegex(s, r"(?m)^SetupWindowTitle=%1\r?$")   # only the program's name until the code sets the title
        init = code.split("procedure InitializeWizard;", 1)[1].split("begin", 1)[1].lstrip()
        self.assertTrue(init.startswith("WizardForm.Caption := SetupCaption();"), init[:80])
        body = code.split("function SetupCaption(): String;", 1)[1].split("\nend;", 1)[0]
        pre, prod = body.split("#if Channel == \"preview\"", 1)[1].split("#else", 1); prod = prod.split("#endif", 1)[0]
        self.assertIn("Result := FmtMessage(CustomMessage('studio_app_classic_cart_studio_v'), [FmtMessage(CustomMessage('studio_app_version_preview'), ['{#AppVersion}'])]);", pre)
        self.assertIn("Result := FmtMessage(CustomMessage('studio_app_classic_cart_studio_v'), ['{#AppVersion}']);", prod)
        # the channel: the repository's CHANNEL file unless the build names one, and nothing but preview or production
        self.assertIn('#define ChannelFile AddBackslash(SourcePath) + "..\\..\\CHANNEL"', s)
        self.assertIn('#if !(Channel == "preview" && Pos("preview", Channel) == 1) && !(Channel == "production" && Pos("production", Channel) == 1)', s)
        with open(os.path.join(REPO, "CHANNEL"), encoding="utf-8") as f: self.assertIn(f.read().strip(), ("preview", "production"))
        # the generated messages give exactly the app's title (the app fills the same two contract messages)
        title, prev = self.inc["studio_app_classic_cart_studio_v"], self.inc["studio_app_version_preview"]
        app = lambda v: L.PH_RE.sub(v, self.E["studio.app.classic_cart_studio_v"]["en"])
        self.assertEqual(title.replace("%1", prev.replace("%1", "1.2.3")), "Classic Cart Studio \u2014 v1.2.3 (Preview)")
        self.assertEqual(title.replace("%1", "1.2.3"), "Classic Cart Studio \u2014 v1.2.3")
        self.assertEqual(title.replace("%1", "1.2.3"), app("1.2.3"))
        self.assertEqual(prev.replace("%1", "1.2.3"), L.PH_RE.sub("1.2.3", self.E["studio.app.version_preview"]["en"]))
        with open(os.path.join(REPO, "VERSION"), encoding="utf-8") as f: self.assertNotIn(f.read().strip(), code)   # never a version written into the code
    def test_section_words_are_messages(self):
        for sec in ("Tasks", "Icons", "Run"):
            body = self.s.split(f"\n[{sec}]\n", 1)[1].split("\n[", 1)[0]
            for f in re.findall(r'(?:Description|Comment): "([^"]*)"', body): self.assertTrue(re.fullmatch(r"\{cm:[A-Za-z0-9_]+\}", f), f)

if __name__ == "__main__":
    unittest.main()
