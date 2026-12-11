"""The Background Helper's messages read from the message contract say exactly the English the program wrote before they were keyed:
each sentence that was built from pieces (a count's plural, a choice between two wordings, a refusal naming a place) is checked here
against its earlier English, word for word, for the inputs that choose each form.
  python tools/companion/test_message_english.py      Exit 0 = PASS. Part of Classic Cart Studio: GNU GPL v3 or later."""
from __future__ import annotations
import os, sys, tempfile
HERE = os.path.dirname(os.path.abspath(__file__)); sys.path[:0] = [HERE, os.path.join(HERE, "..", "rom-pipeline")]
os.environ.setdefault("CCS_DATA_ROOT", tempfile.mkdtemp(prefix="ccs-msg-"))
from console_engine import ccs_install as CI, games_only as GO
import ccs_save_store as SS, play, studio_backup as SB, local_files as LF, ccs_package as CP, hakchi_bridge as HB, ccs_l10n

passed = failed = 0
def check(got, want, what):
    global passed, failed
    ok = got == want; passed += ok; failed += not ok
    print(("ok   " if ok else "FAIL ") + what + ("" if ok else f"\n     got:  {got!r}\n     want: {want!r}"))

ON = "When the console is turned on, "
check(CI.start_words("native", False, "default", 10, None, False), ON + "Original Menu opens straight away. The startup chooser is off.", "what opens at power-on: straight away, chooser off")
check(CI.start_words("ccs-home", False, "last", 10, None, True), ON + "the menu you used last opens straight away (CCS HOME the first time). The startup chooser does not show at start; it opens from CCS Nucleus in Original Menu, or with Choose Another Menu in CCS HOME.",
      "what opens at power-on: the menu used last, chooser installed")
check(CI.start_words("native", True, "default", 1, None, True), ON + "the startup chooser appears first. If you do nothing, Original Menu starts in 1 second.", "the chooser counts down one second (one form)")
check(CI.start_words("other", True, "last", 10, "Owner Image", True), ON + "the startup chooser appears first. If you do nothing, the menu you used last starts in 10 seconds (Owner Image the first time).", "the chooser counts down ten seconds (other form)")
check(CI.start_words("other", True, "last", 0, None, True), ON + "the startup chooser appears first. Nothing starts until you choose; the menu you used last is selected first (one of your own system images the first time).", "the chooser waits")
check(CI.start_text({"mod": True, "nucleus": "none"}), ON + "Original Menu opens, as it does now. CCS HOME opens from its tile there.", "without CCS Nucleus, with CCS Mod")
check(CI.hakchi_required({"hakchi": None, "kernel": "3.4"}), "[hakchi-3.9.3-required]\nHakchi2 CE 3.9.3 is required\nThis console's Hakchi setup does not match the version Classic Cart Studio needs. Nothing has been changed.\n"
      "Install Hakchi2 CE 3.9.3 on your PC, use it to update your console, then return to Classic Cart Studio.\nDetected: no Hakchi files on its data storage, kernel 3.4", "the Hakchi requirement keeps its lines and the Detected: prefix the page reads")
check(CI.hakchi_where_text({"entry_copies": 1, "entry_bytes": 2000}, {"files": [{"path": "roms/a.nes"}], "bytes": 5000, "rom_bytes": 4000}),
      "Their game files (1 file, 4.0 KB) go into a folder of Classic Cart Studio's own, with the license notices that come with them (1.0 KB); their entries (launch files and pictures, and 1 game file in the form Hakchi stores: 2.0 KB) go into Hakchi's game folder. CCS HOME is not installed.",
      "where the Hakchi games' files go (one file, one copy)")
check(CI._after_text(["ccs-nucleus", "ccs-mod"], False), "CCS Nucleus stays as it is and still decides what opens at power-on. The console's own menu keeps its own games and saves; the games Classic Cart Studio added to it are gone. "
      "CCS Mod stays, but its CCS HOME tile has no HOME to open until one is installed again.", "after a removal: three sentences")
c = CI.make_stand_in(tempfile.mkdtemp(prefix="ccs-msg-"), "hakchi-ready"); c.faults = {"before": 1}
try: c.mkdir("/var/lib/ccs/test-folder"); got = None
except ConnectionError as e: got = str(e)
check(got, "the console stopped answering before creating /var/lib/ccs/test-folder (change 1)", "the simulated console's fault names its change")
try: SS.anchor(os.path.join(tempfile.gettempdir(), "no-such-ccs-folder", "x"), "data_folder"); got = None
except SS.StoreError as e: got = str(e)
check(got, "This app's data folder could not be found.", "a save-store refusal names its place")
try: SS.anchor(os.path.join(tempfile.gettempdir(), "no-such-ccs-folder", "x"), "a place"); got = None
except SS.StoreError as e: got = str(e)
check(got, "a place could not be found.", "an unknown place is named as written")
check(play._incomplete_text([{"title": "A"}]), "1 game of this collection has no usable game file on this computer (A). Add the game file, or remove the game from this collection, then try again.", "one game without a file")
check(play._incomplete_text([{"title": str(i)} for i in range(8)]), "8 games of this collection have no usable game file on this computer (0, 1, 2, 3, 4, 5 and others). Add the game file, or remove the game from this collection, then try again.", "eight games without a file")
check(SB._player_refusal("open", "put_back"), "A game is open, or this app's saved games are being changed right now, so saved games can't be put back now. Close the game (or wait until the other change has finished), then choose Try Again. "
      "Nothing was changed: the earlier restore's files and the originals it kept stay as they are.", "saved games busy: put back")
check(LF.name_problem("a/b", "folder"), 'A folder name cannot contain any of these: \\ / : * ? " < > |', "a folder name with characters Windows does not allow")
check(CP._names([str(i) for i in range(7)], {}), "0, 1, 2, 3, 4, 5 and 1 more", "a list of games with one more")
check(GO.size_text(1), "1 byte", "one byte"); check(GO.size_text(999), "999 bytes", "999 bytes")
HB.FROZEN = True
check(HB.package_problem("missing"), "The Hakchi2 CE 3.9.3 package installed with Classic Cart Studio is missing. Classic Cart Studio needs to be repaired: run the Classic Cart Studio installer again (your games, collections and settings are kept). Nothing is downloaded to replace it.",
      "the installed Hakchi package is missing")
check(ccs_l10n.reason("something on the console still names it"), CI.NAMED_YES, "the copy-is-named reason is one message for both programs that compare it")
check(ccs_l10n.reason("A text no program wrote"), "A text no program wrote", "an unknown relayed text is shown as written")
print(f"{passed} passed, {failed} failed"); sys.exit(1 if failed else 0)
