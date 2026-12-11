"""The window programs' data files as keyed messages: HOME Designer's starting-theme examples (tools/console-backup/CcsBackupUi/theme-examples/
theme-examples.json: each example's name and description) and the two pages Classic Cart Studio for Windows shows before its interface
(tools/desktop/ClassicCartStudio/Loading.html and Recovery.html: every element marked data-l10n="key"). The English files stay the source;
this module writes their segments as the window's data parts of the message contract (locales/contract/<namespace>.window-data.json). The
programs read the keys when they show the text (WorkbenchThemeExamples.cs by the example's theme, MainWindow.xaml.cs by each element's key),
so no composed copy is needed: outputs() gives none.
  python tools/l10n/compose_window.py [--check]
Part of Classic Cart Studio: GNU GPL v3 or later."""
from __future__ import annotations
import html, json, os, re, sys
HERE = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, HERE)
import l10n as L

EXAMPLES = "tools/console-backup/CcsBackupUi/theme-examples/theme-examples.json"
PAGES = ("tools/desktop/ClassicCartStudio/Loading.html", "tools/desktop/ClassicCartStudio/Recovery.html")
CS_ENGINE = "tools/console-backup/CcsBackup/L10n/Messages.g.cs"
CS_DESKTOP = "tools/desktop/ClassicCartStudio/L10n/Messages.g.cs"
MARKED = re.compile(r'<(\w+)\b[^>]*\sdata-l10n="([a-z0-9_.]+)"[^>]*>(.*?)</\1>', re.S)

def _read(rel): return open(os.path.join(L.REPO, *rel.split("/")), encoding="utf-8", newline="").read()

def example_key(theme: str, field: str) -> str:
    """the key WorkbenchThemeExamples.cs reads for an example's name or description"""
    return "workbench.theme_examples_theme_examples." + re.sub(r"[^a-z0-9]+", "_", theme.lower()).strip("_") + "_" + field

def entries() -> dict:
    out = {"workbench": {}, "studio": {}}
    for e in json.loads(_read(EXAMPLES))["examples"]:
        for field, what in (("name", "the starting theme's name, under its example picture and in the picture's caption"), ("description", "what the example picture shows (its description)")):
            out["workbench"][example_key(e["theme"], field)] = {
                "en": e[field], "use": "interface", "renderers": ["wpf"],
                "consumers": [{"product": "CCS Console Workbench", "screen": "HOME Designer starting themes", "when": what, "source": EXAMPLES, "adapter": CS_ENGINE}]}
    for page in PAGES:
        name = os.path.basename(page)
        for m in MARKED.finditer(_read(page)):
            out["studio"][m.group(2)] = {"en": html.unescape(m.group(3)), "use": "interface", "renderers": ["wpf"],
                "consumers": [{"product": "Classic Cart Studio for Windows", "screen": "the " + ("loading" if name.startswith("Loading") else "recovery") + " page before the interface",
                               "when": f"the <{m.group(1)}> marked {m.group(2)} in {name} (MainWindow.xaml.cs fills it)", "source": page, "adapter": CS_DESKTOP}]}
    return out

def part_path(ns): return os.path.join(L.CONTRACT_DIR, f"{ns}.window-data.json")

def write(check: bool = False) -> list[str]:
    diffs = []
    for ns, msgs in entries().items():
        body = json.dumps({"schema": "ccs-messages-contract/1", "namespace": ns, "part": "window-data", "generated_from": [EXAMPLES] if ns == "workbench" else list(PAGES),
                           "messages": msgs}, ensure_ascii=False, indent=1, sort_keys=True) + "\n"
        p = part_path(ns); cur = open(p, encoding="utf-8", newline="").read() if os.path.exists(p) else None
        if cur != body:
            diffs.append(os.path.relpath(p, L.REPO).replace("\\", "/"))
            if not check: open(p, "w", encoding="utf-8", newline="\n").write(body)
    return diffs

def outputs(entries_: dict, locale: str, catalog: dict) -> dict:
    """no composed copies: the programs read these keys themselves"""
    return {}

if __name__ == "__main__":
    chk = "--check" in sys.argv; d = write(chk)
    if chk and d: print("window data parts differ from their files: " + ", ".join(d)); sys.exit(1)
    print(("checked" if chk else "wrote") + f": {len(d)} part(s) {'differ' if chk else 'changed'}")
