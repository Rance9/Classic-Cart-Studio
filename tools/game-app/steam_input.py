"""The Steam edition's Steam Input files, from the one action list the Steam helper uses (steam-link.js ACTIONS). Valve documents two
formats (partner.steamgames.com/doc/features/steam_controller/iga_file and .../action_manifest_file):

  In-Game Actions file   wrapper "In Game Actions", with "actions" and "localization". The input for authoring the game's controller
                         configurations: during development Steam reads it as controller_config/game_actions_<App ID>.vdf in the Steam
                         folder (Steam Input layout dev mode), and each configuration made from it is exported. It is not part of the game.
  Action Manifest        wrapper "Action Manifest", the same "actions" and "localization" plus "configurations": for each controller
                         type, the configuration files exported for THIS game, in priority order, by path relative to the manifest.
                         It ships in the game's depot and is named in the game's Steam Input setting "Custom Configuration (Bundled
                         with game)"; Steam then loads it by itself. Without exported configurations there is no manifest: none is
                         made up here, and no other game's configuration is used.

A configuration list (--steam-input-configs) is a JSON file: {"configurations": {"controller_neptune": ["deck.vdf"], ...}}, its paths
relative to that file. Copyright (C) 2026 Rance9, GPL-3.0-or-later."""
from __future__ import annotations
import json, os, re, stat
from typing import NamedTuple

ACTION_SET = "ccs_play"
ACTIONS = [("up", "Up"), ("down", "Down"), ("left", "Left"), ("right", "Right"), ("a", "A"), ("b", "B"), ("select", "Select"), ("start", "Start"), ("menu", "Game Menu")]
# the controller type keys Valve lists for an Action Manifest's configurations
CONTROLLER_TYPES = ["controller_neptune", "controller_steamcontroller_gordon", "controller_xbox360", "controller_xboxone", "controller_xboxelite",
                    "controller_ps3", "controller_ps4", "controller_ps5", "controller_ps5_edge", "controller_switch_pro", "controller_switch2_pro",
                    "controller_switch_joycon_left", "controller_switch_joycon_right", "controller_switch_joycon_pair", "controller_mobile_touch",
                    "controller_generic"]
MANIFEST = "ccs-action-manifest.vdf"          # in resources/steam
CONFIG_MAX = 1024 * 1024
T = "\t"
def q(s: str) -> str: return '"' + s + '"'

def _actions_and_localization(depth: int) -> list[str]:
    d = T * depth
    out = [d + q("actions"), d + "{", d + T + q(ACTION_SET), d + T + "{", d + T * 2 + q("title") + T + q("#set_play"), d + T * 2 + q("Button"), d + T * 2 + "{"]
    out += [d + T * 3 + q(k) + T + q("#action_" + k) for k, _ in ACTIONS]
    out += [d + T * 2 + "}", d + T + "}", d + "}", d + q("localization"), d + "{", d + T + q("english"), d + T + "{", d + T * 2 + q("set_play") + T + q("Play")]
    out += [d + T * 2 + q("action_" + k) + T + q(t) for k, t in ACTIONS]
    out += [d + T + "}", d + "}"]
    return out

def iga_text() -> str:
    """The In-Game Actions file: the authoring input (never shipped in the game)."""
    return "\n".join([q("In Game Actions"), "{"] + _actions_and_localization(1) + ["}", ""])

def manifest_text(configs: dict[str, list[str]]) -> str:
    """The Action Manifest: the configurations (type -> paths relative to the manifest, priority order), the actions and localization."""
    out = [q("Action Manifest"), "{", T + q("configurations"), T + "{"]
    for ctype in CONTROLLER_TYPES:
        if ctype not in configs: continue
        out += [T * 2 + q(ctype), T * 2 + "{"]
        for i, p in enumerate(configs[ctype]): out += [T * 3 + q(str(i)), T * 3 + "{", T * 4 + q("path") + T + q(p), T * 3 + "}"]
        out += [T * 2 + "}"]
    out += [T + "}"] + _actions_and_localization(1) + ["}", ""]
    return "\n".join(out)

class ConfigError(ValueError): pass

class Config(NamedTuple):
    """One checked configuration: its name in the list, its path inside resources/steam, and the bytes read while it was checked. The
    copy writes these bytes; the source is never opened again."""
    source: str
    dest: str
    data: bytes

_RESERVED = re.compile(r"(con|prn|aux|nul|com[0-9]|lpt[0-9]|conin\$|conout\$)(\..*)?", re.I)

def _parts(rel) -> list[str] | None:
    """A relative name split into plain folder and file names, or None when it could leave the list's folder or name something else
    on Windows: absolute, drive-relative (C:x), UNC or device forms, a separator at the start (either kind), an empty, . or .. step, a
    colon (a drive or an alternate stream), a name ending in a dot or space (Windows drops them) or a reserved device name."""
    if not isinstance(rel, str) or not rel or "\0" in rel or ":" in rel or rel[0] in "/\\" or os.path.isabs(rel) or os.path.splitdrive(rel)[0]:
        return None
    parts = re.split(r"[\\/]", rel)
    for s in parts:
        if s in ("", ".", "..") or s[-1] in ". " or _RESERVED.fullmatch(s): return None
    return parts

def _redirects(st: os.stat_result) -> bool:
    """A symbolic link, a junction or any other reparse point."""
    return stat.S_ISLNK(st.st_mode) or bool(getattr(st, "st_file_attributes", 0) & getattr(stat, "FILE_ATTRIBUTE_REPARSE_POINT", 0x400))

def _lstat(p: str) -> os.stat_result | None:
    try: return os.lstat(p)
    except OSError: return None

_between = None   # tests only: called after a file's chain is checked and before the file is opened

def _read_inside(base: str, parts: list[str], why: str) -> bytes:
    """The bytes of base/parts..., read only when every step below base is a real folder and the file is a plain file of at most 1 MB
    that nothing else names (no link, junction, other reparse point or hard link). The open file is compared with the checked one and
    the chain is checked again after the read, so a step replaced meanwhile is refused instead of read through."""
    def chain() -> os.stat_result:
        p = base
        for s in parts[:-1]:
            p = os.path.join(p, s); st = _lstat(p)
            if st is None: raise ConfigError(f"{why} is missing")
            if _redirects(st): raise ConfigError(f"{why} leads outside the list's folder through a link or junction ({s}); nothing there was read")
            if not stat.S_ISDIR(st.st_mode): raise ConfigError(f"{why} has a file where a folder belongs ({s})")
        st = _lstat(os.path.join(p, parts[-1]))
        if st is None: raise ConfigError(f"{why} is missing")
        if _redirects(st): raise ConfigError(f"{why} is a link; nothing it leads to was read")
        if not stat.S_ISREG(st.st_mode): raise ConfigError(f"{why} is not a plain file")
        if st.st_nlink > 1: raise ConfigError(f"{why} is shared with another place (a hard link)")
        if st.st_size > CONFIG_MAX: raise ConfigError(f"{why} is larger than 1 MB")
        return st
    first = chain()
    if _between: _between()
    try: fd = os.open(os.path.join(base, *parts), os.O_RDONLY | getattr(os, "O_BINARY", 0) | getattr(os, "O_NOFOLLOW", 0))
    except OSError: raise ConfigError(f"{why} could not be read")
    try:
        held = os.fstat(fd)
        if (held.st_dev, held.st_ino) != (first.st_dev, first.st_ino) or not stat.S_ISREG(held.st_mode):
            raise ConfigError(f"{why} changed while it was checked; nothing was copied")
        data = b""
        while len(data) <= CONFIG_MAX:
            b = os.read(fd, CONFIG_MAX + 1 - len(data))
            if not b: break
            data += b
    finally: os.close(fd)
    again = chain()
    if (again.st_dev, again.st_ino) != (first.st_dev, first.st_ino) or len(data) > CONFIG_MAX:
        raise ConfigError(f"{why} changed while it was checked; nothing was copied")
    return data

def check_configs(spec: str) -> dict[str, list[Config]]:
    """The configuration list, checked completely before anything is written. The list's own folder is the trusted root, taken as it
    resolves (it may itself sit behind a link or junction someone made). Below it nothing may redirect: each entry is a relative .vdf
    name whose every folder is a real folder and whose file is a plain file of at most 1 MB. The type must be one Valve lists and the
    text must start with a quoted key (the exported configuration's root). The bytes are read here and kept; the copy writes them.
    This checks where a file is and what it looks like, not that Steam exported it for this game. Returns {type: [Config]}."""
    try: base = os.path.realpath(os.path.dirname(os.path.abspath(spec)), strict=True)
    except OSError as e: raise ConfigError(f"the configuration list's folder cannot be found: {e}")
    if not os.path.isdir(base): raise ConfigError("the configuration list's folder is not a folder")
    try:
        with open(spec, encoding="utf-8") as f: doc = json.load(f)
    except (OSError, ValueError) as e: raise ConfigError(f"the configuration list cannot be read: {e}")
    if not isinstance(doc, dict) or set(doc) != {"configurations"} or not isinstance(doc["configurations"], dict) or not doc["configurations"]:
        raise ConfigError('the configuration list must be {"configurations": {<controller type>: [<file>, ...]}} with at least one type')
    out: dict[str, list[Config]] = {}
    for ctype, files in doc["configurations"].items():
        if ctype not in CONTROLLER_TYPES: raise ConfigError(f"{ctype} is not a controller type Steam Input lists")
        if not isinstance(files, list) or not files or len(files) > 8: raise ConfigError(f"{ctype}: one to eight configuration files")
        for i, rel in enumerate(files):
            parts = _parts(rel)
            if parts is None or not parts[-1].lower().endswith(".vdf"): raise ConfigError(f"{ctype}: {rel!r} is not a .vdf file below the list's folder")
            data = _read_inside(base, parts, f"{ctype}: {rel}")
            try: text = data.decode("utf-8-sig")
            except UnicodeDecodeError: raise ConfigError(f"{ctype}: {rel} is not readable text")
            if not re.match(r'\s*"[^"\r\n]+"\s*\{', text): raise ConfigError(f"{ctype}: {rel} does not look like an exported Steam Input configuration")
            out.setdefault(ctype, []).append(Config(rel, f"input/{ctype}-{i}.vdf", data))
    return out

def _write(p: str, text: str) -> None:
    with open(p, "w", encoding="utf-8", newline="\n") as f: f.write(text)

def write(steam_dir: str, partner_dir: str, app_id: int, configs: dict[str, list[Config]] | None) -> dict:
    """Write the authoring file into partner_dir (beside the app, not in it) and, with configurations, the Action Manifest and those files
    into steam_dir: each configuration from the bytes check_configs read, never from its source again. Returns the Steam Input part of
    the build's partner settings."""
    os.makedirs(partner_dir)
    authoring = f"game_actions_{app_id}.vdf"
    _write(os.path.join(partner_dir, authoring), iga_text())
    s = {"action_set": ACTION_SET, "actions": [k for k, _ in ACTIONS], "authoring_file": os.path.basename(partner_dir) + "/" + authoring}
    if not configs:
        s.update(route="none", note=("No Steam Input configuration is bundled: none was supplied (--steam-input-configs). Until one is, the helper reports "
                 "Steam Input as not configured for this game and the player reads controllers itself. To add them: put the authoring file in "
                 "Steam's controller_config folder, make and export a configuration for each controller type with Steam Input layout dev "
                 "mode, list them in a configuration list, rebuild, and set the game's Steam Input setting to Custom Configuration (Bundled "
                 f"with game) with the path resources/steam/{MANIFEST}."))
        return s
    os.makedirs(os.path.join(steam_dir, "input"))
    paths = {}
    for ctype, items in configs.items():
        for c in items:
            with open(os.path.join(steam_dir, *c.dest.split("/")), "xb") as f: f.write(c.data)
        paths[ctype] = [c.dest for c in items]
    _write(os.path.join(steam_dir, MANIFEST), manifest_text(paths))
    s.update(route="bundled", setting="Custom Configuration (Bundled with game)", action_manifest=f"resources/steam/{MANIFEST}", configurations=paths)
    return s
