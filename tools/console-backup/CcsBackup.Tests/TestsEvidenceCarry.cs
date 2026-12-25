// Classic Cart Studio console backup engine tests. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
//
// Install on Console's first backup: checked completely once, by the worker that makes it, and that check carried to the preparation's
// worker (the "evidence-carry" group), with synthetic data only:
//   the check as text     Evidence.CheckText and CheckOf give back every field of the check Verifier.VerifyFile makes of the file;
//   the backup            CaptureEngine keeps the new file open for reading only from before its check (EngineContext.KeepVerified),
//                         and Evidence.CarryRecord names that file with its identity and the check;
//   the preparation       Evidence.Hold.Seed takes the check only for that same file, unchanged; a changed, replaced or other file, or
//                         a record that is not exactly one, leaves the file to be read completely, as before;
//   the worker itself     a backup request with "carry" through the worker's own lines, the file kept open by this test as Classic
//                         Cart Studio keeps it, then the preparation's request with that record (and without, and with a wrong one).
// The consoles are SimulatedConsole folders of the "modified-noorig" kind (a synthetic kernel). The worker's console for the carried
// backup is one flagged real behind a shell that keeps the one-time token, as the backup program's memory does (see evidence-phases).
using CcsBackup.Archive;
using CcsBackup.Device;
using CcsBackup.Engine;
using CcsBackup.Library;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using static CcsBackup.Tests.Program;

namespace CcsBackup.Tests
{
    static partial class Tests
    {
        /// <summary>a value as comparable text: dictionaries by sorted key, lists in order, numbers by value, a console model by its id</summary>
        static string CarryCanon(object v)
        {
            switch (v)
            {
                case null: return "null";
                case string t: return "\"" + t + "\"";
                case bool b: return b ? "true" : "false";
                case ConsoleModel m: return "model:" + m.Id;
                case IDictionary d: return "{" + string.Join(",", d.Keys.Cast<object>().Select(k => Convert.ToString(k, CultureInfo.InvariantCulture)).OrderBy(k => k, StringComparer.Ordinal).Select(k => k + "=" + CarryCanon(d[k]))) + "}";
                case IEnumerable e: return "[" + string.Join(",", e.Cast<object>().Select(CarryCanon)) + "]";
            }
            var t2 = v.GetType();
            if (t2.IsPrimitive || v is decimal) return Convert.ToDecimal(v, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture);
            if (t2.FullName != null && t2.FullName.StartsWith("System.ValueTuple", StringComparison.Ordinal))
                return "(" + string.Join(",", t2.GetFields().Select(f => CarryCanon(f.GetValue(v)))) + ")";
            return v.ToString();
        }

        /// <summary>the public fields and properties of two checks that differ (names), and how many were compared</summary>
        static List<string> CarryDiffer(Verification a, Verification b, out int compared)
        {
            var differ = new List<string>(); compared = 0;
            foreach (var m in typeof(Verification).GetMembers(BindingFlags.Public | BindingFlags.Instance))
            {
                object x, y;
                if (m is FieldInfo f) { x = f.GetValue(a); y = f.GetValue(b); }
                else if (m is PropertyInfo p && p.GetIndexParameters().Length == 0) { x = p.GetValue(a); y = p.GetValue(b); }
                else continue;
                compared++;
                if (CarryCanon(x) != CarryCanon(y)) differ.Add(m.Name);
            }
            return differ;
        }

        static bool CarryCannotWrite(string file)
        {
            try { using (new FileStream(file, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete)) { } return false; }
            catch (IOException) { return true; } catch (UnauthorizedAccessException) { return true; }
        }

        static Dictionary<string, object> CarryWith(Dictionary<string, object> rec, string key, object value) { var r = new Dictionary<string, object>(rec); r[key] = value; return r; }

        /// <summary>a new hold (the preparation's worker) seeded with the records, then asked for the file's check: what it took and read</summary>
        static (int seeded, int passes, int reused, bool held, bool ok) CarrySeed(string file, params Dictionary<string, object>[] records)
        {
            using (var h = new Evidence.Hold())
            {
                int n = h.Seed(records); bool held = h.Holds(file);
                var v = h.Verify(file);
                return (n, h.Passes, h.Reused, held, v != null && v.Ok);
            }
        }

        public static void EvidenceCarry()
        {
            const string G = "evidence-carry ";
            var s = SettingsIn(NewDir("evidence-carry"), true);
            var c = Console_("modified-noorig", HwidA, Path.Combine(Fx, "data-modern.img"), SmallDataLayout);

            // ================= 1. the backup: its file kept open for reading only from before its check, and handed over once
            FileStream kept = null; string keptPath = null; Verification keptCheck = null; int calls = 0;
            var b = Backup(c, s, ctx => ctx.KeepVerified = (f, p, v) => { calls++; kept = f; keptPath = p; keptCheck = v; });
            Check(b.Ok && calls == 1 && kept != null && keptPath == b.PrimaryPath && keptCheck != null && keptCheck.Ok && keptCheck.ArchiveSha256 == b.Verification.ArchiveSha256 && keptCheck.Bytes == new FileInfo(b.PrimaryPath).Length,
                G + "a backup with a place for its check: the new file, under its final name, is handed over once with the check made of it (" + b.State + " " + b.Problem + ")");
            if (!b.Ok || kept == null) { kept?.Dispose(); return; }
            Check(CarryCannotWrite(b.PrimaryPath), G + "while it is kept open the backup file cannot be opened for writing");
            var plain = Backup(c, s);
            Check(plain.Ok && !CarryCannotWrite(plain.PrimaryPath), G + "a backup without a place for its check keeps nothing open after it (" + plain.State + ")");

            // ================= 2. the check as text: every field back, as the file's own complete check gives them
            var fresh = Verifier.VerifyFile(b.PrimaryPath);
            var text = Evidence.CheckText(keptCheck); var back = Evidence.CheckOf(text);
            var d1 = CarryDiffer(fresh, keptCheck, out int n1); var d2 = back == null ? new List<string> { "unreadable" } : CarryDiffer(fresh, back, out n1);
            Check(fresh.Ok && d1.Count == 0, G + "the check handed over equals the file's own complete check made again, in all " + n1 + " public fields (" + string.Join(", ", d1) + ")");
            Check(text != null && text.Length < Evidence.MaxCheckText && back != null && d2.Count == 0 && fresh.Members.Count > 0,
                G + "the check as text gives back every field (" + n1 + " compared; " + (text?.Length.ToString(CultureInfo.InvariantCulture) ?? "no") + " characters, " + fresh.Members.Count + " members; " + string.Join(", ", d2) + ")");
            var failed = Evidence.CheckOf(text); failed.Fail("synthetic problem");
            Check(Evidence.CheckText(failed) == null && Evidence.CarryRecord(kept, b.PrimaryPath, failed) == null, G + "a check that did not pass is never written as text or carried");
            string Bent(Func<Dictionary<string, object>, object> change) { var o = Json.Parse(text); change(o); return Json.Write(o); }
            var bad = new (string what, string t)[]
            {
                ("cut in half", text.Substring(0, text.Length / 2)),
                ("another schema", Bent(o => o["schema"] = "ccs-check/0")),
                ("no manifest", Bent(o => o.Remove("manifest"))),
                ("a checksum that is not one", Bent(o => o["sha256"] = "x" + ((string)o["sha256"]).Substring(1))),
                ("no size", Bent(o => o["bytes"] = 0)),
                ("an unknown console model", Bent(o => o["model"] = "a-console-that-does-not-exist")),
                ("a member that is not one", Bent(o => o["members"] = new List<object> { new List<object> { "only-a-name" } })),
                ("longer than a record may carry", text + new string(' ', Evidence.MaxCheckText)),
                ("empty", ""),
            };
            var readBack = bad.Where(x => Evidence.CheckOf(x.t) != null).Select(x => x.what).ToList();
            Check(readBack.Count == 0, G + "text that is not exactly a check is not read as one: " + string.Join(", ", bad.Select(x => x.what)) + " (" + string.Join(", ", readBack) + ")");

            // ================= 3. the record, as it goes through Classic Cart Studio (JSON both ways)
            var rec0 = Evidence.CarryRecord(kept, b.PrimaryPath, keptCheck);
            var rec = rec0 == null ? null : Json.Parse(Json.Write(rec0));
            Check(rec != null && rec.S("path") == Path.GetFullPath(b.PrimaryPath) && rec.L("size") == keptCheck.Bytes && rec.S("check") == text && Evidence.FileId.Parse(rec.S("id"), rec.L("size"), rec.L("written")) != null,
                G + "the record names the file, its volume and file number, its size and last write, and the check");
            if (rec == null) { kept.Dispose(); return; }

            // ================= 4. the preparation's hold: the check stands for that same file, unchanged; nothing is read
            AdmissionResult a; int ap, ar, ac;
            using (var h = new Evidence.Hold())
            {
                int taken = h.Seed(new[] { rec });
                var v = h.Verify(b.PrimaryPath);
                Check(taken == 1 && h.Carried == 1 && h.Passes == 0 && h.Reused == 1 && v != null && v.Ok && CarryDiffer(fresh, v, out _).Count == 0,
                    G + "a new hold seeded with the record: the file is kept open again and its check answers without a reading (" + h.Passes + " read, " + h.Reused + " reused)");
                a = Admission.Admit(s, HwidA, "install", "ec-1", null, true, null, false, h);
                ap = h.Passes; ar = h.Reused; ac = h.Carried;
            }
            AdmissionResult a0; int p0;
            using (var h0 = new Evidence.Hold()) { a0 = Admission.Admit(s, HwidA, "install", "ec-0", null, true, null, false, h0); p0 = h0.Passes; }
            Check(a.Ok == a0.Ok && a.Code == a0.Code && a.CurrentPath == a0.CurrentPath && a.DataOnly == a0.DataOnly && p0 == 2 && ap == 1 && ac == 1,
                G + "the admission over the console's two backups under that hold reads only the backup that was not carried, and decides as one that reads both (" + ap + " read with the record, " + p0 + " without; " + a.Code + ")");

            // a record that does not match: the file is held, and read completely when it is asked for
            var wrongId = rec.S("id"); wrongId = wrongId.Substring(0, wrongId.Length - 1) + (wrongId[wrongId.Length - 1] == '0' ? "1" : "0");
            var mismatches = new (string what, Dictionary<string, object> r)[]
            {
                ("another file number", CarryWith(rec, "id", wrongId)),
                ("another last write", CarryWith(rec, "written", rec.L("written") + 1)),
                ("another size", CarryWith(rec, "size", rec.L("size") + 1)),
                ("a check of another size", CarryWith(rec, "check", Bent(o => o["bytes"] = rec.L("size") + 1))),
                ("a check cut short", CarryWith(rec, "check", text.Substring(0, 100))),
                ("no check", CarryWith(rec, "check", null)),
                ("no identity", CarryWith(rec, "id", null)),
                ("another path", CarryWith(rec, "path", plain.PrimaryPath)),
            };
            var took = new List<string>();
            foreach (var (what, r) in mismatches)
            {
                var (seeded, passes, reused, held, ok) = CarrySeed(b.PrimaryPath, r);
                if (seeded != 0 || passes != 1 || reused != 0 || !ok || (what != "another path" && !held)) took.Add(what + " " + seeded + "/" + passes + "/" + reused + "/" + held);
            }
            Check(took.Count == 0, G + "a record that does not match the file is not taken; the file is read completely, once: " + string.Join(", ", mismatches.Select(x => x.what)) + " (" + string.Join("; ", took) + ")");
            var plainCheck = Evidence.CarryRecord(kept, plain.PrimaryPath, keptCheck);
            Check(plainCheck == null, G + "a record is not made for a path that names another file than the one kept open");

            // ================= 5. Classic Cart Studio takes over the file before the backup's worker lets it go; then the file let go
            var written = File.GetLastWriteTimeUtc(b.PrimaryPath);
            using (var studio = new FileStream(b.PrimaryPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                kept.Dispose(); kept = null;   // the backup's worker has ended
                bool renamed = false, deleted = false;
                try { File.Move(b.PrimaryPath, b.PrimaryPath + ".aside"); renamed = true; } catch (IOException) { } catch (UnauthorizedAccessException) { }
                try { File.Delete(b.PrimaryPath); deleted = !File.Exists(b.PrimaryPath); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                Check(CarryCannotWrite(b.PrimaryPath) && !renamed && !deleted && Evidence.FileId.Of(studio)?.Text == rec.S("id"),
                    G + "kept open by Classic Cart Studio alone (shared only for reading), the file cannot be written, renamed or deleted, so the record keeps naming it unchanged");
                var (ss, sp, _, _, sok) = CarrySeed(b.PrimaryPath, rec);
                Check(ss == 1 && sp == 0 && sok, G + "the preparation's hold opens it beside Classic Cart Studio's and takes the check (" + sp + " read)");
            }
            File.Move(b.PrimaryPath, b.PrimaryPath + ".aside"); File.Copy(b.PrimaryPath + ".aside", b.PrimaryPath); File.SetLastWriteTimeUtc(b.PrimaryPath, written);
            var (rs, rp, _, _, rok) = CarrySeed(b.PrimaryPath, rec);
            Check(rs == 0 && rp == 1 && rok, G + "the file let go, then replaced by a byte-for-byte copy with the same last write: another file number, so the check is made again completely (" + rp + " read)");
            File.Delete(b.PrimaryPath); File.Move(b.PrimaryPath + ".aside", b.PrimaryPath);

            // ================= 6. the worker itself: a backup with "carry", then the preparation with its record
            WorkerCarry(G);
            GoneConsole(c); GoneBackups(s);
        }

        static void WorkerCarry(string G)
        {
            var s = SettingsIn(NewDir("evidence-carry-worker"), true);
            var c = Console_("modified-noorig", HwidB, Path.Combine(Fx, "data-modern.img"), SmallDataLayout);
            var memory = new CarryMemory(); var keepOpen = WorkerHost.SimulatedOpen; var keepSink = WorkerHost.DiagnosticSink; var diag = new List<string>();
            FileStream studio = null;
            try
            {
                WorkerHost.SimulatedOpen = (f, k) =>
                {
                    SimulatedConsole.Boot(f, RecoveryImages.IdOf(k).id, RecoveryImages.ProfileOf(k));
                    return new RecoveryConsole(new CarryShell(new SimulatedConsole(f), memory, k == ImageKind.Prepare), RecoveryImages.ProfileOf(k), false);
                };
                WorkerHost.DiagnosticSink = l => { lock (diag) diag.Add(l); };
                Dictionary<string, object> rec = null; Dictionary<string, object> res = null; bool lockedBeforeQuit = false;
                var evs = WorkerUntilFinished(new JObj { { "cmd", "backup" }, { "console", "simulated" }, { "folder", c }, { "carry", true } }, s, ev =>
                {
                    if (ev.S("event") != "result") return null;
                    res = ev; rec = ev.A("verified")?.OfType<Dictionary<string, object>>().FirstOrDefault();
                    if (rec != null)
                    {   // as Classic Cart Studio does on this event: the file opened for reading, shared only for reading, before anything ends the worker
                        studio = new FileStream(rec.S("path"), FileMode.Open, FileAccess.Read, FileShare.Read);
                        var id = Evidence.FileId.Of(studio);
                        lockedBeforeQuit = id != null && id.Text == rec.S("id") && id.Size == rec.L("size") && id.Written == rec.L("written");
                    }
                    return new[] { new JObj { { "cmd", "quit" } } };
                });
                string Diag(string start) { lock (diag) return diag.Select(l => l.Substring(l.IndexOf(' ') + 1)).LastOrDefault(l => l.StartsWith(start, StringComparison.Ordinal)); }
                Check(res != null && (res.S("state") == "complete" || res.S("state") == "complete-one-copy") && res.B("carried") && rec != null && rec.S("path") == Path.GetFullPath(res.S("primary")) && lockedBeforeQuit
                      && Diag("checks backup") == "checks backup kept=1",
                    G + "the worker's backup with carry: its result names the new file with its check, and the file opened by Classic Cart Studio on that result is the same file (" + res?.S("state") + "; " + Diag("checks backup") + ")");
                if (rec == null || studio == null) return;
                Check(CarryCannotWrite(rec.S("path")), G + "after the backup's worker ended, the file stays kept open for reading only by Classic Cart Studio alone");
                Check(Evidence.FileId.Of(studio)?.Text == rec.S("id"), G + "the handle kept open still names the file the record names");

                List<Dictionary<string, object>> Prepare(object verified)
                {
                    lock (diag) diag.Clear();
                    var req = new JObj { { "cmd", "prepare-plan" }, { "console", "simulated" }, { "folder", c } };
                    if (verified != null) req["verified"] = verified;
                    return WorkerUntilFinished(req, s, ev => ev.S("event") == "result" ? new[] { new JObj { { "cmd", "quit" } } } : null);
                }
                var withRecord = new JObj { { "cmd", "prepare-plan" }, { "console", "simulated" }, { "folder", c }, { "verified", new List<object> { rec } } };
                int line = WorkerHost.RequestLine(withRecord).Length;
                Check(line < 100000, G + "the preparation's request with the record stays within what the worker reads as one line (" + line + " characters)");
                var e1 = Prepare(new List<object> { rec });
                var r1 = e1.FirstOrDefault(e => e.S("event") == "result"); var d1 = Diag("checks prepare");
                var said = e1.Where(e => e.S("event") == "progress" && e.S("phase") == "validate").Select(e => e.S("text")).FirstOrDefault();
                Check(r1 != null && r1.S("code") == "backup-required" && d1 == "checks prepare passes=0 reused=1 carried=1" && said == Txt("workbench.preparation.backups_still_held"),
                    G + "the preparation's worker with the record: the first backup is not read again (" + d1 + "), it says that the backup's check still stands, and decides as before (" + r1?.S("code") + ")");
                var e0 = Prepare(null); var d0 = Diag("checks prepare");
                Check(e0.Any(e => e.S("event") == "result" && e.S("code") == "backup-required") && d0 == "checks prepare passes=1 reused=0 carried=0",
                    G + "without the record the preparation reads the backup completely once (" + d0 + ")");
                var e2 = Prepare(new List<object> { CarryWith(rec, "written", rec.L("written") + 1) }); var d2 = Diag("checks prepare");
                Check(e2.Any(e => e.S("event") == "result" && e.S("code") == "backup-required") && d2 == "checks prepare passes=1 reused=0 carried=0",
                    G + "with a record that does not match the file, it reads the backup completely once (" + d2 + ")");
                var e3 = Prepare(new List<object> { "not a record", 7, new Dictionary<string, object> { { "path", 3 } } }); var d3 = Diag("checks prepare");
                Check(e3.Any(e => e.S("event") == "result" && e.S("code") == "backup-required") && d3 == "checks prepare passes=1 reused=0 carried=0",
                    G + "with entries that are not records at all, it reads the backup completely once (" + d3 + ")");
                studio.Dispose(); studio = null;
                Check(!CarryCannotWrite(rec.S("path")), G + "once Classic Cart Studio lets the file go, nothing keeps it open");
            }
            finally
            {
                studio?.Dispose(); WorkerHost.SimulatedOpen = keepOpen; WorkerHost.DiagnosticSink = keepSink;
                GoneConsole(c); GoneBackups(s);
            }
        }
    }
}
