// Classic Cart Studio console backup and restore engine tests: the console's own Auto-Shutdown setting (the NES Classic menu's Settings
// screen; /var/lib/clover/profiles/0/shutdown.txt, the seconds without controller input, 0 = Off) as Prepare Console and Console Restore
// read it, propose it (Off on a console Classic Cart Studio has not set it on before), write it once and read it back; with Off also the
// menu's own first-Settings flag in its save (MenuSave), so that opening Settings does not put On back. GPL-3.0-or-later.
// Simulated consoles only (files on this PC): SimulatedConsole's clover-profile folder stands in for the menu's profile folder (its
// home-menu/save for the menu's save) and its ccs-data/auto-shutdown for the note of the choice; the real-console boundaries stay closed.
using CcsBackup.Archive;
using CcsBackup.Device;
using CcsBackup.Engine;
using CcsBackup.Library;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using static CcsBackup.Tests.Program;

namespace CcsBackup.Tests
{
    static partial class Tests
    {
        static string AsdFileIn(string c) => Path.Combine(c, "clover-profile", "shutdown.txt");
        static string AsdNoteIn(string c) => Path.Combine(c, "ccs-data", "auto-shutdown");
        /// <summary>the console menu's setting as a test leaves it: null, the profile folder without the file (the menu's own default)</summary>
        static void SetAsd(string c, string text)
        {
            Directory.CreateDirectory(Path.Combine(c, "clover-profile"));
            if (text == null) { if (File.Exists(AsdFileIn(c))) File.Delete(AsdFileIn(c)); } else File.WriteAllText(AsdFileIn(c), text);
        }
        static string AsdIn(string c) => File.Exists(AsdFileIn(c)) ? File.ReadAllText(AsdFileIn(c)) : Directory.Exists(Path.Combine(c, "clover-profile")) ? "absent" : "no profile";
        static string AsdNote(string c) => File.Exists(AsdNoteIn(c)) ? File.ReadAllText(AsdNoteIn(c)) : "none";
        static AddonChoice WithAsd(AddonChoice a, string asd) { a.AutoShutdown = asd; return a; }
        static string AsdWrites(string c) => Listed(Writes(c).Where(w => w.StartsWith("ashut ", StringComparison.Ordinal)));
        /// <summary>a console state as ccsprep mstate reports it, with these Auto-Shutdown lines (null: an answer without them)</summary>
        static MethodState AsdState(string ashut, string record, string menu = null) => MethodState.Parse("hakchi=v1.0.4-126\nstart=none\nfree=1\nregistry=ok\n"
            + (ashut == null ? "" : "ashut=" + ashut + "\nashut_record=" + record + "\n") + (menu == null ? "" : "ashut_menu=" + menu + "\n") + "home_pointer=absent\nhome_identity=absent\nram=1\nresult mstate ok\n", 0);
        /// <summary>the menu's own save as ccsprep mstate reports it: "file JSONSHA HASHSHA BASE64" (check: its check file's text; null: the right one)</summary>
        static string MenuLine(byte[] js, string check = null) => "file " + MenuSave.Sha(js) + " " + MenuSave.Sha(Encoding.ASCII.GetBytes(check ?? MenuSave.Crc(js))) + " " + Convert.ToBase64String(js);
        /// <summary>a made-up save of the menu's own kind (one JSON object on one line; the same as ccs_install.py menu_save_sample)</summary>
        static byte[] MenuSample(bool unset) => Encoding.UTF8.GetBytes(unset ? "{\"info\":{\"version\":1},\"current_game_code\":\"CLV-P-NAAAE\",\"sortrule\":0,\"recently_count\":0,\"setting\":{\"display\":0}}"
            : "{\"info\":{\"version\":1},\"current_game_code\":\"CLV-P-NAAAE\",\"autoShutdown_initialized\":true,\"sortrule\":0,\"recently_count\":0,\"setting\":{\"display\":0}}");
        static string MenuJsonIn(string c) => Path.Combine(c, "clover-profile", "home-menu", "save", "system-save.json");
        static void SetMenuSave(string c, byte[] js, string check = null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(MenuJsonIn(c)));
            if (js == null) { File.Delete(MenuJsonIn(c)); File.Delete(MenuJsonIn(c) + ".hash"); return; }
            File.WriteAllBytes(MenuJsonIn(c), js); File.WriteAllText(MenuJsonIn(c) + ".hash", check ?? MenuSave.Crc(js));
        }
        static string MenuSaveIn(string c) => File.Exists(MenuJsonIn(c)) ? File.ReadAllText(MenuJsonIn(c)) + " " + (File.Exists(MenuJsonIn(c) + ".hash") ? File.ReadAllText(MenuJsonIn(c) + ".hash") : "-") : "absent";
        static string AsdFile(string seconds) => "file " + seconds + " " + AutoShutdownSetting.ValueSha(seconds);

        public static void AutoShutdown()
        {
            var nes = StorageSpec.NesModel; var snes = StorageSpec.SnesModel;
            Part("the setting and the choice, without a console", () =>
            {
                Check(Methods.Steps.Contains("ashut") && AutoShutdownSetting.FilePath == "/var/lib/clover/profiles/0/shutdown.txt" && AutoShutdownSetting.On == 3600
                      && AutoShutdownSetting.HasSetting(nes) && !AutoShutdownSetting.HasSetting(snes),
                      "Auto-Shutdown is the NES Classic menu's own setting (its profile's shutdown.txt, 3600 seconds when on); the Super NES Classic has no such setting; its step is ashut");
                // a never-noted NES Classic: the file absent (the menu's own On) or On: the default proposes Off and changes the value
                var a1 = AutoShutdownSetting.Of(AsdState("absent", "none"), nes, "default");
                var a2 = AutoShutdownSetting.Of(AsdState(AsdFile("3600"), "none"), nes, "default");
                Check(a1.Refusal == null && a1.Now == "on" && a1.Seconds == 3600 && a1.Want == "off" && a1.Change == "value" && a1.Value == "0" && a1.Expect == "absent" && a1.Record == null
                      && a2.Change == "value" && a2.Value == "0" && a2.Expect == AutoShutdownSetting.ValueSha("3600") && a1.Text.StartsWith("Turns Auto-Shutdown off", StringComparison.Ordinal),
                      "first use on an NES Classic (no note of a choice yet): Off proposed, whether the menu's file is absent (its own On) or On (" + a1.Text + ")");
                // the choice noted: an explicit On is kept, never reset; Off stays Off; the default changes nothing
                var k1 = AutoShutdownSetting.Of(AsdState(AsdFile("3600"), "on"), nes, "default");
                var k2 = AutoShutdownSetting.Of(AsdState(AsdFile("0"), "off"), nes, "default");
                var k3 = AutoShutdownSetting.Of(AsdState(AsdFile("3600"), "off"), nes, "default");
                Check(k1.Change == null && k1.Want == "on" && k2.Change == null && k2.Want == "off" && k3.Change == null && k3.Want == "on" && k1.Refusal == null && k3.Refusal == null,
                      "a console whose choice is noted: the default keeps what the console has now, On kept On (also when it was set On in the console's own menu after Off was noted), Off kept Off");
                // Off noted and the file gone since (hakchi's network scripts or its download helper delete it; the console's own Settings screen
                // writes it, never deletes it): the model's own On is back, and the default proposes Off again; On noted with the file gone stays On
                var g1 = AutoShutdownSetting.Of(AsdState("absent", "off"), nes, "default");
                var g2 = AutoShutdownSetting.Of(AsdState("absent", "on"), nes, "default");
                Check(g1.Refusal == null && g1.Now == "on" && g1.Want == "off" && g1.Change == "value" && g1.Value == "0" && g1.Expect == "absent" && g1.Record == "off"
                      && g1.Text.StartsWith("Turns Auto-Shutdown off", StringComparison.Ordinal) && g2.Refusal == null && g2.Change == null && g2.Want == "on",
                      "Off noted and the console's file gone since: Off proposed again (" + g1.Text + "); On noted with the file gone: kept On");
                // already Off without a note: only the note is written (with another change); a person's explicit On is kept with its own time
                var r1 = AutoShutdownSetting.Of(AsdState(AsdFile("0"), "none"), nes, "default");
                var r2 = AutoShutdownSetting.Of(AsdState(AsdFile("1800"), "none"), nes, "on");
                var r3 = AutoShutdownSetting.Of(AsdState(AsdFile("1800"), "on"), nes, "off");
                var r4 = AutoShutdownSetting.Of(AsdState(AsdFile("0"), "off"), nes, "on");
                Check(r1.Change == "record" && r1.Value == null && r1.RecordWant == "off" && r1.Want == "off" && r2.Change == "record" && r2.Value == null && r2.RecordWant == "on" && r2.WantText.Contains("30 minutes")
                      && r2.Text.StartsWith("Keeps Auto-Shutdown on", StringComparison.Ordinal) && r2.StepArgs[0] == "keep" && r2.StepArgs[1] == "on" && r2.StepArgs[3] == "none"
                      && r3.Change == "value" && r3.Value == "0" && r3.RecordWant == "off" && r4.Change == "value" && r4.Value == "3600" && r4.Want == "on",
                      "Off already: only the note of the choice (the setting not written again); On with the console's own time (30 minutes) chosen: that time kept, never replaced by an hour, only the note written; an explicit Off or On changes the value (" + r2.Text + ")");
                // an explicit choice the console already has, against a note that says otherwise (in both directions): only the note is
                // written, so a later default reads the choice in force (the console's file deleted later brings the menu's own On back,
                // which is kept On, not turned Off); the setting is not written again
                var e1 = AutoShutdownSetting.Of(AsdState(AsdFile("3600"), "off"), nes, "on");
                var e2 = AutoShutdownSetting.Of(AsdState(AsdFile("0"), "on"), nes, "off");
                var e3 = AutoShutdownSetting.Of(AsdState("absent", "on"), nes, "default");
                Check(e1.Refusal == null && e1.Change == "record" && e1.Value == null && e1.RecordWant == "on" && e1.StepArgs.SequenceEqual(new[] { "keep", "on", AutoShutdownSetting.ValueSha("3600"), "off", "-", "-", "-", "-", "0" })
                      && e2.Change == "record" && e2.Value == null && e2.RecordWant == "off" && e2.StepArgs[3] == "on" && e3.Want == "on" && e3.Change == null,
                      "an explicit On where the console is On and the note says Off: only the note becomes on (then a deleted file keeps On); the reverse, an explicit Off where it is Off and the note says On: only the note becomes off");
                // unknown or unreadable: nothing invented; the default leaves it as it is, an explicit choice is refused
                var u1 = AutoShutdownSetting.Of(AsdState("unknown", "none"), nes, "default");
                var u2 = AutoShutdownSetting.Of(AsdState("unknown", "none"), nes, "off");
                var u3 = AutoShutdownSetting.Of(AsdState(null, null), nes, "default");
                var u4 = AutoShutdownSetting.Of(null, nes, "on");
                var u5 = AutoShutdownSetting.Of(AsdState(AsdFile("3600"), "unknown"), nes, "off");
                var u6 = AutoShutdownSetting.Of(AsdState(AsdFile("3600"), "unknown"), nes, "default");
                Check(u1.Refusal == null && u1.Change == null && u1.Now == "unknown" && u1.WantText.Contains("left as it is") && (u2.Refusal ?? "").Contains("could not be read") && u3.Change == null && u3.Now == "unknown"
                      && u4.Refusal != null && (u5.Refusal ?? "").Contains("could not be read") && u6.Change == null && u6.Refusal == null,
                      "a setting that cannot be read (or an earlier preparation image that does not report it): left as it is by the default, an explicit change refused; an unreadable note of the choice the same (" + u2.Refusal + ")");
                // the Super NES Classic: no setting, no switch; the default leaves it, an explicit choice is refused
                var s1 = AutoShutdownSetting.Of(AsdState("absent", "none"), snes, "default");
                var s2 = AutoShutdownSetting.Of(AsdState("absent", "none"), snes, "off");
                var s3 = AutoShutdownSetting.Of(AsdState(AsdFile("0"), "none"), snes, "on");
                Check(s1.Refusal == null && s1.Change == null && s1.Now == "none" && !s1.Setting && s1.NowText.Contains("no Auto-Shutdown") && (s2.Refusal ?? "").Contains("no Auto-Shutdown setting") && s3.Refusal != null,
                      "Super NES Classic: no Auto-Shutdown setting; the default changes nothing, an explicit Off or On is refused (" + s1.NowText + "; " + s2.Refusal + ")");
                var k = AutoShutdownSetting.Of(AsdState("unknown", "none"), nes, "keep"); var bad = AutoShutdownSetting.Of(AsdState("absent", "none"), nes, "sometimes");
                Check(k.Change == null && k.Refusal == null && bad.Refusal != null && AutoShutdownSetting.Of(AsdState(AsdFile("3600"), "none"), nes, "keep").Change == null,
                      "keep (a removal or an update): left exactly as it is, never written; an unknown choice is refused (" + bad.Refusal + ")");
                var cj = AddonChoice.FromJson(Json.Parse(Json.Write(new JObj { { "mod", false }, { "nucleus", "none" }, { "start", "native" }, { "auto", "menu" }, { "auto_shutdown", "off" } })));
                var cb = AddonChoice.FromJson(Json.Parse(Json.Write(new JObj { { "mod", false }, { "nucleus", "none" }, { "start", "native" }, { "auto", "menu" }, { "auto_shutdown", "soon" } })));
                var cd = AddonChoice.FromJson(Json.Parse(Json.Write(new JObj { { "mod", false }, { "nucleus", "none" }, { "start", "native" }, { "auto", "menu" } })));
                Check(cj.AutoShutdown == "off" && cj.Problem() == null && cb.Problem() != null && cd.AutoShutdown == "default" && Json.Parse(Json.Write(cj.ToJson())).S("auto_shutdown") == "off",
                      "a request's auto_shutdown: off, on, default, keep; anything else is refused; a request without it means the default");
                // the console's state: the setting's lines read and bound by the digest; the digest without them tells a change of only the setting
                var st1 = AsdState(AsdFile("3600"), "none"); var st2 = AsdState(AsdFile("0"), "none");
                var badSt = AsdState("file 00 " + new string('a', 64), "none"); var badRec = AsdState("absent", "maybe");
                Check(st1.Ok && st1.Ashut == AsdFile("3600") && st1.AshutRecord == "none" && st1.Digest() != st2.Digest() && st1.Digest(false) == st2.Digest(false) && !badSt.Ok && badSt.Problem != null && !badRec.Ok,
                      "ccsprep mstate's ashut and ashut_record lines: read exactly, part of the state's digest; any other form refused (" + badSt.Problem + ")");
                // the menu's own save: read with its bytes, its state from them; bound by the digest; a save whose bytes are not the SHA-256 it names is refused
                var un = MenuSample(true); var se = MenuSample(false);
                var m1 = AsdState(AsdFile("3600"), "none", MenuLine(un)); var m2 = AsdState(AsdFile("3600"), "none", MenuLine(se)); var m3 = AsdState(AsdFile("3600"), "none", "absent");
                var m4 = AsdState(AsdFile("3600"), "none", MenuLine(un, "0000000000000000")); var m5 = AsdState(AsdFile("3600"), "none", "unknown");
                var mb = AsdState(AsdFile("3600"), "none", "file " + MenuSave.Sha(se) + " " + MenuSave.Sha(Encoding.ASCII.GetBytes(MenuSave.Crc(un))) + " " + Convert.ToBase64String(un));
                Check(m1.Ok && m1.AshutMenuState == "unset" && m2.AshutMenuState == "set" && m3.AshutMenuState == "absent" && m4.AshutMenuState == "unverified" && m5.AshutMenuState == "unverified"
                      && m1.Digest() != m2.Digest() && m1.Digest(false) == m2.Digest(false) && m1.Digest() != st1.Digest() && !mb.Ok && !m1.Canonical().Contains(Convert.ToBase64String(un)),
                      "ccsprep mstate's ashut_menu line: the menu's save and its check file, read with the save's bytes (its first-Settings flag set or not, absent, or unverified: a wrong check value, anything unknown); part of the digest (by SHA-256); bytes that are not the SHA-256 they name refused");
                // the menu's check value (CRC-64, polynomial 0x1B reflected, start 0, no final XOR) and the exact edit, the same as Classic Cart
                // Studio's console engine computes them (ccs_install.py menu_save_crc and menu_save_edit, its values here)
                var ed = MenuSave.Edit(un); var b2 = Encoding.UTF8.GetBytes("{\"a\":1,\"autoShutdown_initialized\":false,\"z\":[1,2]}"); var ed2 = MenuSave.Edit(b2);
                Check(MenuSave.Crc(Encoding.ASCII.GetBytes("123456789")) == "46A5A9388A5BEFFE" && MenuSave.Crc(new byte[0]) == "0000000000000000" && MenuSave.Crc(un) == "EC31F778D9CDC198" && MenuSave.Crc(se) == "C3C78BAD8BE9151B"
                      && ed != null && Encoding.UTF8.GetString(ed.Value.json) == "{\"info\":{\"version\":1},\"current_game_code\":\"CLV-P-NAAAE\",\"sortrule\":0,\"recently_count\":0,\"setting\":{\"display\":0},\"autoShutdown_initialized\":true}" && ed.Value.check == "1A11EBEB86D91F31"
                      && ed2 != null && Encoding.UTF8.GetString(ed2.Value.json) == "{\"a\":1,\"autoShutdown_initialized\":true,\"z\":[1,2]}" && ed2.Value.check == "0E1DFB895CE1A6A4"
                      && MenuSave.Edit(se) == null && MenuSave.Edit(Encoding.UTF8.GetBytes("{}")) == null && MenuSave.Edit(Encoding.UTF8.GetBytes("{\"a\":1,\"A\":2}")) == null
                      && MenuSave.Edit(Encoding.UTF8.GetBytes("{\"x\":\"autoShutdown_initialized\",\"autoShutdown_initialized\":false,\"y\":{\"autoShutdown_initialized\":null}}")) == null
                      && MenuSave.Edit(Encoding.UTF8.GetBytes("[1]")) == null && MenuSave.Edit(Encoding.UTF8.GetBytes("{\"autoShutdown_initialized\":0}")) == null,
                      "the menu's check value and the exact edit, as the console engine computes them: the flag added at the end, or a false one made true in place, nothing else changed; none where it is already set (0 counts as set, as the menu reads it), on an empty object, a name used twice, more than one place it could be, or anything but an object");
            });

            var sA = SettingsIn(NewDir("auto-shutdown"), false); var actx = Ctx(sA, ImageKind.Method);
            Part("Console Restore on a never-noted NES Classic: Off proposed, written once with the change and read back", () =>
            {
                var c = SmallConsole("modified", true); SetInstalled(c, Methods.Mod); SetAsd(c, null);
                var au = new WriteAuthority("t", HwidA, new[] { "ashut" }, () => true, "t");
                var zz = new string('a', 64);
                string[] A(params string[] x) => x;
                foreach (var args in new[] { A("0", "off", "absent", "none"), A("0", "off", "absent"), A("0\n", "off", "absent", "none", "-", "-", "-", "-", "0"), A("0", "yes", "absent", "none", "-", "-", "-", "-", "0"),
                                             A("1234567", "on", "absent", "none", "-", "-", "-", "-", "0"), A("0", "off", "ABSENT", "none", "-", "-", "-", "-", "0"), A("-1", "off", "absent", "none", "-", "-", "-", "-", "0"),
                                             A("../0", "off", "absent", "none", "-", "-", "-", "-", "0"), A("keep", "keep", "absent", "keep", "-", "-", "-", "-", "0"), A("0", "off", "absent", "keep", "-", "-", "-", "-", "0"),
                                             A("0", "keep", "absent", "none", "-", "-", "-", "-", "0"), A("0", "off", "absent", "none", "-", "-", "-", "-", "5"), A("keep", "off", "absent", "none", zz, zz, zz, "0123456789abcdef", "10"),
                                             A("keep", "off", "absent", "none", zz, "-", zz, "0123456789ABCDEF", "10"), A("keep", "off", "absent", "none", zz, zz, zz, "0123456789ABCDEF", "65537"), A("keep", "off", "absent", "none", zz, zz, zz, "0123456789ABCDEF", "0") })
                    Check(Throws<ArgumentException>(() => OpenMethod(c).PrepStep("ashut", au, args)) && Writes(c).Count == 0 && AsdIn(c) == "absent",
                          "ashut with arguments outside its form (" + string.Join(" ", args).Replace("\n", "\\n") + "): refused before the console is asked, nothing written");
                var good = A("keep", "off", "absent", "none", zz, zz, MenuSave.Sha(new byte[] { 1, 2, 3 }), "0123456789ABCDEF", "3");
                Check(Throws<ArgumentException>(() => OpenMethod(c).PrepStep("ashut", au, good)) && Throws<ArgumentException>(() => OpenMethod(c).PrepStep("ashut", au, good, new byte[] { 1, 2, 4 }))
                      && Throws<ArgumentException>(() => OpenMethod(c).PrepStep("ashut", au, A("0", "off", "absent", "none", "-", "-", "-", "-", "0"), new byte[] { 1 })) && Writes(c).Count == 0,
                      "ashut's input: the new save is sent exactly when the save changes, with the size and SHA-256 its arguments name; anything else is refused before the console is asked");
                var con = OpenMethod(c);
                var (p, r) = MethodEngine.Prepare(con, actx, Choice(false));
                var pj = p == null ? null : Json.Parse(Json.Write(p.ToJson()));
                Check(r == null && p.Steps.SequenceEqual(new[] { "unlist", "ashut" }) && p.AutoShutdown.Change == "value" && p.AutoShutdown.Want == "off" && p.AutoShutdown.Now == "on" && p.AutoShutdown.Value == "0"
                      && p.Text.Contains("Turns Auto-Shutdown off") && p.Notes.Any(n => n.Contains(AutoShutdownSetting.FilePath) && n.Contains(AutoShutdownSetting.RecordPath)) && pj.O("auto_shutdown")?.S("want") == "off"
                      && Writes(c).Count == 0 && AsdIn(c) == "absent",
                      "CCS Mod removed on a console where Classic Cart Studio never set Auto-Shutdown: the review shows it On now and proposes Off, the step last, both files named; nothing written yet (" + Flat(r?.Problem ?? p.Text) + ")");
                // bound to the review: the plan changed, or the menu wrote its setting after the review: refused, nothing written
                var dg = p.Digest; var v0 = p.AutoShutdown.Value; p.AutoShutdown.Value = "60";
                var t1 = MethodEngine.Execute(con, p, dg, p.Nonce, actx).State; p.AutoShutdown.Value = v0;
                SetAsd(c, "3600");
                var t2 = MethodEngine.Execute(con, p, p.Digest, p.Nonce, actx);
                SetAsd(c, null);
                Check(t1 == "refused" && t2.State == "refused" && (t2.Problem ?? "").Contains("Auto-Shutdown setting changed since the review") && Writes(c).Count == 0 && p.Nonce != null,
                      "Auto-Shutdown is part of the plan's digest, and a setting changed on the console after the review (its menu writing it) is refused with that reason; nothing written (" + t2.Problem + ")");
                // another console connected with the plan: refused, nothing written on either
                var c2 = SmallNes(HwidB, true); SetInstalled(c2, Methods.Mod); SetAsd(c2, null);
                var t3 = MethodEngine.Execute(OpenMethod(c2), p, p.Digest, p.Nonce, actx);
                Check(t3.State == "refused" && Writes(c2).Count == 0 && Writes(c).Count == 0 && AsdIn(c2) == "absent" && AsdIn(c) == "absent",
                      "the reviewed change confirmed with another console connected: refused, nothing written on either console (" + t3.Problem + ")");
                GoneConsole(c2);
                var o = MethodEngine.Execute(con, p, p.Digest, p.Nonce, actx); Gone(p.ProtectivePath);
                var rec = o.RecordFile == null ? null : Record.Load(o.RecordFile); var ra = rec?.O("after")?.O("auto_shutdown");
                Check(o.State == "scheduled" && Writes(c).SequenceEqual(new[] { "unlist ccs-mod", "ashut 0 off" }) && AsdIn(c) == "0" && AsdNote(c) == "off\n"
                      && ra?.S("want") == "off" && ra?.S("before") == "on" && ra?.S("change") == "value" && ra?.S("file_now") == AsdFile("0") && ra?.S("record_now") == "off",
                      "confirmed: the removal list, then the setting written once (0) with the note of the choice, read back; the change record keeps before and after (" + o.Problem + "; " + Listed(Writes(c)) + ")");
                var ns = SimulatedConsole.NormalStart(c);
                Check(Installed(c).Count == 0 && AsdIn(c) == "0", "the next normal start removes CCS Mod; Auto-Shutdown stays Off (" + Listed(ns) + ")");
                // with the choice noted: nothing proposed again; a later On made in the console's own menu is kept
                var (q1, qr1) = MethodEngine.Prepare(OpenMethod(c), actx, Choice(false, "direct"));
                SetAsd(c, "3600");
                var (q2, qr2) = MethodEngine.Prepare(OpenMethod(c), actx, Choice(false, "direct"));
                Check(q1 != null && !q1.Steps.Contains("ashut") && q1.AutoShutdown.Change == null && q2 != null && !q2.Steps.Contains("ashut") && q2.AutoShutdown.Want == "on" && AsdIn(c) == "3600",
                      "the choice noted: a later change proposes nothing about Auto-Shutdown, and On set afterwards in the console's own menu is kept, not reset (" + Listed(q1?.Steps) + "; " + Listed(q2?.Steps) + "; " + Flat(qr1?.Problem ?? qr2?.Problem) + ")");
                Gone(q1?.ProtectivePath, q2?.ProtectivePath);
                // only the setting: Off, then On again, each one written and read back, nothing waits for hakchi (the note already says Off, so
                // Off writes the setting alone; On writes the setting and the note)
                int w0 = Writes(c).Count; string Since() => Listed(Writes(c).Skip(w0));
                var con3 = OpenMethod(c); var (a, ar) = MethodEngine.Prepare(con3, actx, WithAsd(Choice(false), "off"));
                var ao = a == null ? null : MethodEngine.Execute(con3, a, a.Digest, a.Nonce, actx); Gone(a?.ProtectivePath);
                var con4 = OpenMethod(c); var (b, br) = MethodEngine.Prepare(con4, actx, WithAsd(Choice(false), "on"));
                var bo = b == null ? null : MethodEngine.Execute(con4, b, b.Digest, b.Nonce, actx); Gone(b?.ProtectivePath);
                Check(a != null && a.Steps.SequenceEqual(new[] { "ashut" }) && ao?.State == "setting-set" && ao.Ok && b != null && b.Steps.SequenceEqual(new[] { "ashut" }) && bo?.State == "setting-set"
                      && Since() == "ashut 0 keep, ashut 3600 on" && AsdIn(c) == "3600" && AsdNote(c) == "on\n" && Waiting(c).Count == 0,
                      "only Auto-Shutdown changed (Off, then On): the setting alone, written and read back each time (setting-set), nothing waiting for hakchi (" + Flat(ar?.Problem ?? br?.Problem ?? bo?.Problem) + "; " + Listed(a?.Steps) + " " + ao?.State + ", " + Listed(b?.Steps) + " " + bo?.State + "; " + Since() + "; " + AsdIn(c) + " " + Flat(AsdNote(c)) + ")");
                var bk = BackupFiles(sA);
                var (k1, kr1) = MethodEngine.Prepare(OpenMethod(c), actx, WithAsd(Choice(false), "keep"));
                var (k2, kr2) = MethodEngine.Prepare(OpenMethod(c), actx, WithAsd(Choice(false), "on"));
                Check(k1 == null && kr1.Problem.Contains("Nothing to change") && k2 == null && kr2.Problem.Contains("Nothing to change") && Since() == "ashut 0 keep, ashut 3600 on" && BackupFiles(sA) == bk,
                      "nothing to change (the add-ons as they are, Auto-Shutdown kept or chosen as it is): refused before any backup or write (" + Flat(kr1?.Problem) + "; " + Flat(kr2?.Problem) + "; " + Since() + ")");
                // a time of the console's own: kept by the default and by On; Off changes it
                SetAsd(c, "1800");
                var (m1, mr1) = MethodEngine.Prepare(OpenMethod(c), actx, Choice(false, "direct"));
                Check(m1 != null && m1.AutoShutdown.Change == null && m1.AutoShutdown.Now == "on" && m1.AutoShutdown.NowText.Contains("30 minutes") && !m1.Steps.Contains("ashut"),
                      "the console's own time (30 minutes): shown as it is and kept; never replaced by an hour (" + m1?.AutoShutdown.NowText + Flat(mr1?.Problem) + ")");
                Gone(m1?.ProtectivePath);
                // interrupted: the console fails the write; stopped there, nothing written again, no restore attempted, the choice not lost
                File.WriteAllText(Path.Combine(c, "faults.json"), "{\"prep\": {\"step\": \"ashut\"}}");
                var con5 = OpenMethod(c); var (x, _) = MethodEngine.Prepare(con5, actx, WithAsd(Choice(false), "off"));
                var xo = MethodEngine.Execute(con5, x, x.Digest, x.Nonce, actx); File.Delete(Path.Combine(c, "faults.json")); Gone(x.ProtectivePath);
                Check(xo.State == "stopped" && xo.Done.Count == 0 && Record.Load(xo.RecordFile).S("state") == "stopped" && AsdIn(c) == "1800" && AsdNote(c) == "on\n" && Since() == "ashut 0 keep, ashut 3600 on",
                      "the console fails the Auto-Shutdown write: stopped there with its record, nothing written again, the earlier setting and note as they were (" + xo.Problem + "; " + xo.State + " " + xo.Done.Count + "; " + AsdIn(c) + " " + Flat(AsdNote(c)) + "; " + Since() + ")");
                // written, then changed again behind it (the menu): the readback fails, stopped, not written again
                File.WriteAllText(Path.Combine(c, "faults.json"), "{\"asd_after\": \"3600\"}");
                var con6 = OpenMethod(c); var (y, _) = MethodEngine.Prepare(con6, actx, WithAsd(Choice(false), "off"));
                var yo = MethodEngine.Execute(con6, y, y.Digest, y.Nonce, actx); File.Delete(Path.Combine(c, "faults.json")); Gone(y.ProtectivePath);
                Check(yo.State == "stopped" && (yo.Problem ?? "").Contains("does not read back as chosen") && Since() == "ashut 0 keep, ashut 3600 on, ashut 0 off",
                      "the setting reads back otherwise after its write: stopped with that reason, written once and not again (" + yo.Problem + "; " + Since() + ")");
                // a new connection's review finishes it
                var con7 = OpenMethod(c); var (z, zr) = MethodEngine.Prepare(con7, actx, WithAsd(Choice(false), "off"));
                var zo = z == null ? null : MethodEngine.Execute(con7, z, z.Digest, z.Nonce, actx); Gone(z?.ProtectivePath);
                Check(zo?.State == "setting-set" && AsdIn(c) == "0" && AsdNote(c) == "off\n", "a new review on a new connection sets it: Off, read back (" + Flat(zr?.Problem ?? zo?.Problem) + ")");
                GoneConsole(c); GoneBackups(sA);
            });

            Part("a setting that cannot be read, and a console without the setting", () =>
            {
                var c = SmallConsole("modified", true); SetInstalled(c, Methods.Mod);   // no profile folder: the setting cannot be read
                var f0 = BackupFiles(sA);
                var (n1, nr1) = MethodEngine.Prepare(OpenMethod(c), actx, WithAsd(Choice(false), "off"));
                Check(n1 == null && (nr1.Problem ?? "").Contains("could not be read") && BackupFiles(sA) == f0 && Writes(c).Count == 0,
                      "the setting cannot be read: an explicit Off is refused before any backup or write (" + nr1?.Problem + ")");
                Directory.CreateDirectory(AsdFileIn(c));   // a folder where the file is: unreadable too
                var (n2, nr2) = MethodEngine.Prepare(OpenMethod(c), actx, Choice(false));
                Check(n2 != null && n2.Steps.SequenceEqual(new[] { "unlist" }) && n2.AutoShutdown.Now == "unknown" && n2.AutoShutdown.Change == null && Writes(c).Count == 0,
                      "the setting unreadable (a folder in its place): the default leaves it as it is and the other change goes on without it (" + Listed(n2?.Steps) + "; " + Flat(nr2?.Problem) + ")");
                Gone(n2?.ProtectivePath); Directory.Delete(AsdFileIn(c)); SetAsd(c, "3600");
                Directory.CreateDirectory(Path.GetDirectoryName(AsdNoteIn(c))); File.WriteAllText(AsdNoteIn(c), "maybe\n");
                var (n3, nr3) = MethodEngine.Prepare(OpenMethod(c), actx, WithAsd(Choice(false), "off"));
                var (n4, nr4) = MethodEngine.Prepare(OpenMethod(c), actx, Choice(false));
                Check(n3 == null && (nr3.Problem ?? "").Contains("could not be read") && n4 != null && n4.AutoShutdown.Change == null && n4.AutoShutdown.Want == "on" && AsdIn(c) == "3600",
                      "the note of the choice unreadable: never taken as a first use; the default keeps the setting as it is, an explicit change is refused (" + nr3?.Problem + ")");
                Gone(n4?.ProtectivePath); GoneConsole(c); GoneBackups(sA);

                var sn = SnesPrepared(); SetAsd(sn, null);
                var (sp, sr) = MethodEngine.Prepare(OpenMethod(sn), actx, Choice(false, "direct"));
                var (so, sor) = MethodEngine.Prepare(OpenMethod(sn), actx, WithAsd(Choice(false, "direct"), "off"));
                Check(sp != null && !sp.Steps.Contains("ashut") && !sp.AutoShutdown.Setting && sp.AutoShutdown.Now == "none" && so == null && (sor.Problem ?? "").Contains("no Auto-Shutdown setting") && AsdIn(sn) == "absent" && AsdWrites(sn) == "",
                      "Super NES Classic: no Auto-Shutdown step and no switch; an explicit Off is refused; nothing written (" + Listed(sp?.Steps) + "; " + sor?.Problem + ")");
                Gone(sp?.ProtectivePath); GoneConsole(sn); GoneBackups(sA);
            });

            Part("the worker's add-on pages carry the setting", () =>
            {
                var c = SmallConsole("modified", true); SetInstalled(c, Methods.Mod); SetAsd(c, null);
                var req = new JObj { { "cmd", "method-plan" }, { "console", "simulated" }, { "folder", c }, { "choose", true } };
                Dictionary<string, object> plan = null;
                var evs = WorkerTalk(req, sA, ev =>
                    ev.S("event") == "addon-state" ? Target("method-target", Choice(false)).Set("auto_shutdown", "on")
                    : ev.S("event") == "method-plan" ? Confirm("method-confirm", plan = ev.O("plan")) : null);
                var ws = Ev(evs, "addon-state")?.O("auto_shutdown"); var wr = Last(evs);
                Check(ws != null && ws.B("setting") && ws.S("now") == "on" && ws.S("want") == "off" && ws.S("change") == "value" && !string.IsNullOrEmpty(ws.S("now_text")),
                      "worker: the add-on pages report the console's Auto-Shutdown first (On now, Off proposed on a never-noted console) (" + ws?.S("now_text") + ")");
                Check(plan != null && Strings(plan, "steps").SequenceEqual(new[] { "unlist", "ashut" }) && plan.O("auto_shutdown")?.S("change") == "record" && wr?.S("state") == "scheduled"
                      && !string.IsNullOrEmpty(wr?.S("auto_shutdown")) && AsdIn(c) == "absent" && AsdNote(c) == "on\n" && AsdWrites(c) == "ashut keep on",
                      "worker: On chosen on the page is kept (the console's own setting left exactly as it is, only the note of the choice written), so it is never proposed Off again; the result says so ("
                      + Listed(Strings(plan, "steps")) + "; " + wr?.S("state") + " " + wr?.S("problem") + ")");
                Gone(wr?.S("protective")); GoneConsole(c); GoneBackups(sA);
            });

            Part("the menu's own save: its first-Settings flag set with Off, so opening Settings does not turn Auto-Shutdown back on", () =>
            {
                var un = MenuSample(true); var se = MenuSample(false); var ed = MenuSave.Edit(un).Value; string Txt(byte[] b) => Encoding.UTF8.GetString(b);
                string unSave = Txt(un) + " " + MenuSave.Crc(un), edSave = Txt(ed.json) + " " + ed.check;
                var c = SmallConsole("modified", true); SetInstalled(c, Methods.Mod); SetAsd(c, null); SetMenuSave(c, un);
                // a never-noted console whose menu has never opened Settings: Off proposed, the flag with it
                var con = OpenMethod(c); var (p, r) = MethodEngine.Prepare(con, actx, Choice(false)); var a = p?.AutoShutdown;
                Check(p != null && p.Steps.SequenceEqual(new[] { "unlist", "ashut" }) && a.Change == "value" && a.Want == "off" && a.Flag && a.Lasting && a.LastingText == null && a.Menu == "unset"
                      && a.StepArgs.SequenceEqual(new[] { "0", "off", "absent", "none", MenuSave.Sha(un), MenuSave.Sha(Encoding.ASCII.GetBytes(MenuSave.Crc(un))), MenuSave.Sha(ed.json), ed.check, ed.json.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) })
                      && a.StepInput.SequenceEqual(ed.json) && p.Notes.Any(n => n.Contains(MenuSave.Path)) && Writes(c).Count == 0 && MenuSaveIn(c) == unSave,
                      "Off proposed on a console whose menu has never opened its Settings screen: the review sets the menu's first-Settings flag with it (the exact edit and its check value, over exactly the save it read), the save named in the review; nothing written yet (" + Flat(r?.Problem ?? p?.Text) + ")");
                // the save changed after the review (the menu wrote it): refused before anything; the setting unchanged too
                SetMenuSave(c, Encoding.UTF8.GetBytes(Txt(un).Replace("NAAAE", "NAAAF")));
                var t1 = MethodEngine.Execute(con, p, p.Digest, p.Nonce, actx);
                Check(t1.State == "refused" && (t1.Problem ?? "").Contains("Auto-Shutdown setting changed since the review") && Writes(c).Count == 0 && AsdIn(c) == "absent",
                      "the menu's save changed after the review: refused with that reason, nothing written (" + t1.Problem + ")");
                SetMenuSave(c, un);
                var o = MethodEngine.Execute(con, p, p.Digest, p.Nonce, actx); Gone(p.ProtectivePath);
                var ra = o.RecordFile == null ? null : Record.Load(o.RecordFile).O("after")?.O("auto_shutdown");
                var st = OpenMethod(c).PrepState();
                Check(o.State == "scheduled" && Writes(c).SequenceEqual(new[] { "unlist ccs-mod", "ashut 0 off flag" }) && AsdIn(c) == "0" && AsdNote(c) == "off\n" && MenuSaveIn(c) == edSave
                      && st.AshutMenuState == "set" && ra?.B("flag") == true && (ra?.S("menu_save_now") ?? "").StartsWith("file " + MenuSave.Sha(ed.json) + " ", StringComparison.Ordinal),
                      "confirmed: the setting (0), the menu's save with the flag and its new check value, and the note, in one step, read back; the record keeps the flag (" + o.Problem + "; " + Listed(Writes(c)) + "; " + MenuSaveIn(c) + ")");
                var ns = SimulatedConsole.NormalStart(c);
                var (q, _) = MethodEngine.Prepare(OpenMethod(c), actx, Choice(false));
                Check(q == null || !q.Steps.Contains("ashut"), "the flag set: a later review proposes nothing about Auto-Shutdown (" + Listed(q?.Steps) + ")");
                Gone(q?.ProtectivePath);
                // later choices: On (the setting only, the menu's save as it is), then Off again (the save already set: the setting only)
                int w0 = Writes(c).Count; string Since() => Listed(Writes(c).Skip(w0));
                var c1 = OpenMethod(c); var (b1, _) = MethodEngine.Prepare(c1, actx, WithAsd(Choice(false), "on")); var o1 = b1 == null ? null : MethodEngine.Execute(c1, b1, b1.Digest, b1.Nonce, actx); Gone(b1?.ProtectivePath);
                var c2 = OpenMethod(c); var (b2, _) = MethodEngine.Prepare(c2, actx, WithAsd(Choice(false), "off")); var o2 = b2 == null ? null : MethodEngine.Execute(c2, b2, b2.Digest, b2.Nonce, actx); Gone(b2?.ProtectivePath);
                Check(b1 != null && !b1.AutoShutdown.Flag && o1?.State == "setting-set" && b2 != null && !b2.AutoShutdown.Flag && b2.AutoShutdown.Lasting && o2?.State == "setting-set"
                      && Since() == "ashut 3600 on, ashut 0 off" && MenuSaveIn(c) == edSave && AsdIn(c) == "0" && AsdNote(c) == "off\n",
                      "later choices after the flag: On and Off again each change only the setting and the note; the menu's save is left as it is (" + Since() + ")");
                // Off already with the note, the menu's save unset again (replaced since): the flag alone, the setting and the note as they are
                SetMenuSave(c, un); w0 = Writes(c).Count;
                var c3 = OpenMethod(c); var (f3, fr3) = MethodEngine.Prepare(c3, actx, Choice(false)); var o3 = f3 == null ? null : MethodEngine.Execute(c3, f3, f3.Digest, f3.Nonce, actx); Gone(f3?.ProtectivePath);
                Check(f3 != null && f3.AutoShutdown.Change == "record" && f3.AutoShutdown.Value == null && f3.AutoShutdown.RecordWant == null && f3.AutoShutdown.Flag && f3.Steps.SequenceEqual(new[] { "ashut" })
                      && o3?.State == "setting-set" && Since() == "ashut keep keep flag" && MenuSaveIn(c) == edSave && AsdIn(c) == "0" && AsdNote(c) == "off\n",
                      "Off already and noted, the menu's save unset: the flag alone is proposed and written; the setting and the note as they are (" + Flat(fr3?.Problem ?? o3?.Problem) + "; " + Since() + ")");
                GoneConsole(c); GoneBackups(sA);

                // a part fails: stopped there, nothing written again; a new review finishes only what is missing (CCS Mod kept: the setting's
                // step is the change's only step)
                var d = SmallConsole("modified", true); SetInstalled(d, Methods.Mod); SimulatedConsole.NormalStart(d); SetAsd(d, null); SetMenuSave(d, un);
                foreach (var (at, wrote, after, finish) in new[] { ("menu", "ashut 0 keep (stopped at the menu's save)", unSave, "ashut keep off flag"), ("note", "ashut 0 keep flag (stopped at the note)", edSave, "ashut keep off") })
                {
                    SetAsd(d, null); SetMenuSave(d, un); if (File.Exists(AsdNoteIn(d))) File.Delete(AsdNoteIn(d)); int v0 = Writes(d).Count;
                    File.WriteAllText(Path.Combine(d, "faults.json"), "{\"asd_fail_at\": \"" + at + "\"}");
                    var cx = OpenMethod(d); var (x, xr) = MethodEngine.Prepare(cx, actx, WithAsd(Choice(true), "off"));
                    var xo = x == null ? null : MethodEngine.Execute(cx, x, x.Digest, x.Nonce, actx); File.Delete(Path.Combine(d, "faults.json")); Gone(x?.ProtectivePath);
                    var mid = (AsdIn(d), AsdNote(d), MenuSaveIn(d)); var w1 = Listed(Writes(d).Skip(v0));
                    var cy = OpenMethod(d); var (y, yr) = MethodEngine.Prepare(cy, actx, Choice(true));
                    var yo = y == null ? null : MethodEngine.Execute(cy, y, y.Digest, y.Nonce, actx); Gone(y?.ProtectivePath);
                    Check(xo?.State == "stopped" && w1 == wrote && mid == ("0", "none", after) && yo?.State == "setting-set" && Listed(Writes(d).Skip(v0)) == wrote + ", " + finish
                          && AsdIn(d) == "0" && AsdNote(d) == "off\n" && MenuSaveIn(d) == edSave,
                          "the console fails at " + at + ": stopped with the setting written and nothing written again; the next review (the default) finishes only what is missing (" + Flat(xr?.Problem ?? xo?.Problem) + "; " + Flat(yr?.Problem ?? yo?.Problem) + "; " + xo?.State + " " + yo?.State + "; " + w1 + "; " + mid.Item1 + " " + Flat(mid.Item2) + " " + (mid.Item3 == after) + "; " + Listed(Writes(d).Skip(v0)) + ")");
                }
                GoneConsole(d); GoneBackups(sA);

                // a save that cannot be changed exactly, one that does not check, and none: Off still set, the review says it may not last; never written
                foreach (var (name, setup) in new (string, Action<string>)[] {
                    ("no save", e => { }), ("a check value that does not match", e => SetMenuSave(e, un, "0000000000000000")),
                    ("a save with the flag in two places", e => SetMenuSave(e, Encoding.UTF8.GetBytes("{\"autoShutdown_initialized\":false,\"x\":{\"autoShutdown_initialized\":false}}"))) })
                {
                    var e = SmallConsole("modified", true); SetInstalled(e, Methods.Mod); SimulatedConsole.NormalStart(e); SetAsd(e, null); setup(e); var before = MenuSaveIn(e);
                    var ce = OpenMethod(e); var (g, gr) = MethodEngine.Prepare(ce, actx, Choice(true)); var go = g == null ? null : MethodEngine.Execute(ce, g, g.Digest, g.Nonce, actx); Gone(g?.ProtectivePath);
                    Check(g != null && g.AutoShutdown.Want == "off" && !g.AutoShutdown.Flag && !g.AutoShutdown.Lasting && g.AutoShutdown.LastingText != null && g.Notes.Contains(g.AutoShutdown.LastingText)
                          && go?.State == "setting-set" && AsdWrites(e) == "ashut 0 off" && MenuSaveIn(e) == before && AsdIn(e) == "0",
                          name + ": Off is set and the review says the menu may turn it back on the first time Settings opens; the menu's save is never written or made (" + Flat(gr?.Problem ?? go?.Problem) + "; " + before.Length + "; " + g?.AutoShutdown.Flag + " " + g?.AutoShutdown.Lasting + " " + (g?.AutoShutdown.LastingText != null) + " " + (g != null && g.Notes.Contains(g.AutoShutdown.LastingText)) + " " + go?.State + "; " + AsdWrites(e) + "; " + AsdIn(e) + " " + (MenuSaveIn(e) == before) + ")");
                    GoneConsole(e); GoneBackups(sA);
                }
            });

            Part("a change of the menu's save that stops between its two moves: finished from what this program kept, never guessed", () =>
            {
                var un = MenuSample(true); var se = MenuSample(false); var ed = MenuSave.Edit(un).Value; string Txt(byte[] b) => Encoding.UTF8.GetString(b);
                string unSave = Txt(un) + " " + MenuSave.Crc(un), edSave = Txt(ed.json) + " " + ed.check, half = Txt(ed.json) + " " + MenuSave.Crc(un);
                string OldIn(string c) => File.Exists(MenuJsonIn(c) + ".ccs-old") ? File.ReadAllText(MenuJsonIn(c) + ".ccs-old") : "none";
                bool Staged(string c) => File.Exists(MenuJsonIn(c) + ".ccs-old") || File.Exists(MenuJsonIn(c) + ".hash.ccs-new");
                string Fresh(string hwid = null) { var e = hwid == null ? SmallConsole("modified", true) : SmallNes(hwid, true); SetInstalled(e, Methods.Mod); SimulatedConsole.NormalStart(e); SetAsd(e, null); SetMenuSave(e, un); return e; }
                void Fault(string c, string at) { var f = Path.Combine(c, "faults.json"); if (at == null) File.Delete(f); else File.WriteAllText(f, "{\"asd_fail_at\": \"" + at + "\"}"); }
                (MethodPlan p, MethodOutcome r, MethodOutcome o) Go(string c, AddonChoice ch, string at = null)
                {
                    Fault(c, at); var cn = OpenMethod(c); var (pp, rr) = MethodEngine.Prepare(cn, actx, ch);
                    var oo = pp == null ? null : MethodEngine.Execute(cn, pp, pp.Digest, pp.Nonce, actx); Fault(c, null); Gone(pp?.ProtectivePath); return (pp, rr, oo);
                }
                string Next = global::CcsBackup.L10n.Msg.T("workbench.method_engine.auto_shutdown_menu_save_next"), Fin = global::CcsBackup.L10n.Msg.T("workbench.method_engine.auto_shutdown_finish_interrupted");

                // the control: a save whose flag is already set is never staged or written; a whole change leaves nothing beside the save
                var k0 = Fresh(); SetMenuSave(k0, se); var seSave = MenuSaveIn(k0);
                var (kp, _, ko) = Go(k0, WithAsd(Choice(true), "off"));
                var k1 = Fresh(); var (wp, _, wo) = Go(k1, Choice(true));
                Check(kp != null && !kp.AutoShutdown.Flag && ko?.State == "setting-set" && MenuSaveIn(k0) == seSave && !Staged(k0) && AsdWrites(k0) == "ashut 0 off"
                      && wp != null && wp.AutoShutdown.Flag && wo?.State == "setting-set" && MenuSaveIn(k1) == edSave && !Staged(k1) && AsdWrites(k1) == "ashut 0 off flag",
                      "controls: a save with the flag already set is left exactly as it is with nothing beside it; an uninterrupted change writes the pair whole, nothing left beside it (" + AsdWrites(k0) + "; " + AsdWrites(k1) + ")");
                GoneConsole(k0); GoneConsole(k1); GoneBackups(sA);

                // the check file cannot be moved and the earlier save cannot be put back: the console says so; stopped, nothing written again (the
                // stop says nothing was retried), and the stop says to make the same change again; the next review finishes exactly that pair
                var c = Fresh(); var (op, _, oo) = Go(c, Choice(true), "menu-open");
                var cmid = (MenuSaveIn(c), OldIn(c), AsdIn(c), AsdNote(c)); var (cp, cr, co) = Go(c, Choice(true));
                Check(op != null && op.AutoShutdown.Flag && oo?.State == "stopped" && (oo.Problem ?? "").EndsWith(Next, StringComparison.Ordinal) && cmid == (half, Txt(un), "0", "none")
                      && AsdWrites(c) == "ashut 0 keep (the menu's save left beside its earlier check file), ashut keep off flag"
                      && cp != null && cp.AutoShutdown.Menu == "interrupted" && co?.State == "setting-set" && MenuSaveIn(c) == edSave && !Staged(c) && AsdNote(c) == "off\n",
                      "the console says the menu's save was left between its two moves: stopped with nothing written again, the stop says to make the same change again; the next review finishes only its check file, nothing left beside it (" + Flat(oo?.Problem) + "; " + Flat(cr?.Problem ?? co?.Problem) + "; " + AsdWrites(c) + ")");
                GoneConsole(c); GoneBackups(sA);

                // the step's process stops between the two moves (no answer): stopped, and the stop says to make the same change again; the
                // new save stays beside the earlier check file with this program's copy of the earlier save; the next review finishes exactly that
                var d = Fresh(); var (sp, _, so) = Go(d, Choice(true), "menu-stop");
                var mid = (MenuSaveIn(d), OldIn(d), AsdIn(d), AsdNote(d)); var st = OpenMethod(d).PrepState();
                Check(so?.State == "stopped" && (so.Problem ?? "").EndsWith(Next, StringComparison.Ordinal) && mid == (half, Txt(un), "0", "none") && st.AshutMenuState == "interrupted",
                      "the step stops between its two moves with no answer: stopped, the reason says the menu's save may be in the middle of the change and to make it again; the console reads as this program's own interrupted change (" + so?.Problem + "; " + st.AshutMenuState + ")");
                int w0 = Writes(d).Count; var (fp, fr, fo) = Go(d, Choice(true));
                Check(fp != null && fp.AutoShutdown.Flag && fp.AutoShutdown.Menu == "interrupted" && fp.AutoShutdown.Lasting && (fp.AutoShutdown.Text ?? "").Contains(Fin) && fo?.State == "setting-set"
                      && Listed(Writes(d).Skip(w0)) == "ashut keep off flag" && MenuSaveIn(d) == edSave && !Staged(d) && AsdNote(d) == "off\n",
                      "the next review names the unfinished change and finishes it: only the check file of the save as it is, the note with it; nothing left beside it (" + Flat(fr?.Problem ?? fp?.AutoShutdown.Text) + "; " + Listed(Writes(d).Skip(w0)) + ")");
                GoneConsole(d); GoneBackups(sA);

                // the same with keep (a removal or an update that leaves the setting): the unfinished save is still finished, nothing else written
                var e = Fresh(); Go(e, Choice(true), "menu-stop"); w0 = Writes(e).Count;
                var (ep, er, eo) = Go(e, WithAsd(Choice(true), "keep"));
                Check(ep != null && ep.AutoShutdown.Flag && ep.AutoShutdown.Change == "record" && eo?.State == "setting-set" && Listed(Writes(e).Skip(w0)) == "ashut keep keep flag" && MenuSaveIn(e) == edSave && !Staged(e) && AsdNote(e) == "none" && AsdIn(e) == "0",
                      "keep chosen: the setting and the note left exactly as they are, the unfinished save finished (" + Flat(er?.Problem ?? eo?.Problem) + "; " + Listed(Writes(e).Skip(w0)) + ")");
                GoneConsole(e); GoneBackups(sA);

                // finishing it fails: stopped with authority given up and nothing written again, the pair and the kept earlier save as they were; then finished
                var g = Fresh(); Go(g, Choice(true), "menu-stop"); w0 = Writes(g).Count;
                var (gp, _, go) = Go(g, Choice(true), "menu-finish");
                var gmid = (MenuSaveIn(g), OldIn(g)); var (hp, _, ho) = Go(g, Choice(true));
                Check(go?.State == "stopped" && (go.Problem ?? "").EndsWith(Next, StringComparison.Ordinal) && gmid == (half, Txt(un))
                      && ho?.State == "setting-set" && MenuSaveIn(g) == edSave && !Staged(g)
                      && Listed(Writes(g).Skip(w0)) == "ashut keep keep (the menu's save not finished), ashut keep off flag",
                      "finishing the save fails: stopped with nothing written again, the pair and the kept earlier save exactly as they were; a later change finishes it (" + go?.Problem + "; " + Listed(Writes(g).Skip(w0)) + ")");
                GoneConsole(g); GoneBackups(sA);

                // not this program's interrupted change: another earlier save by that name, or none; never finished, never written
                foreach (var (name, setOld) in new (string, Action<string>)[] {
                    ("another save kept by that name", x => File.WriteAllBytes(MenuJsonIn(x) + ".ccs-old", Encoding.UTF8.GetBytes(Txt(un).Replace("NAAAE", "NAAAZ")))),
                    ("no earlier save kept", x => File.Delete(MenuJsonIn(x) + ".ccs-old")) })
                {
                    var h = Fresh(); Go(h, Choice(true), "menu-stop"); setOld(h); var before = (MenuSaveIn(h), OldIn(h), File.Exists(MenuJsonIn(h) + ".hash.ccs-new")); w0 = Writes(h).Count;
                    var (np, nr, no) = Go(h, Choice(true));
                    Check(np != null && !np.AutoShutdown.Flag && np.AutoShutdown.Menu == "unverified" && !np.AutoShutdown.Lasting && no?.State == "setting-set" && Listed(Writes(h).Skip(w0)) == "ashut keep off"
                          && (MenuSaveIn(h), OldIn(h), File.Exists(MenuJsonIn(h) + ".hash.ccs-new")) == before && before.Item3,
                          name + ": not recognized as this program's interrupted change; the menu's save, that file and the new check file beside it left exactly as they are (the review says Off may not last); only the note written (" + Flat(nr?.Problem ?? no?.Problem) + "; " + np?.AutoShutdown.Menu + "; " + Listed(Writes(h).Skip(w0)) + ")");
                    GoneConsole(h); GoneBackups(sA);
                }

                // bound to the console and to the review: another console connected, or the save changed after the review: refused, nothing written
                var m = Fresh(); Go(m, Choice(true), "menu-stop"); var mm = Fresh(HwidB); Go(mm, Choice(true), "menu-stop");
                var mc = OpenMethod(m); var (mp, _) = MethodEngine.Prepare(mc, actx, Choice(true)); int wm = Writes(m).Count, wn = Writes(mm).Count;
                var t1 = mp == null ? null : MethodEngine.Execute(OpenMethod(mm), mp, mp.Digest, mp.Nonce, actx);
                File.WriteAllBytes(MenuJsonIn(m), Encoding.UTF8.GetBytes(Txt(ed.json).Replace("NAAAE", "NAAAF")));
                var t2 = mp == null ? null : MethodEngine.Execute(mc, mp, mp.Digest, mp.Nonce, actx); Gone(mp?.ProtectivePath);
                Check(mp != null && mp.AutoShutdown.Menu == "interrupted" && t1?.State == "refused" && t2?.State == "refused" && (t2.Problem ?? "").Contains("Auto-Shutdown setting changed since the review")
                      && Writes(m).Count == wm && Writes(mm).Count == wn && MenuSaveIn(mm) == half && OldIn(m) == Txt(un),
                      "an interrupted change's review confirmed with another console connected, or after the save changed (the menu wrote it): refused, nothing written on either (" + t1?.Problem + "; " + t2?.Problem + ")");
                GoneConsole(m); GoneConsole(mm); GoneBackups(sA);
            });

            Part("a request whose answer does not come and that still runs on the console: nothing is read, reviewed or written until it has ended there", () =>
            {
                var un = MenuSample(true); var ed = MenuSave.Edit(un).Value; string Txt(byte[] b) => Encoding.UTF8.GetString(b);
                string unSave = Txt(un) + " " + MenuSave.Crc(un), edSave = Txt(ed.json) + " " + ed.check, half = Txt(ed.json) + " " + MenuSave.Crc(un);
                bool Staged(string c) => File.Exists(MenuJsonIn(c) + ".ccs-old") || File.Exists(MenuJsonIn(c) + ".hash.ccs-new") || File.Exists(MenuJsonIn(c) + ".ccs-new");
                string Fresh() { var e = SmallConsole("modified", true); SetInstalled(e, Methods.Mod); SimulatedConsole.NormalStart(e); SetAsd(e, null); SetMenuSave(e, un); return e; }
                void Hold(string c, string at) { var f = Path.Combine(c, "faults.json"); if (at == null) File.Delete(f); else File.WriteAllText(f, "{\"asd_hold\": \"" + at + "\"}"); }
                string Next = global::CcsBackup.L10n.Msg.T("workbench.method_engine.auto_shutdown_menu_save_next"), Out = global::CcsBackup.L10n.Msg.T("workbench.method_engine.request_outstanding");
                (string, string, string) Now(string c) => (MenuSaveIn(c), AsdIn(c), AsdNote(c));
                int wait = RecoveryConsole.RequestWaitMs; RecoveryConsole.RequestWaitMs = 0;
                try
                {
                    foreach (var at in new[] { "first", "second", "after" })
                        foreach (var end in new[] { "let go", "ended" })
                        {
                            var c = Fresh(); var cn = OpenMethod(c);
                            // two reviews of the same change, both confirmed later: the first one's Auto-Shutdown request is held, its answer never comes
                            var (p1, _) = MethodEngine.Prepare(cn, actx, Choice(true)); var (p2, _) = MethodEngine.Prepare(cn, actx, Choice(true));
                            Hold(c, at); var o1 = p1 == null ? null : MethodEngine.Execute(cn, p1, p1.Digest, p1.Nonce, actx); Hold(c, null);
                            var held = Now(c); int w0 = Writes(c).Count; var want = at == "first" ? (unSave, "0", "none") : at == "second" ? (half, "0", "none") : (edSave, "0", "none");
                            Check(p1 != null && p1.AutoShutdown.Flag && o1?.State == "stopped" && (o1.Problem ?? "").EndsWith(Next, StringComparison.Ordinal) && SimulatedConsole.RequestHeld(c) && held == want,
                                  at + ": the request is held there and its answer does not come: stopped, nothing retried (" + Flat(o1?.Problem) + "; " + held + ")");
                            // while it still runs: the state is not read, the other review's confirmation writes nothing, no new review is made, and
                            // an Auto-Shutdown request does nothing whatever review it names
                            var st = cn.PrepState();
                            var o2 = p2 == null ? null : MethodEngine.Execute(cn, p2, p2.Digest, p2.Nonce, actx);
                            var (p3, r3) = MethodEngine.Prepare(OpenMethod(c), actx, Choice(true));
                            var raw = new MemoryStream(); int rc = new SimulatedConsole(c).Execute("/ccs/bin/ccsprep ashut " + string.Join(" ", p1.AutoShutdown.StepArgs) + " 00000000000000aa", new MemoryStream(p1.AutoShutdown.StepInput ?? new byte[0]), raw, new MemoryStream(), 1000);
                            Check(!st.Ok && st.Outstanding && st.Problem == Out && st.Ashut == null && st.AshutMenu == null && o2?.State == "refused" && (o2.Problem ?? "").Contains(Out) && p3 == null && (r3?.Problem ?? "").Contains(Out)
                                  && rc == 17 && Encoding.UTF8.GetString(raw.ToArray()).Trim() == "result ashut refused request-outstanding" && Writes(c).Count == w0 && Now(c) == held && SimulatedConsole.RequestHeld(c),
                                  at + ": while that request still runs the console reads nothing for a review, the second confirmed review writes nothing, no new review is made and another Auto-Shutdown request does nothing; everything as it was held (" + Flat(st.Problem) + "; " + Flat(o2?.Problem) + "; " + Flat(r3?.Problem) + "; " + Encoding.UTF8.GetString(raw.ToArray()).Trim() + ")");
                            // it goes on and ends (what it still had to write is written then), or it is ended where it was held
                            var where = SimulatedConsole.ReleaseHeld(c, end == "ended"); var after = Now(c); var late = Listed(Writes(c).Skip(w0));
                            var st2 = OpenMethod(c).PrepState();
                            if (end == "let go")
                            {
                                var (p4, r4) = MethodEngine.Prepare(OpenMethod(c), actx, Choice(true));
                                Check(where == at && after == (edSave, "0", "off\n") && !Staged(c) && late == "ashut 0 off" + (at == "after" ? "" : " flag") + " (a held request, let go)" && st2.Ok && !st2.Outstanding && st2.AshutMenuState == "set"
                                      && p4 == null && r4?.State == "refused" && Writes(c).Count == w0 + 1,
                                      at + ", let go: it writes what it still had to write and ends; only then the console reads again, whole, and the same change has nothing left to do (" + after + "; " + late + "; " + st2.AshutMenuState + "; " + Flat(r4?.Problem) + ")");
                            }
                            else
                            {
                                var cn5 = OpenMethod(c); var (p5, r5) = MethodEngine.Prepare(cn5, actx, Choice(true));
                                var o5 = p5 == null ? null : MethodEngine.Execute(cn5, p5, p5.Digest, p5.Nonce, actx); Gone(p5?.ProtectivePath);
                                var menu = at == "second" ? "interrupted" : at == "first" ? "unset" : "set"; var wrote = at == "after" ? "ashut keep off" : at == "second" ? "ashut keep off flag" : "ashut keep off flag";
                                Check(where == at && after == held && late == "" && st2.Ok && st2.AshutMenuState == menu && p5 != null && p5.AutoShutdown.Menu == menu && o5?.State == "setting-set"
                                      && Listed(Writes(c).Skip(w0)) == wrote && Now(c) == (edSave, "0", "off\n") && !Staged(c),
                                      at + ", ended there: it writes nothing more; the console reads again exactly as it was left (the menu's save " + menu + "), and the same change, reviewed again, finishes from there (" + after + "; written meanwhile: " + (late == "" ? "nothing" : late) + "; " + st2.AshutMenuState + "; " + p5?.AutoShutdown.Menu + "; " + Flat(r5?.Problem ?? o5?.Problem) + "; " + Listed(Writes(c).Skip(w0)) + "; " + Now(c) + ")");
                            }
                            Gone(p1?.ProtectivePath, p2?.ProtectivePath); GoneConsole(c); GoneBackups(sA);
                        }

                    // a review waits for a request that is ending: the console answers as soon as it has ended, and the review reads what it left
                    var w = Fresh(); var cw = OpenMethod(w); var (pw, _) = MethodEngine.Prepare(cw, actx, Choice(true));
                    Hold(w, "second"); var ow = pw == null ? null : MethodEngine.Execute(cw, pw, pw.Digest, pw.Nonce, actx); Hold(w, null); Gone(pw?.ProtectivePath);
                    RecoveryConsole.RequestWaitMs = 20000; var t = new System.Threading.Thread(() => { System.Threading.Thread.Sleep(1500); SimulatedConsole.ReleaseHeld(w, false); }); t.Start();
                    var sw = OpenMethod(w).PrepState(); t.Join(); RecoveryConsole.RequestWaitMs = 0;
                    Check(ow?.State == "stopped" && sw.Ok && !sw.Outstanding && sw.AshutMenuState == "set" && Now(w) == (edSave, "0", "off\n"),
                          "a review asked while the request is still ending waits for the console to say it has ended, then reads what it left (" + Flat(sw.Problem) + "; " + sw.AshutMenuState + ")");
                    GoneConsole(w); GoneBackups(sA);

                    // a request of an earlier review does nothing, whenever it arrives: the review in force is the last one the console took
                    var v = Fresh(); var cv = OpenMethod(v); var (pv, _) = MethodEngine.Prepare(cv, actx, Choice(true)); int wv0 = Writes(v).Count; var before = Now(v);
                    string Raw(string word) { var o = new MemoryStream(); new SimulatedConsole(v).Execute("/ccs/bin/ccsprep ashut " + string.Join(" ", pv.AutoShutdown.StepArgs) + (word == null ? "" : " " + word), new MemoryStream(pv.AutoShutdown.StepInput ?? new byte[0]), o, new MemoryStream(), 1000); return Encoding.UTF8.GetString(o.ToArray()).Trim(); }
                    string a1 = Raw("00000000000000aa"), a2 = Raw(null), a3 = Raw("00000000000000AA");
                    var ov = pv == null ? null : MethodEngine.Execute(cv, pv, pv.Digest, pv.Nonce, actx); Gone(pv?.ProtectivePath);
                    Check(a1 == "result ashut refused request-superseded" && a2 == "result ashut refused request" && a3 == "result ashut refused request" && ov?.State == "setting-set" && Now(v) == (edSave, "0", "off\n")
                          && Listed(Writes(v).Skip(wv0)) == "ashut 0 off flag",
                          "an Auto-Shutdown request naming another review's word, or none, does nothing and changes nothing; the reviewed change itself then goes through once (" + a1 + "; " + a2 + "; " + a3 + "; " + Flat(ov?.Problem) + "; " + Listed(Writes(v).Skip(wv0)) + ")");
                    Check(before == (unSave, "absent", "none"), "control: that console was untouched before its own reviewed change (" + before + ")");
                    GoneConsole(v); GoneBackups(sA);
                }
                finally { RecoveryConsole.RequestWaitMs = wait; }
            });

            Part("Prepare Console on the original software: Off proposed before the kernel", () =>
            {
                var s = SettingsIn(NewDir("auto-shutdown-prepare"), false);
                var c = Console_("stock"); SetAsd(c, null); Backup(c, s);
                var (p, r, con, ctx, adm) = PrepPlanWith(c, s, null);
                Check(p != null && p.State == "original" && p.Steps.SequenceEqual(new[] { "files", "uboot", "slot68", "ashut", "kernel" }) && p.AutoShutdown.Want == "off" && p.AutoShutdown.Change == "value"
                      && p.Notes.Any(n => n.Contains("Turns Auto-Shutdown off")),
                      "Prepare Console on a console with the original software: the review proposes Auto-Shutdown Off and sets it before the kernel (" + Listed(p?.Steps) + "; " + Flat(r?.Problem) + ")");
                if (p == null) { GoneConsole(c); return; }
                AdmissionResult use = null;
                var o = Preparation.Execute(con, p, p.Digest, p.Nonce, ctx, () => use = UsePrep(s, adm, con, p));
                var rec = o.RecordFile == null ? null : Record.Load(o.RecordFile);
                Check(o.State == "prepared" && Writes(c).SequenceEqual(new[] { "prep files", "prep uboot", "prep slot68", "ashut 0 off", "prep kernel" }) && AsdIn(c) == "0" && AsdNote(c) == "off\n"
                      && rec?.O("after")?.O("auto_shutdown")?.S("want") == "off",
                      "prepared: Auto-Shutdown written once (Off) and read back before the kernel; the record keeps it (" + o.Problem + "; " + Listed(Writes(c)) + ")");
                GoneConsole(c); GoneBackups(s);
            });

            Part("Prepare Console: the menu's save left between its two moves stops it before the kernel, and the stop says to make the change again", () =>
            {
                var un = MenuSample(true); var ed = MenuSave.Edit(un).Value; string half = Encoding.UTF8.GetString(ed.json) + " " + MenuSave.Crc(un);
                var next = global::CcsBackup.L10n.Msg.T("workbench.method_engine.auto_shutdown_menu_save_next");
                foreach (var at in new[] { "menu-open", "menu-stop" })
                {
                    var s = SettingsIn(NewDir("auto-shutdown-prepare-" + at), false);
                    var c = Console_("stock"); SetAsd(c, null); SetMenuSave(c, un); Backup(c, s);
                    var (p, r, con, ctx, adm) = PrepPlanWith(c, s, null);
                    if (p == null) { Check(false, at + ": no preparation plan (" + Flat(r?.Problem) + ")"); GoneConsole(c); GoneBackups(s); continue; }
                    File.WriteAllText(Path.Combine(c, "faults.json"), "{\"asd_fail_at\": \"" + at + "\"}");
                    var o = Preparation.Execute(con, p, p.Digest, p.Nonce, ctx, () => UsePrep(s, adm, con, p)); File.Delete(Path.Combine(c, "faults.json"));
                    Check(p.AutoShutdown.Flag && o.State == "stopped" && (o.Problem ?? "").EndsWith(next, StringComparison.Ordinal) && MenuSaveIn(c) == half
                          && Listed(Writes(c)) == "prep files, prep uboot, prep slot68, ashut 0 keep (the menu's save left beside its earlier check file)",
                          "Prepare Console, " + (at == "menu-open" ? "the console says the menu's save was left between its two moves" : "the step stops between its two moves with no answer") + ": stopped before the kernel with nothing written again, and the stop says to make the same change again (" + o.Problem + "; " + Listed(Writes(c)) + ")");
                    GoneConsole(c); GoneBackups(s);
                }
            });
        }
    }
}
