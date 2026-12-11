"""The fixed-game apps' own data files and pages as keyed messages: the Steam edition's screen text (tools/game-app/shared/steam-text.json),
the CCS information page every game carries (tools/game-app/shared/ccs-info.json) and the static words of the game page and the Play on PC
page (tools/game-app/host/page/game.html, play-file.html). The English files stay the source; this module gives each text a stable key,
writes them as a part of the message contract (locales/contract/player.hosts-data.json) and composes a language's copy of each file
(steam-text.<locale>.json, ccs-info.<locale>.json, game.<locale>.html, play-file.<locale>.html) from its approved texts (a missing text keeps
its English). Product names stay as written (the Button Pictures names NES, Steam Deck, Xbox, PlayStation and Switch Pro; Classic Cart
Studio); notes for the people who write the text (about, approved, title_approved, use) and the website address are not messages.
The Steam text writes its placeholders with spaces ({account choice}); in the contract they are {account_choice}, and a composed copy has
them back as the page fills them.
  python tools/l10n/compose_hosts.py [--check]      (--check: the contract part equals the files' texts, and composing English gives them back)
Part of Classic Cart Studio: GNU GPL v3 or later."""
from __future__ import annotations
import copy, html, json, os, re, sys
HERE = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, HERE)
import l10n as L

STEAM, INFO = "tools/game-app/shared/steam-text.json", "tools/game-app/shared/ccs-info.json"
PAGES = {"tools/game-app/host/page/game.html": "game", "tools/game-app/host/page/play-file.html": "play_file"}
NOT_TEXT = {"approved", "title_approved", "use"}                                 # notes for the people who write the text
NAMES_KEPT = {"nes", "steam-deck", "xbox", "playstation", "switch-pro"}         # Button Pictures names that are product names
PART = os.path.join(L.CONTRACT_DIR, "player.hosts-data.json")
PH_SPACE = re.compile(r"\{([a-z][a-z ]*[a-z])\}")
FILLS = {"game": ("text", "the game's title (from its package)"), "account": ("text", "the Steam display name of the account (never translated)"),
         "original_account": ("text", "the Steam display name of the account the move began with (never translated)"),
         "steam_id": ("key", "the account's Steam ID (digits)"), "why": ("text", "the host's own reason (player.main.*, player.fs_boundary.*, player.save_store.*)"),
         "account_choice": ("text", "the account's Button Pictures choice, by its name (pictures_question.names)"),
         "guest_choice": ("text", "Guest's Button Pictures choice, by its name (pictures_question.names)"),
         "resulting_choice": ("text", "the Button Pictures choice the account will have, by its name (pictures_question.names)"),
         "game_title_and_region": ("text", "the game's title and region (player.game_app.game_and_region)"),
         "slot_name": ("text", "the slot's name (player.game_app.slot_*, or guest_area)"), "reason": ("text", "why the entry stays (cannot_move.reasons)")}

def rd(rel):
    with open(os.path.join(L.REPO, *rel.split("/")), encoding="utf-8", newline="") as f: return f.read()
def slug(s): return re.sub(r"[^a-z0-9]+", "_", s.lower()).strip("_")
SPACED = {"account_choice", "guest_choice", "resulting_choice", "game_title_and_region", "slot_name", "original_account"}   # written with spaces in the file
def to_contract(t): return PH_SPACE.sub(lambda m: "{" + m.group(1).replace(" ", "_") + "}", t)
def from_contract(t): return L.PH_RE.sub(lambda m: "{" + m.group(1).replace("_", " ") + "}" if m.group(1) in SPACED else m.group(0), t)

def steam_segments(doc):
    """[(key, path in the JSON, English, entry name, field)] for every text of the Steam screens"""
    out = []
    for name, e in doc["text"].items():
        for field, v in e.items():
            if field in NOT_TEXT: continue
            if isinstance(v, str): out.append((f"player.steam_text.{name}.{field}", ("text", name, field), v, name, field))
            elif isinstance(v, dict):
                for sub, t in v.items():
                    if field == "names" and sub in NAMES_KEPT: continue
                    out.append((f"player.steam_text.{name}.{field}.{slug(sub)}", ("text", name, field, sub), t, name, f"{field}: {sub}"))
    return out

def info_segments(doc):
    out = []
    for i, s in enumerate(doc["sections"]):
        for field in ("heading", "text"):
            t = s[field]
            if re.fullmatch(r"[a-z0-9.-]+\.[a-z]+", t): continue        # the website address
            out.append((f"player.info.section_{i + 1}.{field}", ("sections", i, field), t, i + 1, field))
    return out

PAGE_TEXT = [(r"<title>(Game)</title>", "title", "the page's title until the game's own title replaces it"),
             (r'<p class="hint">(Press any button to close\.)</p>', "press_any_button", "below the page's own message (before the shared screens can run)"),
             (r'<h1 id="message-title">(This game cannot start)</h1>', "cannot_start", "the heading of the window's message when the page is opened without the app's window")]
def page_segments(rel, text):
    out = []
    for pat, name, when in PAGE_TEXT:
        m = re.search(pat, text)
        if m: out.append((f"player.{PAGES[rel]}.{name}", m.span(1), html.unescape(m.group(1)), when))
    return out

def entries() -> dict:
    out = {}
    def ph(t):
        names = L.PH_RE.findall(t)
        return {n: {"type": FILLS[n][0], "fills": FILLS[n][1]} for n in names} if names else None
    steam = json.loads(rd(STEAM))
    for key, _, en, name, field in steam_segments(steam):
        en = to_contract(en); draft = "" if steam["text"][name].get("approved") else " (draft wording, not yet approved)"
        e = {"en": en, "use": "interface", "renderers": ["web"],
             "consumers": [{"product": "fixed-game apps, Steam edition", "screen": f"the Steam screens: {name.replace('_', ' ')}", "when": field + draft, "source": STEAM}]}
        if ph(en): e["placeholders"] = ph(en)
        out[key] = e
    for key, _, en, n, field in info_segments(json.loads(rd(INFO))):
        out[key] = {"en": en, "use": "interface", "renderers": ["web"],
                    "consumers": [{"product": "fixed-game apps and Play on PC", "screen": "the CCS information page (from the game's menu or the CCS mark)", "when": f"section {n}, its {field}", "source": INFO}]}
    for rel in PAGES:
        for key, _, en, when in page_segments(rel, rd(rel)):
            out[key] = {"en": en, "use": "interface", "renderers": ["web"],
                        "consumers": [{"product": "fixed-game apps" if PAGES[rel] == "game" else "Classic Cart Studio for Windows (Play on PC window)", "screen": rel.split("/")[-1], "when": when, "source": rel}]}
    return out

def text_of(catalog, key):
    c = (catalog or {}).get(key)
    return None if c is None else c.get("text")

def compose_steam(catalog) -> str:
    doc = json.loads(rd(STEAM)); out = copy.deepcopy(doc)
    for key, path, en, _, _ in steam_segments(doc):
        t = text_of(catalog, key)
        if t is None: continue
        node = out
        for p in path[:-1]: node = node[p]
        node[path[-1]] = from_contract(t)
    return json.dumps(out, ensure_ascii=False, indent=1) + "\n"

def compose_info(catalog) -> str:
    doc = json.loads(rd(INFO)); out = copy.deepcopy(doc)
    for key, path, en, _, _ in info_segments(doc):
        t = text_of(catalog, key)
        if t is not None: out["sections"][path[1]][path[2]] = t
    return json.dumps(out, ensure_ascii=False, indent=1) + "\n"

def compose_page(rel, catalog) -> str:
    text = rd(rel)
    for key, (a, b), en, _ in sorted(page_segments(rel, text), key=lambda s: -s[1][0]):
        t = text_of(catalog, key)
        if t is not None: text = text[:a] + html.escape(t, quote=False) + text[b:]
    return text

def write(check: bool = False) -> list[str]:
    body = json.dumps({"schema": "ccs-messages-contract/1", "namespace": "player", "part": "hosts-data", "generated_from": [STEAM, INFO] + list(PAGES), "messages": entries()},
                      ensure_ascii=False, indent=1, sort_keys=True) + "\n"
    cur = open(PART, encoding="utf-8", newline="").read() if os.path.exists(PART) else None
    if cur == body: return []
    if not check: open(PART, "w", encoding="utf-8", newline="\n").write(body)
    return [os.path.relpath(PART, L.REPO).replace("\\", "/")]

def outputs(all_entries: dict, locale: str, catalog: dict) -> dict:
    """a language's copies of the files, composed from its approved texts"""
    stem = lambda rel: os.path.splitext(rel)
    out = {f"{stem(STEAM)[0]}.{locale}.json": compose_steam(catalog), f"{stem(INFO)[0]}.{locale}.json": compose_info(catalog)}
    for rel in PAGES: out[f"{stem(rel)[0]}.{locale}.html"] = compose_page(rel, catalog)
    return out

if __name__ == "__main__":
    chk = "--check" in sys.argv; d = write(chk)
    en = {k: {"text": e["en"]} for k, e in entries().items()}
    back = {STEAM: compose_steam(en), INFO: compose_info(en), **{rel: compose_page(rel, en) for rel in PAGES}}
    wrong = [rel for rel, t in back.items() if t != rd(rel)]
    if wrong: print("composing English does not give back: " + ", ".join(wrong)); sys.exit(1)
    if chk and d: print("the hosts data part differs from the files: " + ", ".join(d)); sys.exit(1)
    print(("checked" if chk else "wrote") + f": {len(d)} part(s) {'differ' if chk else 'changed'}; {len(entries())} texts")
