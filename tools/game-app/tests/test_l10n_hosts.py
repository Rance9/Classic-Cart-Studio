"""The fixed-game hosts read their words from the message contract: every key a host names is in the contract and in that file's generated
block (JavaScript), the Android string resources or the iPhone strings; the Android shell's plain classes name their refusals by key and the
app shows each one; the Steam text, the CCS information page and the two pages compose back to their English files, and a composed language
keeps every placeholder in the form the page fills; the web app's offline copy says the contract's words. Checked from the files alone.
  python tools/game-app/tests/test_l10n_hosts.py      GNU GPL v3 or later."""
from __future__ import annotations
import html, json, os, re, sys, unittest
HERE = os.path.dirname(os.path.abspath(__file__)); GA = os.path.dirname(HERE); REPO = os.path.dirname(os.path.dirname(GA))
sys.path.insert(0, os.path.join(REPO, "tools", "l10n")); import l10n as L, compose_hosts as CH
def rd(*p):
    with open(os.path.join(*p), encoding="utf-8") as f: return f.read()
JS = ["host/electron/main.js", "host/electron/preload.js", "host/electron/save-store.js", "host/page/game-app.js", "host/page/play-file.js", "host/web/web-host.js",
      "package/ccs-game-package.js", "package/fs-boundary.js", "package/node-io.js"]
ANDROID = os.path.join(GA, "shells", "android", "src", "com", "classiccartstudio", "game"); IOS = os.path.join(GA, "shells", "ios")

class T(unittest.TestCase):
    @classmethod
    def setUpClass(cls): cls.E = L.load()
    def block_keys(self, text):
        a, b = text.find("/* ccs-l10n:begin */"), text.find("/* ccs-l10n:end */"); self.assertTrue(0 <= a < b)
        return set(json.loads(re.search(r",(\{.*\})\);\s*$", text[a:b].strip(), re.S).group(1)).keys()), text[:a] + text[b:]
    def test_javascript_hosts_name_only_messages_their_block_carries(self):
        for rel in JS:
            text = rd(GA, *rel.split("/")); have, code = self.block_keys(text)
            used = set(re.findall(r"(?:CCSL10N\.t|\bL|\bT)\('((?:player|common)\.[a-z0-9_.]*[a-z0-9_])'", code))
            if rel.endswith("ccs-game-package.js"): used |= {"player.game_package." + k for k in re.findall(r"\bT\('([a-z0-9_]+)'", code)}
            if rel.endswith("fs-boundary.js"): used |= {"player.fs_boundary." + k for k in re.findall(r"why\('([a-z_]+)'", code)}
            self.assertTrue(used, rel)
            for k in used: self.assertIn(k, self.E, f"{rel}: {k}"); self.assertIn(k, have, f"{rel}: {k} is not in its block")
            for k in have: self.assertTrue(any(c.get("source") == "tools/game-app/" + rel for c in self.E[k]["consumers"]), f"{rel}: {k}")
    def test_select_forms_cover_every_place_and_field_the_code_passes(self):
        code = "".join(rd(GA, *r.split("/")) for r in JS)
        places = set(re.findall(r"what: '([a-z_]+)'", code)) | set(re.findall(r"place: '([a-z_]+)'", code)) | set(re.findall(r"anchor\([^,]+, '([a-z_]+)'\)", code)) \
            | set(re.findall(r"plainFile\([^;]*?, '([a-z_]+)'(?:, \{shared|\))", code))
        known = {c for k, e in self.E.items() if k.startswith("player.fs_boundary.") for c in L.branches(e["en"])}
        swallowed = {"documents", "package_folder", "package_item", "package_description", "player_file", "log_file"}   # their refusals are replaced or never shown
        self.assertFalse(places - known - swallowed, sorted(places - known - swallowed))
        fields = set(re.findall(r"F\('([a-z_]+)'", rd(GA, "package", "ccs-game-package.js")))
        sel = {c for k in ("missing_text", "empty", "too_long", "control_chars") for c in L.branches(self.E["player.game_package." + k]["en"])}
        self.assertEqual(fields - sel, set())
    def test_android_shell_names_its_words_by_resource(self):
        xml = rd(GA, "shells", "l10n", "android-strings.xml"); res = set(re.findall(r'<string name="([a-z0-9_]+)">', xml))
        java = {f: rd(ANDROID, f) for f in os.listdir(ANDROID) if f.endswith(".java")}
        used = {n for t in java.values() for n in re.findall(r"R\.string\.([a-z0-9_]+)", t)}
        self.assertTrue(used); self.assertFalse(used - res, sorted(used - res))
        plain_keys = {k for f in ("Bridge.java", "Exchange.java", "NativeStore.java", "GameActivity.java") for k in re.findall(r'Refused\("((?:player)\.[a-z0-9_.]+)"|no\("((?:player)\.[a-z0-9_.]+)"', java[f]) for k in k if k}
        shown = set(re.findall(r'case "(player\.[a-z0-9_.]+)": return getString\(R\.string\.([a-z0-9_]+)\)', java["GameActivity.java"]))
        self.assertTrue(all(k.replace(".", "_") == r for k, r in shown))
        self.assertFalse(plain_keys - {k for k, _ in shown}, "a refusal key the app does not show in its own words")
        for k in plain_keys: self.assertIn(k, self.E)
        b = rd(GA, "shells", "android", "build_android.py")
        self.assertIn('"android-strings.xml"), os.path.join(values, "strings.xml")', b); self.assertIn('"--java", gen', b)
    def test_iphone_shell_names_its_words_by_key(self):
        strings = set(re.findall(r'^"([a-z0-9_.]+)" = ', rd(GA, "shells", "l10n", "ios-Localizable.strings"), re.M))
        used = {k for f in os.listdir(IOS) if f.endswith(".swift") for k in re.findall(r'NSLocalizedString\("([a-z0-9_.]+)"', rd(IOS, f))}
        self.assertTrue(used); self.assertFalse(used - strings, sorted(used - strings))
        self.assertIn("ios-Localizable.strings", rd(IOS, "README.md"))
    def test_data_and_pages_compose_back_and_keep_placeholders(self):
        en = {k: {"text": e["en"]} for k, e in CH.entries().items()}
        self.assertEqual(CH.compose_steam(en), rd(REPO, *CH.STEAM.split("/"))); self.assertEqual(CH.compose_info(en), rd(REPO, *CH.INFO.split("/")))
        for rel in CH.PAGES: self.assertEqual(CH.compose_page(rel, en), rd(REPO, *rel.split("/")))
        pseudo = {k: {"text": "[" + e["en"] + "]"} for k, e in CH.entries().items()}
        s = json.loads(CH.compose_steam(pseudo))["text"]; orig = json.loads(rd(REPO, *CH.STEAM.split("/")))["text"]
        self.assertEqual(s["pictures_question"]["text"], "[" + orig["pictures_question"]["text"] + "]")   # {account choice} as the page fills it
        self.assertEqual(s["account_line"]["text"], "[Steam ID {steam_id}]")
        self.assertEqual(s["pictures_question"]["names"]["steam-deck"], "Steam Deck"); self.assertEqual(s["guest_area"]["use"], orig["guest_area"]["use"])
        self.assertIn("<title>[Game]</title>", CH.compose_page("tools/game-app/host/page/game.html", pseudo))
        self.assertIn('<h1 id="message-title">[This game cannot start]</h1>', CH.compose_page("tools/game-app/host/page/play-file.html", pseudo))
        self.assertEqual(json.loads(CH.compose_info(pseudo))["sections"][3]["text"], "classiccartstudio.com")
    def test_the_offline_copy_says_the_contracts_words(self):
        b = rd(GA, "build_game_web.py")
        self.assertIn('l10n.T("player.build_game_web.not_in_build")', b); self.assertNotIn("not part of this game", b)

if __name__ == "__main__":
    unittest.main()
