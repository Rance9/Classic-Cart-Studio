"""The Installation Terms: one source, the installer's and release's copy and the Help chapter (legal_terms.py --check), and the setup page that
shows them (installer.iss); the setup's separate optional usage page and one account of what continues when usage reporting is off (the
setup's "What Is Sent?", Privacy and Help). Checked from the files alone. No installer is built or run here.   python tools/publish/test_legal_terms.py"""
from __future__ import annotations
import hashlib, os, re, shutil, subprocess, sys, tempfile, unittest
HERE = os.path.dirname(os.path.abspath(__file__)); REPO = os.path.normpath(os.path.join(HERE, "..", ".."))
sys.path.insert(0, HERE); import legal_terms as LT
ISS = os.path.join(REPO, "tools", "companion", "installer.iss")
# the Setup's words: the message contract's English, as tools/l10n/generate.py writes it for Setup (installer-l10n.iss); the script names each
# by CustomMessage('name') or {cm:name}, and its Setup directives and message overrides by {#Msg("name")} (read when it is compiled)
L10N = os.path.join(REPO, "tools", "companion", "installer-l10n.iss")
# plain words on every page; the control is still expressly labeled "I agree" (Installation Terms section 1)
AGREE = "I agree to the terms and understand the risks."
# the boundary: installing alone authorizes no console change; open-source and legal rights are preserved
NOTE = "Your open-source rights and rights protected by law are preserved. Installing Classic Cart Studio does not, by itself, authorize console changes. Any console modification requires a separate review and your explicit approval."
INTRO = "Classic Cart Studio is free, independent software. The terms below explain the risks of using it, of relying on backups and of changing your NES Classic."
def wr(p, b):
    with open(p, "wb") as f: f.write(b)
def rd(p):
    with open(p, encoding="utf-8-sig") as f: return f.read()
def setup_words():
    return dict(re.findall(r"^english\.([A-Za-z0-9_]+)=(.*)$", rd(L10N), re.M))
def resolved(s):   # the script with each {#Msg("name")} written out as Setup is compiled with it
    w = setup_words(); return re.sub(r'\{#Msg\("([A-Za-z0-9_]+)"\)\}', lambda m: w[m.group(1)], s)

class T(unittest.TestCase):
    def test_01_the_three_copies_are_the_source(self):
        r = subprocess.run([sys.executable, os.path.join(HERE, "legal_terms.py"), "--check"], capture_output=True, text=True)
        self.assertEqual(r.returncode, 0, r.stdout + r.stderr); self.assertIn("RESULT OK", r.stdout)
    def test_02_a_changed_copy_is_found(self):   # drift in any copy fails the check (on a temporary copy of the files, never the real ones)
        d = tempfile.mkdtemp(prefix="ccs-terms-")
        try:
            for rel in ("tools/publish/legal_terms.py", "tools/publish/assets/legal/INSTALLATION-TERMS.md", "tools/publish/assets/legal/INSTALLATION-TERMS.txt",
                        "tools/publish/assets/legal/terms-manifest.json", "tools/rom-pipeline/studio/guide.html"):
                os.makedirs(os.path.dirname(os.path.join(d, rel)), exist_ok=True); shutil.copy2(os.path.join(REPO, rel), os.path.join(d, rel))
            for rel in ("tools/l10n/l10n.py", "tools/l10n/rules.json"):   # the chapter's own words come from the message contract
                os.makedirs(os.path.dirname(os.path.join(d, rel)), exist_ok=True); shutil.copy2(os.path.join(REPO, rel), os.path.join(d, rel))
            shutil.copytree(os.path.join(REPO, "locales", "contract"), os.path.join(d, "locales", "contract"))
            run = lambda: subprocess.run([sys.executable, os.path.join(d, "tools", "publish", "legal_terms.py"), "--check"], capture_output=True, text=True)
            self.assertEqual(run().returncode, 0)
            t = os.path.join(d, "tools", "publish", "assets", "legal", "INSTALLATION-TERMS.txt")
            with open(t, "rb") as f: b = f.read()
            wr(t, b.replace("US $100".encode(), "US $10".encode())); r = run(); self.assertEqual(r.returncode, 1, r.stdout); self.assertIn("txt", r.stdout)
            wr(t, b); g = os.path.join(d, "tools", "rom-pipeline", "studio", "guide.html"); s = rd(g)
            wr(g, s.replace("Nebraska law governs", "Delaware law governs").encode("utf-8")); r = run(); self.assertEqual(r.returncode, 1, r.stdout); self.assertIn("Help", r.stdout)
        finally: shutil.rmtree(d, ignore_errors=True)
    def test_03_the_shipped_terms_are_adopted_text(self):
        md = rd(LT.SRC)
        for gone in ("Draft 1", "Not yet adopted", "End of draft", "requires legal and licensing review before adoption"): self.assertNotIn(gone, md)
        self.assertIn("version 1.3", md); self.assertIn("**Rance9**", md); self.assertIn("published and operated by **Rance9 LLC**", md); self.assertNotIn("separately incorporated", md); self.assertIn("Nebraska law governs", md)
        self.assertIn("GNU General Public License, version 3 or, at your option, any later version", md)
        s5 = md.split("## 5. ")[1].split("## 6. ")[0]   # section 5: the hosted Included Games apart from private files and commercial titles
        for fact in ("supply no original commercial NES game", "**Included Games**", "published licenses or written permissions", "Every other game file, including any original commercial NES title, is one you supply yourself", "CCS does not sell games"): self.assertIn(fact, s5)
        self.assertIn("not treated as having agreed to this version", md)
        # 1.3 (2026-11-15): the approved public wording "game file" replaces the four remaining "ROM" uses; nothing else changed. Version 1.2
        # stays, byte for byte, beside the source (assets/legal/previous), as presented with the releases that showed it
        self.assertNotRegex(md, r"\bROMs?\b")
        prev = os.path.join(os.path.dirname(os.path.abspath(__file__)), "assets", "legal", "previous", "INSTALLATION-TERMS-1.2.md")
        with open(prev, "rb") as f: self.assertEqual(hashlib.sha256(f.read()).hexdigest(), "6b106bf68426ac86f7931c44d3e56f25db8bd275b387fc310a6ee22eab1dd202")
        for n in range(1, 21): self.assertRegex(md, rf"\n## {n}\. ")
    def test_04_the_setup_page(self):
        s = rd(ISS); w = setup_words()
        self.assertEqual(w["setup_installer_terms_agree"], AGREE); self.assertEqual(w["setup_installer_terms_note"], NOTE); self.assertEqual(w["setup_installer_terms_intro"], INTRO)
        for name in ("terms_note", "terms_intro"): self.assertIn("CustomMessage('setup_installer_" + name + "')", s)
        self.assertIn("CreateCustomPage(wpWelcome, CustomMessage('setup_installer_terms_title')", s); self.assertEqual(w["setup_installer_terms_title"], "Before You Install"); self.assertTrue(AGREE.startswith("I agree "))
        self.assertIn("TermsAgree.AddCheckBox(CustomMessage('setup_installer_terms_agree'), '', 0, False,", s)   # unchecked
        for proc in ("procedure InitializeWizard;", "procedure CurPageChanged(CurPageID: Integer);", "function NextButtonClick(CurPageID: Integer): Boolean;"): self.assertEqual(s.count(proc), 1, proc)
        self.assertIn("if WizardSilent then Exit;", s); self.assertIn("WizardForm.NextButton.Enabled := TermsAgree.Checked[0];", s)
        for src in ('Source: "..\\publish\\assets\\legal\\INSTALLATION-TERMS.txt"; DestDir: "{app}\\legal"', 'Source: "..\\..\\LICENSE"; DestDir: "{app}\\legal"', 'Source: "..\\..\\THIRD_PARTY_NOTICES.md"; DestDir: "{app}\\legal"'): self.assertIn(src, s)
        # no agreement receipt is written: the setup's only registry write is the one-time RunOnce entry that reopens it after a Windows
        # restart the person chose (Restart Now on the Windows Components page)
        before_uninstall = s.split("[Code]", 1)[1].split("procedure RemoveOwnValue")[0]
        self.assertEqual(re.findall(r"RegWriteStringValue\([^;]*", before_uninstall), ["RegWriteStringValue(HKCU, RUNONCE_KEY, RUNONCE_NAME, Cmd)"], "no agreement receipt is written")
        self.assertEqual(re.findall(r"Cmd := [^;]*", before_uninstall), ["Cmd := '\"' + ExpandConstant('{srcexe}') + '\"'"], "the one registry value is the resume entry: this Setup, in quotes")
        # the copy the setup saves names the version it holds (the same version as Help and the guide)
        self.assertEqual(w["setup_installer_terms_file_terms"], "Classic Cart Studio Installation Terms " + LT.VERSION + ".txt"); self.assertIn("TermsNames[0] := CustomMessage('setup_installer_terms_file_terms');", s)
        self.assertEqual(len(re.findall(r"Installation Terms \d+\.\d+\.txt", rd(L10N))), 1); self.assertEqual(len(re.findall(r"Installation Terms \d+\.\d+\.txt", s)), 0)
        self.assertIn("PrivilegesRequired=lowest", s); self.assertIn("AppId={{7E4C1C3A-6B0C-4B59-9F3D-2A1D5C0E9B11}", s)
    def test_05_help_reaches_the_terms(self):
        g = rd(LT.GUIDE); j = rd(os.path.join(REPO, "tools", "rom-pipeline", "studio", "studio.js"))
        self.assertIn('<a href="#" data-guide="terms">Installation Terms (EULA)</a>', g); self.assertIn('data-guide-to="g-privacy"', g); self.assertIn('id="g-privacy"', g)
        self.assertIn("['legal',CCSL10N.t('studio.studio_studio2.ch_legal')],['terms',CCSL10N.t('studio.studio_studio2.ch_terms')],['credits',CCSL10N.t('studio.studio_studio2.ch_credits')]", j)   # the chapter names are keyed messages
        sys.path.insert(0, os.path.join(REPO, "tools", "l10n")); import l10n as L10N
        self.assertEqual([L10N.T("studio.studio_studio2.ch_" + k) for k in ("legal", "terms", "credits")], ["Legal, Privacy & Disclaimers", "Installation Terms (EULA)", "Credits"])
        self.assertIn("Reading them here is not agreeing to them", g)
        self.assertNotRegex(g, r"There is no account, no analytics and no telemetry")
    def test_06_the_optional_usage_page(self):   # its own page after the terms; the default, the kept choice, silent setup and the saved file
        s = rd(ISS); code = s.split("[Code]", 1)[1]; w = setup_words()
        self.assertIn("CreateCustomPage(TermsPage.ID, CustomMessage('setup_installer_usage_title'), CustomMessage('setup_installer_usage_subtitle'))", s)   # (Q2)
        self.assertEqual((w["setup_installer_usage_title"], w["setup_installer_usage_subtitle"]), ("Usage and Diagnostics", "Choose whether to share usage and diagnostic data."))
        self.assertEqual(w["setup_installer_usage_choice"], USAGE_LABEL); self.assertIn("UsageBox.AddCheckBox(CustomMessage('setup_installer_usage_choice'), '', 0, UsageStartsChecked,", s)   # checked, unchecked where opt-in applies
        self.assertEqual(w["setup_installer_usage_text"], USAGE_DESC); self.assertIn("Desc.Caption := CustomMessage('setup_installer_usage_text');", s)
        self.assertEqual(w["setup_installer_usage_view_details"], "&View Details"); self.assertIn("More.Caption := CustomMessage('setup_installer_usage_view_details');", s); self.assertIn("ExtractTemporaryFile('ccs-usage.txt')", s)
        self.assertIn("under Studio \u2192 Usage Reporting", USAGE_DESC)   # where the choice really is (build_html.py's Studio menu)
        for claim in ("no personal identifiers", "never used for advertising or marketing"): self.assertIn(claim, USAGE_DESC); self.assertIn(claim, rd(USAGE_TXT)); self.assertIn(claim, rd(os.path.join(REPO, "PRIVACY.md")))
        # the Studio menu's item (build_html.py) reads its words from the message contract: the key it names says Usage Reporting
        m = re.search(r'_mi\("mUsage", "[^"]*", "\{\{t:([a-z0-9_.]+)\}\}"', rd(os.path.join(REPO, "tools", "rom-pipeline", "build_html.py"))); self.assertTrue(m, "the Studio menu's Usage Reporting item")
        sys.path.insert(0, os.path.join(REPO, "tools", "l10n")); import l10n
        self.assertEqual(l10n.T(m.group(1)), "Usage Reporting…")
        # unchecked when the Windows region OR the time zone is in the EU, the EEA, the UK or Switzerland, or the region is unknown
        self.assertIn("Result := (Region <> '') and (Pos(',' + Region + ',', OPTIN_REGIONS) = 0) and ((Zone = '') or (Pos(',' + Zone + ',', OPTIN_ZONES) = 0));", code)
        regions = re.search(r"OPTIN_REGIONS = '([A-Z,]+)';", s).group(1).strip(",").split(",")
        eu = "AT BE BG HR CY CZ DK EE FI FR DE GR HU IE IT LV LT LU MT NL PL PT RO SK SI ES SE".split()
        self.assertEqual(len(eu), 27); self.assertFalse(set(eu + ["IS", "LI", "NO", "GB", "CH"]) - set(regions)); self.assertNotIn("US", regions)
        zones = re.search(r"OPTIN_ZONES = '([^']+)';", s).group(1)
        for z in ("GMT Standard Time", "W. Europe Standard Time", "Romance Standard Time", "Central Europe Standard Time", "Central European Standard Time", "GTB Standard Time", "FLE Standard Time"): self.assertIn("," + z + ",", zones)
        for gone in ("GetUserGeoID", "GEOID_UNITED_STATES", "UsUsageDefault"): self.assertNotIn(gone, s)   # (k3f6's US-only rule stays gone)
        usage = code.split("function UsageStartsChecked: Boolean;", 1)[1].split("function CheckLabelIndent", 1)[0] + code.split("procedure CreateUsagePage;", 1)[1].split("// ---- Windows components", 1)[0] \
            + code.split("procedure CurStepChanged(CurStep: TSetupStep);", 1)[1].split("procedure InitializeWizard;", 1)[0]
        for lang in ("GetUILanguage", "ActiveLanguage", "LangID", "LCID"): self.assertNotIn(lang, usage, "the default never comes from the display language")
        for lang in ("GetUILanguage", "LangID", "LCID"): self.assertNotIn(lang, code)
        self.assertEqual(code.count("ActiveLanguage"), 1); self.assertIn("if ActiveLanguage <> 'english' then begin", code)   # only the terms page's note that the English terms are binding
        for proc in ("function ShouldSkipPage(PageID: Integer): Boolean;", "procedure CurStepChanged(CurStep: TSetupStep);", "  CreateUsagePage;"): self.assertEqual(s.count(proc), 1, proc)
        self.assertIn("Result := (PageID = UsagePage.ID) and (UsageStored <> '');", s)   # a choice already kept: no page, nothing written
        self.assertIn("if (CurStep = ssPostInstall) and (not WizardSilent) and (UsageStored = '') then begin", s)
        relay = rd(os.path.join(REPO, "tools", "companion", "metrics_relay.py"))
        self.assertIn('CHOICE_FILE = "usage-reporting.json"; CHOICE_SCHEMA = "ccs-usage-choice/1"', relay); self.assertIn("USAGE_SCHEMA = 'ccs-usage-choice/1';", s)
        for c in ("on", "off"): self.assertIn("'\\usage-reporting.json', '{\"schema\":\"' + USAGE_SCHEMA + '\",\"choice\":\"" + c + "\",\"source\":\"installer\"}'", s)
        self.assertIn("ExpandConstant('{localappdata}\\ClassicCartStudio')", s); self.assertNotIn("NESClassicCollectionStudio", s)
        for net in ("DownloadTemporaryFile", "CreateOleObject", "WinHttp", "Inet", "XMLHTTP"): self.assertNotIn(net, code, "the setup sends nothing")
        # its only web addresses: rance9.com, which the Rance9 logo opens, and Microsoft's .NET Framework and WebView2 pages, which the Windows
        # Components page opens; each only in the person's own browser when they choose to (the setup itself never fetches them; Microsoft's
        # own installers download what they install)
        self.assertEqual(re.findall(r"https?://[^'\s]+", code), ["https://rance9.com", "https://dotnet.microsoft.com/download/dotnet-framework/net48", "https://dotnet.microsoft.com/download/dotnet-framework/net481",
                                                                     "https://developer.microsoft.com/microsoft-edge/webview2/"])
        for src in ('Source: "..\\publish\\assets\\legal\\USAGE-REPORTS.txt"; DestDir: "{app}\\legal"', 'Source: "..\\publish\\assets\\legal\\USAGE-REPORTS.txt"; DestName: "ccs-usage.txt"; Flags: dontcopy'): self.assertIn(src, s)
    def test_07_one_account_of_what_continues(self):   # the setup's "What Is Sent?", Privacy and Help say the same three things
        u = rd(USAGE_TXT); p = rd(os.path.join(REPO, "PRIVACY.md")); g = rd(LT.GUIDE)
        for doc, name in ((u, "USAGE-REPORTS.txt"), (p, "PRIVACY.md"), (g, "guide.html")):
            for row in ROWS: self.assertIn(row, doc, name)
        for fact in ("metrics.classiccartstudio.com", "Workers Analytics Engine", "three months", "This setup itself sends nothing", "Studio menu under Usage Reporting"): self.assertIn(fact, u)
        self.assertIn("The box starts checked, except when this computer's Windows region or time zone is in the EU, the EEA, the UK or Switzerland: there it starts unchecked", p)   # and nowhere the old US rule
        for rel in ("PRIVACY.md", "README.md", "tools/rom-pipeline/studio/guide.html", "tools/publish/assets/legal/USAGE-REPORTS.txt"):
            t = rd(os.path.join(REPO, rel)); self.assertNotIn("United States", t, rel)
        OPT = "unchecked in the EU, the EEA, the UK and Switzerland; uncheck it"
        self.assertIn("the box starts checked (" + OPT + " to send nothing)", rd(os.path.join(REPO, "README.md"))); self.assertIn("the box starts checked (" + OPT + " to send nothing)", g); self.assertIn("where the box starts checked (" + OPT + " and nothing is sent)", u)
        self.assertIn("If the choice cannot be saved, reporting stays off", p); self.assertIn("If the choice cannot be saved, reporting stays off", u)
        for rel in ("PRIVACY.md", "README.md", "SECURITY.md", "tools/rom-pipeline/studio/guide.html", "tools/publish/assets/legal/USAGE-REPORTS.txt"):
            t = rd(os.path.join(REPO, rel))
            for stale in ("off by default", "off until you turn it on", "it starts off", "essential"): self.assertNotIn(stale, t, rel)

    def test_08_no_other_data_folder_is_moved_or_used(self):   # the data folder is ClassicCartStudio; a folder of an earlier name stays as it is
        s = rd(ISS)
        self.assertIn("Result := ExpandConstant('{localappdata}\\ClassicCartStudio');", s); self.assertNotIn("NESClassicCollectionStudio", s)
        self.assertIn("if not FileExists(UsageDataDir + '\\usage-reporting.json') then Exit;\n  Result := 'file';", s)   # any file there: no page, kept as it is
        self.assertIn("if FileExists(Dir + '\\usage-reporting.json') then Exit;", s); self.assertIn("if not DirExists(Dir) then ForceDirectories(Dir);", s)
        self.assertNotIn("{localappdata}\\ClassicCartStudio", s.split("[Code]", 1)[0], "nothing else in the setup creates the data folder")
        for rel in (("tools", "desktop", "ClassicCartStudio", "App.cs"), ("tools", "rom-pipeline", "common.py")): self.assertNotIn("NESClassicCollectionStudio", rd(os.path.join(REPO, *rel)), rel[-1])
        sys.path.insert(0, os.path.join(REPO, "tools", "companion")); import metrics_relay as MR
        def first_start(la):   # the packaged backend's first start (common.py at import), in a fresh process with this LOCALAPPDATA
            env = {k: v for k, v in os.environ.items() if k != "CCS_STUDIO_DATA"}; env["LOCALAPPDATA"] = la
            code = "import sys; sys.frozen = True; sys.path.insert(0, sys.argv[1]); import common; print(common.DATA_ROOT)"
            r = subprocess.run([sys.executable, "-c", code, os.path.join(REPO, "tools", "rom-pipeline")], capture_output=True, text=True, env=env)
            self.assertEqual(r.returncode, 0, r.stderr); return r.stdout.strip()
        la = tempfile.mkdtemp(prefix="ccs-data-")
        try:
            old, new = os.path.join(la, "NESClassicCollectionStudio"), os.path.join(la, "ClassicCartStudio"); os.makedirs(old)
            wr(os.path.join(old, "library.json"), b"{}"); wr(os.path.join(old, "usage-reporting.json"), INSTALLER_ON.encode())
            before = sorted(os.listdir(old))
            self.assertEqual(os.path.normcase(first_start(la)), os.path.normcase(new), "the data folder is ClassicCartStudio, never the other one")
            self.assertEqual(sorted(os.listdir(old)), before, "the other folder is left as it is"); self.assertFalse(os.path.exists(new), "nothing is moved or copied into the data folder")
            os.makedirs(new); wr(os.path.join(new, "usage-reporting.json"), INSTALLER_ON.encode())   # a current data folder beside it: used, the other untouched
            self.assertEqual(os.path.normcase(first_start(la)), os.path.normcase(new)); self.assertEqual(sorted(os.listdir(old)), before)
            self.assertEqual(MR.load_choice(lambda *p: os.path.join(new, *p)), {"choice": "on", "chosen": True, "source": "installer"})
        finally: shutil.rmtree(la, ignore_errors=True)
    def test_09_the_owner_approved_look(self):   # dark style, the PNG art at six scalings from the repository, the CCS icon, no BMP wizard images,
        # the CCS wordmark top right (not the controller icon), and text laid out from the display's own measures (no clipped or overlapping words)
        s = rd(ISS); setup = s.split("[Setup]", 1)[1].split("\n[", 1)[0]; code = s.split("[Code]", 1)[1]
        self.assertIn("\nWizardStyle=modern dark includetitlebar hidebevels\n", setup); self.assertIn("\nWizardBackColor=#151220\n", setup)
        self.assertIn("\nSetupIconFile=..\\publish\\assets\\app.ico\n", setup)
        art = os.path.join(REPO, "tools", "publish", "assets", "installer")
        self.assertFalse([f for f in os.listdir(art) if f.startswith("wizard-mark-")], "the controller mark is not the wordmark")
        self.assertIn('Source: "..\\publish\\assets\\installer\\wizard-wordmark-*.png"; Flags: dontcopy', s)
        self.assertIn("procedure ShowWordmark;", code); self.assertIn("Img.PngImage.LoadFromFile(ExpandConstant('{tmp}\\' + F));", code)
        self.assertIn("ShowWordmark; ShowRanceLogo; LabelIndent := CheckLabelIndent;", code)
        # the Rance9 wordmark at the lower left of every page: reduced from Rance9 LLC's unchanged wordmark file at the same six scalings, at its own
        # proportions, carried in the setup (never loaded from the network), named for screen readers, opening rance9.com by click, Space or
        # Enter (never this page's own button)
        self.assertIn('Source: "..\\publish\\assets\\installer\\rance9-logo-*.png"; Flags: dontcopy', s)
        self.assertEqual(sorted(f for f in os.listdir(art) if f.startswith("rance9-logo-")), [f"rance9-logo-{p}.png" for p in (100, 125, 150, 175, 200, 250)])
        self.assertIn("procedure ShowRanceLogo;", code); self.assertIn("Logo.PngImage.LoadFromFile(ExpandConstant('{tmp}\\' + F));", code)
        self.assertIn("Logo.Caption := CustomMessage('setup_installer_logo_link');", code); self.assertIn("Logo.OnClick := @RanceLogoClick;", code)
        self.assertIn("ShellExecAsOriginalUser('open', RANCE9_SITE, '', '', SW_SHOWNORMAL, ewNoWait, Code);", code)
        self.assertIn("if RanceLogoEnter then begin Result := False; Exit; end;", code)
        logo_py = rd(os.path.join(REPO, "tools", "publish", "make_setup_logo.py"))
        self.assertIn("LOGO_W = 60; LOGO_H = 30;", code); self.assertIn("LOGO_W, LOGO_H = 60, 30 ", logo_py)
        self.assertIn("Logo.Width := W + 4; Logo.Height := H + 4;", code)
        self.assertIn("if Logo.Top + Logo.Height > WizardForm.ClientHeight then Logo.Top := WizardForm.ClientHeight - Logo.Height;", code)
        self.assertFalse(os.path.exists(os.path.join(art, "rance9-mark.svg")), "the earlier square mark is gone")
        src = os.path.join(art, "rance9-wordmark.png")   # the original, unchanged
        with open(src, "rb") as f: self.assertEqual(hashlib.sha256(f.read()).hexdigest(), "35c3ae0b899816ff4f987e94ae390e79b6cfe60320275b6ace2b4632aefdf60c")
        self.assertIn('SOURCE_SHA256 = "35c3ae0b899816ff4f987e94ae390e79b6cfe60320275b6ace2b4632aefdf60c"', logo_py)
        from PIL import Image
        with Image.open(src) as im: box = im.getchannel("A").getbbox(); ratio = (box[2] - box[0]) / (box[3] - box[1])
        for p in (100, 125, 150, 175, 200, 250):   # each picture: the size the setup asks for at that scaling, the wordmark's own proportions
            with Image.open(os.path.join(art, f"rance9-logo-{p}.png")) as im:
                self.assertEqual(im.mode, "RGBA"); self.assertEqual(im.size, ((60 * p + 50) // 100, (30 * p + 50) // 100))
                a = im.getchannel("A"); solid = a.point(lambda v: 255 if v >= 128 else 0).getbbox()
                self.assertTrue(all(a.getpixel(xy) < 128 for xy in ((0, 0), (im.width - 1, 0), (0, im.height - 1), (im.width - 1, im.height - 1))), p)
                self.assertAlmostEqual((solid[2] - solid[0]) / (solid[3] - solid[1]), ratio, delta=0.12 * ratio, msg=p)
        out = subprocess.run([sys.executable, os.path.join(REPO, "tools", "publish", "make_setup_logo.py"), "--check"], capture_output=True, text=True)
        self.assertEqual(out.returncode, 0, out.stdout + out.stderr)   # the pictures are the ones the script writes from the original
        art_py = rd(os.path.join(REPO, "tools", "publish", "make_installer_art.py"))
        self.assertIn("WORDMARK_W = 100; WORDMARK_H = 26;", code); self.assertIn("PANEL, WORDMARK, BACK = (164, 314), (100, 26), (690, 500)", art_py)
        # the ONE approved wordmark, as the website draws it: Press Start 2P, CLASSIC CART #f5f6fc over STUDIO #ff344b at 1 : 1.25
        self.assertIn('WM_FONT = os.path.join(REPO, "site-data", "brand", "fonts", "PressStart2P-Regular.ttf")', art_py)
        self.assertIn('WM_TOP, WM_BOTTOM, WM_RATIO, WM_GAP = ((245, 246, 252), "CLASSIC CART"), ((255, 52, 75), "STUDIO"), 1.25, 9 / 16', art_py)
        self.assertNotIn("Pixelify", art_py.split('"""', 2)[2]); self.assertEqual(art_py.count("ImageFont.truetype("), 1)   # no other lettering
        # ...and the Windows app's loading screens, the player's full-screen label and the Help picture of the app show that same wordmark
        import base64; uri = "data:image/png;base64," + base64.b64encode(open(os.path.join(REPO, "tools", "publish", "assets", "brand-wordmark.png"), "rb").read()).decode()
        app = os.path.join(REPO, "tools", "desktop", "ClassicCartStudio"); loading, xaml = rd(os.path.join(app, "Loading.html")), rd(os.path.join(app, "MainWindow.xaml"))
        self.assertIn(f'<img class="t" alt="Classic Cart Studio" src="{uri}">', loading); self.assertIn(f"href='{uri}'", rd(os.path.join(REPO, "tools", "publish", "assets", "help", "laptop-studio.svg")))
        self.assertIn('<Image Source="pack://application:,,,/brand-wordmark.png"', xaml); self.assertIn('<Resource Include="..\\..\\publish\\assets\\brand-wordmark.png" Link="brand-wordmark.png" />', rd(os.path.join(app, "ClassicCartStudio.csproj")))
        for doc, name in ((loading, "Loading.html"), (xaml, "MainWindow.xaml"), (rd(os.path.join(REPO, "tools", "publish", "assets", "help", "laptop-studio.svg")), "laptop-studio.svg")): self.assertNotIn("CLASSIC CART", doc, name)
        tv = rd(os.path.join(REPO, "tools", "rom-pipeline", "studio", "ccs-play.css"))   # the player's own styles (the site and the game apps)
        self.assertIn("font-family:var(--pixel);font-weight:400;font-size:8px;line-height:1;letter-spacing:0;color:#f5f6fc;", tv); self.assertIn(".cpsurf .cpbrand span{font-size:10px;color:#ff344b}", tv)
        css = rd(os.path.join(REPO, "tools", "rom-pipeline", "studio", "studio.css"))
        self.assertIn(".hero h1 .wmark .wm1{font-size:16px;color:#f5f6fc}", css); self.assertIn(".hero h1 .wmark .wm2{font-size:20px;color:#ff344b}", css)   # the same as the site's
        lines = code.splitlines()
        for row in ("  FitCheckRow(UsageBox, CustomMessage('setup_installer_usage_choice'));", "FitCheckRow(TermsAgree, CustomMessage('setup_installer_terms_agree'));"):   # rows as tall as their wrapped words, as code (not inside a comment)
            self.assertTrue([l for l in lines if row.strip() in l and "//" not in l.split(row.strip())[0]], row)
        # no words reach the background's horizon line; the desktop shortcut starts checked
        self.assertIn("Note.Top := SafeBottom(TermsPage.Surface) - Note.Height;", code); self.assertIn("HORIZON_PCT = 80;", code)
        self.assertIn("hz = round(H * 0.80)", art_py.split("def back(pct):", 1)[1])
        tasks = s.split("\n[Tasks]\n", 1)[1].split("\n[", 1)[0]; self.assertIn('Name: "desktopicon"', tasks); self.assertNotIn("Flags: unchecked", tasks)
        self.assertNotIn("ScaleX(LABEL_INDENT)", code); self.assertEqual(code.count("Left := LabelIndent;"), 3)   # the note, the description and its button under the box's words
        # (the k3f4 Sandbox run) a silent setup must not stop at the terms page's disabled Next ("Failed to proceed to next wizard page"),
        # the last page before installing says Install, and the files the pages extract come first (solid compression: no 20 s wait)
        self.assertIn("WizardForm.NextButton.Enabled := TermsAgree.Checked[0] or WizardSilent;", code)
        self.assertIn("if CurPageID = wpSelectTasks then WizardForm.NextButton.Caption := SetupMessage(msgButtonInstall);", code)
        self.assertIn("\nSelectTasksLabel2=Classic Cart Studio will be in your Start menu. You can also put it on your desktop. Then click Install.\n", resolved(s))   # its words name that button
        files = s.split("\n[Files]\n", 1)[1].split("\n[", 1)[0]
        self.assertLess(files.rfind("Flags: dontcopy"), files.index('Source: "{#SourceDir}\\*"'))
        for key, name in (("WizardImageFile", "wizard-panel"), ("WizardSmallImageFile", "wizard-wordmark"), ("WizardBackImageFile", "wizard-back")):
            files = [f"..\\publish\\assets\\installer\\{name}-{pct}.png" for pct in (100, 125, 150, 175, 200, 250)]
            self.assertIn(f"\n{key}={','.join(files)}\n", setup)
            for pct in (100, 125, 150, 175, 200, 250): self.assertTrue(os.path.isfile(os.path.join(art, f"{name}-{pct}.png")), (name, pct))
        self.assertNotIn(".bmp", s); self.assertNotIn("wizard-*.bmp", rd(os.path.join(REPO, ".github", "workflows", "release.yml")))
        self.assertIn("#if Ver < EncodeVer(6, 7, 0)", s)
        msgs = resolved(s).split("\n[Messages]\n", 1)[1].split("\n[", 1)[0]
        self.assertEqual(msgs.count("Click Next"), 1); self.assertIn("\nClickNext=Click Next to get started.\n", msgs)   # Setup adds that sentence itself, once
        for tech in ("administrator", "ROM", "EULA", "GPL", "registry", "Setup has", "Setup will"): self.assertNotIn(tech, msgs, tech)   # plain words
        self.assertIn("TermsAgree.WantTabs := True;", s); self.assertIn("UsageBox.WantTabs := True;", s)   # check-box look: no list box or selection bar

INSTALLER_ON = '{"schema":"ccs-usage-choice/1","choice":"on","source":"installer"}'
USAGE_LABEL = "Send optional usage and diagnostic data (recommended)"   # (Q2)
USAGE_DESC = ("Help improve Classic Cart Studio's performance and reliability. Reports contain no personal identifiers and are never used for advertising or marketing. "
              "You can change this setting at any time under Studio \u2192 Usage Reporting.")
USAGE_TXT = os.path.join(REPO, "tools", "publish", "assets", "legal", "USAGE-REPORTS.txt")
ROWS = ("None are sent, and the Windows app makes no remote request for them.",
        "because the Usage Reporting choice does not cover it. A content or privacy blocker can block it without breaking the website.",
        "These providers process connection information, such as your IP address, and may keep security and access records under their own terms.",
        "Classic Cart Studio has no compulsory usage reporting.")

if __name__ == "__main__":
    r = unittest.main(exit=False, verbosity=2).result; print(f"RESULT {r.testsRun - len(r.failures) - len(r.errors)} / {r.testsRun}"); sys.exit(0 if r.wasSuccessful() else 1)
