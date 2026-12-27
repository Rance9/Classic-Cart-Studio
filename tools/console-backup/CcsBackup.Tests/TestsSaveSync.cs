// Classic Cart Studio console backup engine tests: the admission for sending cartridge saves. GPL-3.0-or-later.
//
// A reviewed set of saves (SaveSet) admitted on its own ("save-sync") and beside an installation, driven through the production
// Admission.Admit and Admission.Use with synthetic data only: a SimulatedConsole of the "modified-noorig" kind (a synthetic kernel, no
// file of a real console), its complete backups, and kept copies made here. What is shown: the set is the ticket's subject, so a ticket
// admits exactly that set and nothing else; every file the set can replace is read again from its copy on this computer at the
// admission and at the confirmation; a data-only console still needs its newest backup to stand for the console; and no other
// operation's ticket carries saves.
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
        public static void SaveSyncAdmission()
        {
            const string G = "save-sync ";
            var dir = NewDir("save-sync");
            var s = SettingsIn(dir, true);
            var c = Console_("modified-noorig", HwidA, Path.Combine(Fx, "data-modern.img"), SmallDataLayout);
            var b = Backup(c, s);
            Check(b.Ok && b.Verification != null && b.Verification.RestoreReady && !b.Verification.RecoveryBaseline, G + "a complete backup of a simulated console without its original material (" + b.State + " " + b.Problem + ")");
            if (!b.Ok) return;
            var saved = Admission.CcsDataOf(b.PrimaryPath, out var listWhy);
            LiveTree Live() { var l = new LiveTree(); if (saved != null) foreach (var kv in saved) l.Entries[kv.Key] = kv.Value; return l; }

            // two games: one whose save on the console is replaced (its copy kept here), one that has none there yet
            var kept = Path.Combine(dir, "kept"); Directory.CreateDirectory(kept);
            byte[] Bytes(string t, int n) { var x = new byte[n]; var seed = Encoding.ASCII.GetBytes(t); for (int i = 0; i < n; i++) x[i] = (byte)(seed[i % seed.Length] ^ (i * 7)); return x; }
            var old1 = Bytes("console save, game one", 8192); var new1 = Bytes("this computer's save, game one", 8192); var new2 = Bytes("this computer's save, game two", 32768);
            var keptFile = Path.Combine(kept, "game-one.sav"); File.WriteAllBytes(keptFile, old1);
            string KeyOf(string t) => Sha(Encoding.ASCII.GetBytes(t));
            var k1 = KeyOf("synthetic game one"); var k2 = KeyOf("synthetic game two");
            List<SaveSet.Item> Set() => new List<SaveSet.Item>
            {
                new SaveSet.Item { Key = k1, Expect = Sha(old1), ExpectSize = old1.Length, KeptPath = keptFile, New = Sha(new1), NewSize = new1.Length },
                new SaveSet.Item { Key = k2, Expect = null, New = Sha(new2), NewSize = new2.Length },
            };
            var set = Set(); var digest = SaveSet.Digest(set);
            Dictionary<string, object> Ticket(AdmissionResult a) => Json.Parse(File.ReadAllText(a.TicketFile)) as Dictionary<string, object>;
            void Rewrite(AdmissionResult a, Action<Dictionary<string, object>> change) { var t = Ticket(a); change(t); File.WriteAllText(a.TicketFile, Json.Write(t)); }

            // ---- the set's own form
            var reversed = Set(); reversed.Reverse();
            Check(SaveSet.Digest(reversed) == digest, G + "the set's digest does not depend on the order of its games");
            var other = Set(); other[1].NewSize++;
            Check(SaveSet.Digest(other) != digest, G + "the digest changes with any value of the set (here one new file's size)");
            var round = SaveSet.Parse(Json.Parse(Json.Write(new JObj { { "s", SaveSet.ToJson(set) } })) is Dictionary<string, object> rd ? rd.A("s") : null);
            Check(round != null && SaveSet.Digest(round) == digest && round.Single(x => x.Key == k1).KeptPath == keptFile && round.Single(x => x.Key == k2).KeptPath == null,
                G + "the set read back from its JSON form is the same set");
            List<object> Form(Action<List<Dictionary<string, object>>> change)
            {
                var l = (Json.Parse(Json.Write(new JObj { { "s", SaveSet.ToJson(Set()) } })) as Dictionary<string, object>).A("s").Cast<Dictionary<string, object>>().ToList();
                change(l); return l.Cast<object>().ToList();
            }
            var malformed = new (string what, List<object> form)[]
            {
                ("an empty set", new List<object>()),
                ("a game named twice", Form(l => l[1]["key"] = l[0]["key"])),
                ("a save folder that is not a content SHA-256", Form(l => l[0]["key"] = "GAME")),
                ("a new file of no bytes", Form(l => l[1]["new_size"] = 0)),
                ("a new file over 1 MiB", Form(l => l[1]["new_size"] = (1 << 20) + 1)),
                ("a replaced file without its kept copy", Form(l => l[0]["kept"] = null)),
                ("a kept copy for a game that has no save there", Form(l => l[1]["kept"] = new Dictionary<string, object> { { "path", keptFile }, { "sha256", Sha(old1) }, { "size", old1.Length } })),
                ("a kept copy of other bytes", Form(l => ((Dictionary<string, object>)l[0]["kept"])["sha256"] = Sha(new1))),
                ("a kept copy of another size", Form(l => ((Dictionary<string, object>)l[0]["kept"])["size"] = old1.Length + 1)),
                ("a kept copy named by a relative path", Form(l => ((Dictionary<string, object>)l[0]["kept"])["path"] = "kept\\game-one.sav")),
                ("more games than one set holds", Enumerable.Range(0, SaveSet.Max + 1).Select(i => (object)new Dictionary<string, object> { { "key", KeyOf("g" + i) }, { "expect", null }, { "new", Sha(new2) }, { "new_size", new2.Length } }).ToList()),
            };
            foreach (var m in malformed) Check(SaveSet.Parse(m.form) == null, G + "refused as malformed: " + m.what);

            // ---- what is refused before anything is admitted
            var noSet = Admission.Admit(s, HwidA, "save-sync", digest, null, true);
            Check(!noSet.Ok && noSet.Code == "bad-operation" && noSet.TicketId == null, G + "sending saves without a set: refused (" + noSet.Code + ")");
            foreach (var op in new[] { "repair", "uninstall", "uninstall-data", "recover", "prepare" })
            {
                var wrong = Admission.Admit(s, HwidA, op, "x", null, true, null, false, null, null, Set());
                Check(!wrong.Ok && wrong.Code == "bad-operation" && wrong.TicketId == null, G + "a set of saves beside a " + op + ": refused, no other operation's ticket carries saves (" + wrong.Code + ")");
            }
            var badSubject = Admission.Admit(s, HwidA, "save-sync", "another set", null, true, null, false, null, null, Set());
            Check(!badSubject.Ok && badSubject.Code == "admission-mismatch", G + "a subject that is not the set's digest: refused (" + badSubject.Code + ")");
            File.WriteAllBytes(keptFile, new1);
            var keptChanged = Admission.Admit(s, HwidA, "save-sync", digest, null, true, null, false, null, null, Set());
            File.Delete(keptFile);
            var keptMissing = Admission.Admit(s, HwidA, "save-sync", digest, null, true, null, false, null, null, Set());
            File.WriteAllBytes(keptFile, old1);
            Check(!keptChanged.Ok && keptChanged.Code == "kept-save" && !keptMissing.Ok && keptMissing.Code == "kept-save" && keptChanged.Text != keptMissing.Text,
                G + "the kept copy of a save it replaces changed, then missing: refused each time, each with its own reason (" + keptChanged.Text + " / " + keptMissing.Text + ")");
            var otherConsole = Admission.Admit(s, HwidB, "save-sync", digest, null, true, null, false, null, null, Set());
            Check(!otherConsole.Ok && otherConsole.Code == "backup-required", G + "another console with no backup of its own: refused (" + otherConsole.Code + ")");

            // ---- admitted, as a data-only ticket whose proof is the kept copies
            NoChangeNotes(s);
            var a = Admission.Admit(s, HwidA, "save-sync", digest, null, true, null, false, null, null, Set());
            var t = a.Ok ? Ticket(a) : null;
            Check(a.Ok && a.DataOnly && a.CurrentPath == b.PrimaryPath && t.S("operation") == "save-sync" && t.S("subject") == digest && t.S("current_proof") == "kept-saves"
                  && t.S("saves_digest") == digest && SaveSet.Digest(SaveSet.Parse(t.A("saves"))) == digest && t.S("policy") == "data-only-current",
                G + "admitted with the newest complete backup, the set as its subject and the kept copies as its proof (" + a.Code + ")");
            if (!a.Ok) return;

            // ---- the confirmation reads the kept copies again, on the console that will be written
            File.WriteAllBytes(keptFile, new1);
            var u1 = Admission.Use(s, a.TicketId, "save-sync", digest, HwidA, null, true, null, null);
            File.WriteAllBytes(keptFile, old1);
            Check(!u1.Ok && u1.Code == "kept-save" && !File.Exists(UsedFile(s, a.TicketId)) && !ChangeNoted(s), G + "the kept copy changed after the admission: the confirmation refuses, nothing used up (" + u1.Code + ")");
            var u2 = Admission.Use(s, a.TicketId, "save-sync", digest, HwidB, null, true, null, null);
            Check(!u2.Ok && u2.Code == "wrong-console" && !File.Exists(UsedFile(s, a.TicketId)), G + "the confirmation on another console: refused (" + u2.Code + ")");
            var u3 = Admission.Use(s, a.TicketId, "save-sync", SaveSet.Digest(other), HwidA, null, true, null, null);
            Check(!u3.Ok && u3.Code == "admission-mismatch", G + "the confirmation for a different set: refused (" + u3.Code + ")");
            var u4 = Admission.Use(s, a.TicketId, "install", digest, HwidA, null, true, Live(), null);
            Check(!u4.Ok && u4.Code == "admission-mismatch" && !File.Exists(UsedFile(s, a.TicketId)), G + "the save-sync ticket offered for an installation: refused (" + u4.Code + ")");
            var u = Admission.Use(s, a.TicketId, "save-sync", digest, HwidA, null, true, null, null);
            Check(u.Ok && u.DataOnly && u.Saves != null && u.Saves.Count == 2 && u.Saves[k1].Expect == Sha(old1) && u.Saves[k2].Expect == null && u.Saves[k2].New == Sha(new2)
                  && File.Exists(UsedFile(s, a.TicketId)) && ChangeNoted(s),
                G + "the confirmation unchanged: admitted for exactly the reviewed set, used once, the change recorded (" + u.Code + ")");
            var again = Admission.Use(s, a.TicketId, "save-sync", digest, HwidA, null, true, null, null);
            Check(!again.Ok && again.Code == "admission-used", G + "the same ticket a second time: refused (" + again.Code + ")");

            // ---- a data-only console keeps its rule: after a change, the newest backup must be newer
            var next = Admission.Admit(s, HwidA, "save-sync", digest, null, true, null, false, null, null, Set());
            Check(!next.Ok && next.Code == "current-backup-required", G + "a data-only console after a send: the next admission needs a newer backup, as for every data-only change (" + next.Code + ")");
            var b2 = Backup(c, s);
            var afterBackup = b2.Ok ? Admission.Admit(s, HwidA, "save-sync", digest, null, true, null, false, null, null, Set()) : null;
            Check(afterBackup != null && afterBackup.Ok && afterBackup.CurrentPath == b2.PrimaryPath, G + "with a newer backup the next send is admitted again (" + afterBackup?.Code + ")");

            // ---- a forged or altered ticket
            if (afterBackup != null && afterBackup.Ok)
            {
                Rewrite(afterBackup, d => ((Dictionary<string, object>)d.A("saves")[1])["new_size"] = new2.Length + 1);
                var forged = Admission.Use(s, afterBackup.TicketId, "save-sync", digest, HwidA, null, true, null, null);
                Check(!forged.Ok && forged.Code == "admission-mismatch" && !File.Exists(UsedFile(s, afterBackup.TicketId)), G + "a ticket whose set was altered after it was written: refused (" + forged.Code + ")");
                Rewrite(afterBackup, d => { ((Dictionary<string, object>)d.A("saves")[1])["new_size"] = new2.Length; d["current_proof"] = "console-data-list"; });
                var proof = Admission.Use(s, afterBackup.TicketId, "save-sync", digest, HwidA, null, true, Live(), null);
                Check(!proof.Ok && proof.Code == "current-backup-required", G + "a save-sync ticket naming another proof: refused (" + proof.Code + ")");
                Rewrite(afterBackup, d => { d["current_proof"] = "kept-saves"; d["saves"] = null; });
                var dropped = Admission.Use(s, afterBackup.TicketId, "save-sync", digest, HwidA, null, true, null, null);
                Check(!dropped.Ok && dropped.Code == "admission-mismatch", G + "a save-sync ticket whose set was removed: refused (" + dropped.Code + ")");
            }

            // ---- an installation that also sends the reviewed saves: one ticket, bound to the plan and to the set
            NoChangeNotes(s);
            var installAdm = Admission.Admit(s, HwidA, "install", "plan-1", null, true, null, false, null, null, Set());
            var ti = installAdm.Ok ? Ticket(installAdm) : null;
            Check(installAdm.Ok && ti.S("subject") == "plan-1" && ti.S("saves_digest") == digest && ti.S("current_proof") == "console-data-list", G + "an installation with saves: its plan is the subject, the set's digest beside it (" + installAdm.Code + ")");
            if (installAdm.Ok)
            {
                var ui = Admission.Use(s, installAdm.TicketId, "install", "plan-1", HwidA, null, true, Live(), null);
                Check(ui.Ok && ui.Saves != null && ui.Saves.Count == 2, G + "its confirmation admits the installation and exactly the reviewed saves (" + ui.Code + ")");
            }
            NoChangeNotes(s);
            var ai2 = Admission.Admit(s, HwidA, "update", "plan-2", null, true, null, false, null, null, Set());
            if (ai2.Ok)
            {
                Rewrite(ai2, d => d["saves_digest"] = SaveSet.Digest(other));
                var ux = Admission.Use(s, ai2.TicketId, "update", "plan-2", HwidA, null, true, Live(), null);
                Check(!ux.Ok && ux.Code == "admission-mismatch", G + "an update ticket whose saves no longer match their digest: refused (" + ux.Code + ")");
            }
            else Check(false, G + "an update with saves could be admitted (" + ai2.Code + " " + ai2.Text + ")");
            NoChangeNotes(s);
            var plain = Admission.Admit(s, HwidA, "install", "plan-3", null, true);
            var up = plain.Ok ? Admission.Use(s, plain.TicketId, "install", "plan-3", HwidA, null, true, Live(), null) : null;
            Check(up != null && up.Ok && up.Saves == null, G + "an installation reviewed without saves: admitted with no saves at all, so it sends none (" + up?.Code + ")");
            NoChangeNotes(s);
        }
    }
}
