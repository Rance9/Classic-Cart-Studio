// Classic Cart Studio console transport worker tests. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// The cartridge save operations' real shell text (ConsoleOps.SaveState, ConsoleOps.SaveWrite) run by the console's BusyBox under qemu-arm
// in the fidelity folder (FidelityTests.Sh): a first save made, a save replaced in one rename, every refusal before the rename, the
// staging copy's rules, the gate on what runs on the console, the game player's own locks held by another process, a game player that
// starts while the save is staged, a save folder changed just before the rename, a second name for the earlier file or a folder on the
// way changed while the save is staged, a folder of another owner, and the sync's mark. The
// fidelity folder maps only root, so a folder of another owner is one its ls shows with that owner ($SIM/.owners). The running programs are stand-in
// /proc entries (a name, and for a program on the screen an open stand-in of /dev/fb0); the locks are real (flock on this computer's
// files); chattr -v and lsattr -v are the fidelity folder's stand-ins for the generation number the console's ext4 storage keeps (its
// /tmp keeps none). QEMU is not a console: this shows what the shell does with the text, not the console's storage, timing or transport.
using CcsWorker.Ops;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CcsWorker.Tests
{
    static class SaveFidelityTests
    {
        const string Fence = "0123456789abcdef", Pause = "fedcba9876543210";
        static ConsoleOps Ops() => new ConsoleOps(FidelityTests.Sh(), null);
        static string Raw(string text) => FidelityTests.Sh().Raw(text).Item2.Trim();
        static string Key(string name) => ConsoleOps.Sha(System.Text.Encoding.ASCII.GetBytes("synthetic game " + name));
        static string Dir(string key) => "$SIM/var/lib/ccs/data/saves/" + key;
        static byte[] Bytes(int n, int seed) { var b = new byte[n]; new Random(seed).NextBytes(b); return b; }
        static Dictionary<string, object> Absent() => new Dictionary<string, object> { ["absent"] = true };
        static Dictionary<string, object> Expect(Dictionary<string, object> e) => new Dictionary<string, object>
            { ["sha256"] = e["sha256"], ["size"] = e["size"], ["file_id"] = e["file_id"], ["mode"] = e["mode"], ["uid"] = e["uid"], ["gid"] = e["gid"] };
        static Dictionary<string, object> Write(string key, byte[] data, Dictionary<string, object> expect, string attempt, string owner = null, List<object> clean = null)
        {
            var a = new Dictionary<string, object> { ["key"] = key, ["b64"] = Convert.ToBase64String(data), ["sha256"] = ConsoleOps.Sha(data), ["size"] = data.Length, ["expect"] = expect, ["attempt"] = attempt, ["fence"] = Fence };
            if (owner != null) a["owner"] = owner;
            if (clean != null) a["clean"] = clean;
            return a;
        }
        static Dictionary<string, object> Entry(ConsoleOps o, string key) => (Dictionary<string, object>)((Dictionary<string, object>)o.SaveState(new List<object> { key })["keys"])[key];
        static string FileSha(string key) => Raw("sha256sum < " + Dir(key) + "/cart.sav 2>/dev/null").Split(' ')[0];
        static string Listing(string key) => Raw("ls -A " + Dir(key)).Replace("\r", "").Replace("\n", " ");
        /// <summary>the console's usual menu: its manager and the menu run, nothing else (stand-in /proc entries only)</summary>
        static string Mark(string key) => Raw("set -- $(lsattr -v " + Dir(key) + "/cart.sav 2>/dev/null); echo $1");
        /// <summary>another process holding one of the game's locks the way its game player does (an exclusive flock on the save folder
        /// itself, or on its session.lock) until Release: "held" once it has it. It is started in a session of its own (setsid), because
        /// WSL ends the processes a call started when that call ends, and each command here is its own call</summary>
        static string Hold(string key, string what) => Raw("rm -f $SIM/holder.ready $SIM/holder.pid; /usr/bin/setsid -f /bin/bash -c 'cd " + Dir(key) + " && exec 5< " + (what == "folder" ? "." : "session.lock") +
            " && flock -x -n 5 && echo $$ > $SIM/holder.pid && : > $SIM/holder.ready && exec sleep 300' </dev/null >/dev/null 2>&1; " +
            "i=0; while [ ! -e $SIM/holder.ready ] && [ $i -lt 100 ]; do sleep 0.1; i=$((i+1)); done; [ -e $SIM/holder.ready ] && echo held");
        static void Release() => Raw("kill $(cat $SIM/holder.pid) 2>/dev/null; rm -f $SIM/holder.pid $SIM/holder.ready; sleep 0.2");
        /// <summary>something that happens the moment this attempt's staging file appears in the save folder (the folder or "away" for it:
        /// run by this computer's own shell and tools, not the console's, so it is there before the console's next step; in a session of
        /// its own, as Hold, and it ends by itself)</summary>
        static void OnStaging(string key, string attempt, string action) => Raw("/usr/bin/setsid -f /bin/bash -c 'PATH=/usr/bin:/bin; for i in $(seq 1 6000); do if [ -e " + Dir(key) + "/.ccs-sync-" + attempt + ".tmp ]; then " + action + "; exit 0; fi; sleep 0.005; done' </dev/null >/dev/null 2>&1");
        static void Usual() => Raw("rm -rf $SIM/proc/*; mkdir -p $SIM/proc/100 $SIM/proc/101 $SIM/dev; echo clover-mcp > $SIM/proc/100/comm; echo ReedPlayer-Clover > $SIM/proc/101/comm; : > $SIM/dev/fb0; rm -f $SIM/var/startmcp.flag $SIM/tmp/ccs/menu-paused");

        public static void Register()
        {
            T.Add("save-fidelity", "a first save makes its folder and file; then a save is replaced in one rename; save-state reads both; nothing else is left", () =>
            {
                var o = Ops(); Usual(); Raw("mkdir -p $SIM/var/lib/ccs/data/saves");
                o.RequestBegin(Fence);
                var key = Key("one");
                var st = o.SaveState(new List<object> { key });
                T.Eq("ok", st["chain"] as string, "the saves folder's chain is plain folders");
                T.True((bool)((Dictionary<string, object>)st["screen"])["usual"], "the console shows its usual menu (stand-in)");
                T.Eq("none", Entry(o, key)["dir"] as string, "no save folder yet");
                var d1 = Bytes(8192, 1);
                var w1 = o.SaveWrite(Write(key, d1, Absent(), "0000000a"));
                T.Eq("committed", w1["result"] as string, "the first save committed");
                T.True((string)w1["sha256"] == ConsoleOps.Sha(d1) && (long)w1["size"] == 8192 && (bool)w1["made_dir"] && (string)w1["mode"] == "0644" && (long)w1["uid"] == 0 && (long)w1["gid"] == 0,
                    "read back: the bytes sent, a new save folder, root's file with access 0644");
                T.Eq(ConsoleOps.Sha(d1), FileSha(key), "the file holds exactly the bytes sent");
                T.Eq("cart.sav", Listing(key), "nothing but the save in its folder (the staging name is gone; no session.lock made)");
                T.Eq(ConsoleOps.SaveMark(key, ConsoleOps.Sha(d1)), Mark(key), "the file carries the sync's mark");
                T.Eq(ConsoleOps.SaveMark(key, ConsoleOps.Sha(d1)), (string)w1["mark"], "and the answer names it");
                var e1 = Entry(o, key);
                T.True((string)e1["file"] == "file" && (string)e1["sha256"] == ConsoleOps.Sha(d1) && (long)e1["size"] == 8192 && (string)e1["mode"] == "0644" && (long)e1["nlink"] == 1, "save-state reads the new file");
                T.True((bool)e1["dir_safe"] && (long)e1["dir_uid"] == 0 && e1["dir_id"] is string, "its folder: root's, and only root can change it");
                Raw("chmod 600 " + Dir(key) + "/cart.sav");
                var e1b = Entry(o, key);
                var d2 = Bytes(8192, 2);
                var x2 = Expect(e1b); x2["dir_id"] = e1b["dir_id"];
                var w2 = o.SaveWrite(Write(key, d2, x2, "0000000b"));
                T.True((string)w2["sha256"] == ConsoleOps.Sha(d2) && !(bool)w2["made_dir"] && (string)w2["mode"] == "0600", "a save replaced: the new bytes, its folder kept, its access kept (0600)");
                T.Eq(ConsoleOps.Sha(d2), FileSha(key), "the file holds the new bytes");
                T.Eq("cart.sav", Listing(key), "nothing else left beside it");
                T.Eq(ConsoleOps.SaveMark(key, ConsoleOps.Sha(d2)), Mark(key), "the replacement carries the mark of its own bytes");
            });

            T.Add("save-fidelity", "every refusal before the rename leaves the save as it was: another file there, a file where none was expected, a staging name taken, links", () =>
            {
                var o = Ops(); Usual(); Raw("mkdir -p $SIM/var/lib/ccs/data/saves");
                o.RequestBegin(Fence);
                var key = Key("two"); var d1 = Bytes(4096, 3); var d2 = Bytes(4096, 4); var d3 = Bytes(4096, 5);
                o.SaveWrite(Write(key, d1, Absent(), "0000000a"));
                var e1 = Entry(o, key);
                var stale = Expect(e1); stale["sha256"] = ConsoleOps.Sha(d2);
                T.Eq("save-changed", T.Code(() => o.SaveWrite(Write(key, d3, stale, "0000000b")), "stale"), "the file there is not the reviewed one");
                T.Eq("save-changed", T.Code(() => o.SaveWrite(Write(key, d3, Absent(), "0000000c")), "absent"), "a file is there where the review saw none");
                T.Eq(ConsoleOps.Sha(d1), FileSha(key), "the save is unchanged");
                T.Eq("cart.sav", Listing(key), "and no staging copy is left");
                Raw("printf 'left' > " + Dir(key) + "/.ccs-sync-0000000d.tmp");
                T.Eq("save-staging", T.Code(() => o.SaveWrite(Write(key, d3, Expect(e1), "0000000d")), "staging"), "the staging name is taken");
                T.Eq(".ccs-sync-0000000d.tmp cart.sav", Listing(key), "the other copy is left as it is");
                T.Eq(ConsoleOps.Sha(d1), FileSha(key), "and the save too");
                Raw("mkdir -p $SIM/owner; printf 'OWNER\\n' > $SIM/owner/keep; ln -s $SIM/owner/keep " + Dir(key) + "/.ccs-sync-0000000e.tmp");
                var w = o.SaveWrite(Write(key, d3, Expect(e1), "0000000f", clean: new List<object> { "0000000d", "0000000e" }));
                T.Eq(ConsoleOps.Sha(d3), (string)w["sha256"], "with the earlier attempts named, the save is sent");
                T.Eq(".ccs-sync-0000000e.tmp cart.sav", Listing(key), "an earlier attempt's plain staging file was removed; a link of that name was not");
                T.Eq("OWNER", Raw("cat $SIM/owner/keep"), "the link's target is unchanged");
                Raw("rm -f " + Dir(key) + "/.ccs-sync-0000000e.tmp");

                // the save file a link to an owner file; the save folder a link; the saves folder a link
                var k2 = Key("three"); Raw("mkdir -p " + Dir(k2) + "; ln -s $SIM/owner/keep " + Dir(k2) + "/cart.sav");
                T.Eq("link", Entry(o, k2)["file"] as string, "save-state: the save is a link");
                T.Eq("save-changed", T.Code(() => o.SaveWrite(Write(k2, d3, Absent(), "00000010")), "file link"), "a link where the save goes: refused");
                T.Eq("OWNER", Raw("cat $SIM/owner/keep"), "its target is unchanged");
                var k3 = Key("four"); Raw("mkdir -p $SIM/owner/dir; ln -s $SIM/owner/dir " + Dir(k3));
                T.Eq("link", Entry(o, k3)["dir"] as string, "save-state: the save folder is a link");
                T.Eq("save-folder", T.Code(() => o.SaveWrite(Write(k3, d3, Absent(), "00000011")), "folder link"), "a link where the save folder goes: refused");
                T.Eq("", Raw("ls -A $SIM/owner/dir"), "nothing was written through it");
                var e3 = Expect(Entry(o, key));
                Raw("mv $SIM/var/lib/ccs/data/saves $SIM/var/lib/ccs/data/saves.real; ln -s saves.real $SIM/var/lib/ccs/data/saves");
                T.Eq("link", o.SaveState(new List<object> { key })["chain"] as string, "save-state: the saves folder is a link");
                T.Eq("save-folder", T.Code(() => o.SaveWrite(Write(key, d1, e3, "00000012")), "chain link"), "and nothing is sent through it");
                Raw("rm -f $SIM/var/lib/ccs/data/saves; mv $SIM/var/lib/ccs/data/saves.real $SIM/var/lib/ccs/data/saves");
                T.Eq(ConsoleOps.Sha(d3), FileSha(key), "the save that was sent is still there, unchanged");
                var sh = FidelityTests.Sh(); int before = sh.Commands.Count;
                var wrong = Write(key, d1, Absent(), "00000013"); wrong["sha256"] = ConsoleOps.Sha(d2);
                T.Eq("source-mismatch", T.Code(() => o.SaveWrite(wrong), "sha"), "bytes that are not the named ones are refused on this computer");
                T.Eq(before, sh.Commands.Count, "before any command is sent");
            });

            T.Add("save-fidelity", "a save goes only to the console's usual menu: refused while a game player, a Nintendo emulator or another program runs, or the menu does not; with its own pause only", () =>
            {
                var o = Ops(); Usual(); Raw("mkdir -p $SIM/var/lib/ccs/data/saves");
                o.RequestBegin(Fence);
                var key = Key("five"); var d1 = Bytes(2048, 6); var d2 = Bytes(2048, 7);
                o.SaveWrite(Write(key, d1, Absent(), "0000000a"));
                var e = Expect(Entry(o, key));
                string Why(Func<Dictionary<string, object>> send) { try { send(); return "sent"; } catch (OpException x) { return x.Code + ":" + x.Why; } }
                Raw("mkdir -p $SIM/proc/200; echo ccs-player > $SIM/proc/200/comm");
                T.Eq("save-busy:home", Why(() => o.SaveWrite(Write(key, d2, e, "0000000b"))), "Classic Cart Studio's game player runs");
                Usual(); Raw("mkdir -p $SIM/proc/201; echo kachikachi > $SIM/proc/201/comm");
                T.Eq("save-busy:game", Why(() => o.SaveWrite(Write(key, d2, e, "0000000c"))), "a Nintendo emulator runs (a game or the automatic demo)");
                Usual(); Raw("mkdir -p $SIM/proc/202/fd; echo someprogram > $SIM/proc/202/comm; ln -s $SIM/dev/fb0 $SIM/proc/202/fd/3");
                T.Eq("save-busy:program", Why(() => o.SaveWrite(Write(key, d2, e, "0000000d"))), "another program holds the screen");
                Usual(); Raw("rm -rf $SIM/proc/100 $SIM/proc/101");
                T.Eq("save-busy:not-ready", Why(() => o.SaveWrite(Write(key, d2, e, "0000000e"))), "the menu does not run");
                Usual(); Raw("printf '' > $SIM/var/startmcp.flag");
                T.Eq("save-busy:not-ready", Why(() => o.SaveWrite(Write(key, d2, e, "0000000f"))), "a menu start is waiting");
                Usual();
                T.Eq("save-busy:menu-running", Why(() => o.SaveWrite(Write(key, d2, e, "00000010", owner: Pause))), "a send for a paused menu while the menu runs");
                Raw("rm -rf $SIM/proc/100 $SIM/proc/101; mkdir -p $SIM/tmp/ccs; echo 1111111111111111 > $SIM/tmp/ccs/menu-paused");
                T.Eq("save-busy:paused-other", Why(() => o.SaveWrite(Write(key, d2, e, "00000011", owner: Pause))), "the menu paused by another operation");
                T.Eq(ConsoleOps.Sha(d1), FileSha(key), "none of these changed the save");
                Raw("echo " + Pause + " > $SIM/tmp/ccs/menu-paused");
                T.Eq("sent", Why(() => o.SaveWrite(Write(key, d2, e, "00000012", owner: Pause))), "the menu paused by this operation, nothing in its place: sent");
                T.Eq(ConsoleOps.Sha(d2), FileSha(key), "the new bytes are there");
                Usual();
            });

            T.Add("save-fidelity", "the game player's own locks: a held save folder or session.lock keeps the save from being sent, nothing changed; save-state still reads, never locks", () =>
            {
                var o = Ops(); Usual(); Raw("mkdir -p $SIM/var/lib/ccs/data/saves");
                o.RequestBegin(Fence);
                var key = Key("locks"); var d1 = Bytes(4096, 20); var d2 = Bytes(4096, 21); var d3 = Bytes(4096, 22);
                o.SaveWrite(Write(key, d1, Absent(), "0000000a"));
                string Why(Func<Dictionary<string, object>> send) { try { send(); return "sent"; } catch (OpException x) { return x.Code + ":" + x.Why; } }
                // no session.lock (no game player has opened the game since): the folder's own lock alone
                T.Eq("held", Hold(key, "folder"), "another process holds the save folder's own lock (as a game player that has the game open)");
                try
                {
                    var e = Entry(o, key);
                    T.True((string)e["sha256"] == ConsoleOps.Sha(d1), "save-state reads it while the lock is held: reads never wait for it or take it");
                    T.Eq("save-busy:home", Why(() => o.SaveWrite(Write(key, d2, Expect(e), "0000000b"))), "the held folder lock refuses the send");
                    T.Eq(ConsoleOps.Sha(d1), FileSha(key), "the save is unchanged");
                    T.Eq("cart.sav", Listing(key), "no staging copy and no session.lock left");
                }
                finally { Release(); }
                // a session.lock, held: the way every game player of an earlier version takes the game
                Raw(": > " + Dir(key) + "/session.lock");
                T.Eq("held", Hold(key, "session"), "another process holds session.lock");
                try { T.Eq("save-busy:home", Why(() => o.SaveWrite(Write(key, d2, Expect(Entry(o, key)), "0000000c"))), "the held session.lock refuses the send"); }
                finally { Release(); }
                T.Eq(ConsoleOps.Sha(d1), FileSha(key), "the save is unchanged");
                T.Eq("cart.sav session.lock", Listing(key), "session.lock is left as it is, nothing else");
                // the same locks free: sent, session.lock kept as it was
                var w = o.SaveWrite(Write(key, d3, Expect(Entry(o, key)), "0000000d"));
                T.Eq(ConsoleOps.Sha(d3), (string)w["sha256"], "with the locks free the save is sent");
                T.Eq("cart.sav session.lock", Listing(key), "session.lock is still there, unchanged (never made, never removed)");
            });

            T.Add("save-fidelity", "a game player that starts while the save is staged keeps it from being sent; nothing changed, no staging copy left", () =>
            {
                var o = Ops(); Usual(); Raw("mkdir -p $SIM/var/lib/ccs/data/saves");
                o.RequestBegin(Fence);
                var key = Key("starts"); var d1 = Bytes(8192, 30); var d2 = Bytes(8192, 31);
                o.SaveWrite(Write(key, d1, Absent(), "0000000a"));
                OnStaging(key, "0000000b", "mkdir -p $SIM/proc/102; echo ccs-player-armv > $SIM/proc/102/comm");
                string got; try { o.SaveWrite(Write(key, d2, Expect(Entry(o, key)), "0000000b")); got = "sent"; } catch (OpException x) { got = x.Code + ":" + x.Why; }
                T.Eq("save-busy:home", got, "a game player appeared while the save was staged: refused before the rename");
                T.Eq(ConsoleOps.Sha(d1), FileSha(key), "the save is unchanged");
                T.Eq("cart.sav", Listing(key), "the staging copy was removed");
                Usual();
                // a first save: the folder made for it removed again
                var k2 = Key("starts-new");
                OnStaging(k2, "0000000c", "mkdir -p $SIM/proc/102; echo ccs-player-armv > $SIM/proc/102/comm");
                try { o.SaveWrite(Write(k2, d2, Absent(), "0000000c")); got = "sent"; } catch (OpException x) { got = x.Code + ":" + x.Why; }
                T.Eq("save-busy:home", got, "the same for a first save");
                T.Eq("none", Entry(o, k2)["dir"] as string, "and the folder made for it is gone again");
                Usual();
            });

            T.Add("save-fidelity", "the save folder replaced, changed or opened to others just before the rename, or the file replaced: refused, nothing written where it went", () =>
            {
                var o = Ops(); Usual(); Raw("mkdir -p $SIM/var/lib/ccs/data/saves");
                o.RequestBegin(Fence);
                var key = Key("moved"); var d1 = Bytes(4096, 40); var d2 = Bytes(4096, 41);
                o.SaveWrite(Write(key, d1, Absent(), "0000000a"));
                string Why(Func<Dictionary<string, object>> send) { try { send(); return "sent"; } catch (OpException x) { return x.Code + ":" + x.Why; } }
                OnStaging(key, "0000000b", "mv " + Dir(key) + " " + Dir(key) + ".away && mkdir -m 755 " + Dir(key));
                T.Eq("save-folder:", Why(() => o.SaveWrite(Write(key, d2, Expect(Entry(o, key)), "0000000b"))), "another folder put at its place while the save was staged");
                T.Eq("", Listing(key), "nothing was written in the folder now at its place");
                T.Eq(ConsoleOps.Sha(d1), Raw("sha256sum < " + Dir(key) + ".away/cart.sav").Split(' ')[0], "the save in the folder moved away is unchanged");
                T.Eq("cart.sav", Raw("ls -A " + Dir(key) + ".away"), "and its staging copy was removed");
                Raw("rmdir " + Dir(key) + "; mv " + Dir(key) + ".away " + Dir(key));
                OnStaging(key, "0000000c", "chmod g+w " + Dir(key));
                T.Eq("save-folder:", Why(() => o.SaveWrite(Write(key, d2, Expect(Entry(o, key)), "0000000c"))), "the folder opened to others just before the rename");
                T.Eq(ConsoleOps.Sha(d1), FileSha(key), "the save is unchanged");
                T.True(!(bool)Entry(o, key)["dir_safe"], "save-state: a folder others can change");
                T.Eq("save-folder:", Why(() => o.SaveWrite(Write(key, d2, Expect(Entry(o, key)), "0000000d"))), "and nothing goes into it");
                Raw("chmod g-w " + Dir(key));
                OnStaging(key, "0000000e", "printf other > " + Dir(key) + "/.other && mv " + Dir(key) + "/.other " + Dir(key) + "/cart.sav");
                T.Eq("save-changed:", Why(() => o.SaveWrite(Write(key, d2, Expect(Entry(o, key)), "0000000e"))), "the file replaced by another program just before the rename");
                T.Eq("other", Raw("cat " + Dir(key) + "/cart.sav"), "that program's file is left as it is");
                T.Eq("cart.sav", Listing(key), "no staging copy left");
                var e = Entry(o, key); var other = Expect(e); other["dir_id"] = "1";
                T.Eq("save-changed:", Why(() => o.SaveWrite(Write(key, d2, other, "0000000f"))), "a save folder other than the one save-state read");
                var none = Absent(); none["dir_id"] = "none";
                var k2 = Key("moved-new"); Raw("mkdir -m 755 " + Dir(k2));
                T.Eq("save-changed:", Why(() => o.SaveWrite(Write(k2, d2, none, "00000010"))), "a first save where a folder appeared since save-state read none");
                Raw("chmod g+w $SIM/var/lib/ccs/data");
                T.Eq("owner", o.SaveState(new List<object> { key })["chain"] as string, "save-state: a folder on the way others can change");
                T.Eq("save-folder:", Why(() => o.SaveWrite(Write(key, d2, Expect(e), "00000011"))), "and nothing is sent through it");
                Raw("chmod g-w $SIM/var/lib/ccs/data");
            });

            T.Add("save-fidelity", "a second name for the earlier file, or a folder on the way changed, while the save is staged: refused, the earlier file and its other name left as they are", () =>
            {
                var o = Ops(); Usual(); Raw("mkdir -p $SIM/var/lib/ccs/data/saves");
                o.RequestBegin(Fence);
                var key = Key("alias"); var d1 = Bytes(8192, 50); var d2 = Bytes(8192, 51);
                o.SaveWrite(Write(key, d1, Absent(), "0000000a"));
                string Why(Func<Dictionary<string, object>> send) { try { send(); return "sent"; } catch (OpException x) { return x.Code + ":" + x.Why; } }
                string Links() => Raw("stat -c %h " + Dir(key) + "/cart.sav");
                var e = Expect(Entry(o, key));
                T.Eq("1", Links(), "the reviewed file has one name");
                OnStaging(key, "0000000b", "ln " + Dir(key) + "/cart.sav " + Dir(key) + "/control-copy.sav");
                T.Eq("save-changed:", Why(() => o.SaveWrite(Write(key, d2, e, "0000000b"))), "a second name made for the earlier file while the save was staged");
                T.Eq(ConsoleOps.Sha(d1), FileSha(key), "the earlier save is still the one in use");
                T.Eq("2", Links(), "its other name is left as it is");
                T.Eq(ConsoleOps.Sha(d1), Raw("sha256sum < " + Dir(key) + "/control-copy.sav").Split(' ')[0], "and still holds the same bytes");
                T.Eq("cart.sav control-copy.sav", Listing(key), "no staging copy left");
                T.Eq("save-changed:", Why(() => o.SaveWrite(Write(key, d2, e, "0000000c"))), "while it has a second name, nothing is sent");
                Raw("rm -f " + Dir(key) + "/control-copy.sav");
                var e2 = Expect(Entry(o, key));
                OnStaging(key, "0000000d", "chmod g+w $SIM/var/lib/ccs/data/saves");
                T.Eq("save-folder:", Why(() => o.SaveWrite(Write(key, d2, e2, "0000000d"))), "the saves folder opened to others while the save was staged");
                T.Eq(ConsoleOps.Sha(d1), FileSha(key), "the save is unchanged");
                T.Eq("cart.sav", Listing(key), "no staging copy left");
                Raw("chmod g-w $SIM/var/lib/ccs/data/saves");
                OnStaging(key, "0000000e", "mv $SIM/var/lib/ccs/data/saves $SIM/var/lib/ccs/data/saves.away && ln -s saves.away $SIM/var/lib/ccs/data/saves");
                T.Eq("save-folder:", Why(() => o.SaveWrite(Write(key, d2, e2, "0000000e"))), "the saves folder put elsewhere and a link left at its place while the save was staged");
                T.Eq(ConsoleOps.Sha(d1), Raw("sha256sum < $SIM/var/lib/ccs/data/saves.away/" + key + "/cart.sav").Split(' ')[0], "the save in the folder moved away is unchanged");
                T.Eq("cart.sav", Raw("ls -A $SIM/var/lib/ccs/data/saves.away/" + key), "and its staging copy was removed");
                Raw("rm -f $SIM/var/lib/ccs/data/saves && mv $SIM/var/lib/ccs/data/saves.away $SIM/var/lib/ccs/data/saves");
                var w = o.SaveWrite(Write(key, d2, e2, "0000000f"));
                T.Eq("committed", w["result"] as string, "with nothing changed meanwhile, the same save is sent");
                T.Eq(ConsoleOps.Sha(d2), FileSha(key), "and is the save in use, read back");
                T.Eq("1", Links(), "with one name");
            });

            T.Add("save-fidelity", "a save folder, or a folder on the way, of another owner: no save goes into it, nothing changed; save-state says so", () =>
            {
                var o = Ops(); Usual(); Raw("mkdir -p $SIM/var/lib/ccs/data/saves; rm -f $SIM/.owners");
                o.RequestBegin(Fence);
                var key = Key("other-owner"); var d1 = Bytes(4096, 60); var d2 = Bytes(4096, 61);
                o.SaveWrite(Write(key, d1, Absent(), "0000000a"));
                string Why(Func<Dictionary<string, object>> send) { try { send(); return "sent"; } catch (OpException x) { return x.Code + ":" + x.Why; } }
                string Num(string path) => Raw("set -- $(ls -id " + path + "); echo $1");
                try
                {
                    var e = Entry(o, key);
                    Raw("echo '" + Num(Dir(key)) + " 55' > $SIM/.owners");   // the game's save folder another user's; its file still root's
                    var e2 = Entry(o, key);
                    T.True((long)e2["dir_uid"] == 55 && !(bool)e2["dir_safe"] && (long)e2["uid"] == 0, "save-state: the folder's owner as the console lists it");
                    T.Eq("save-folder:", Why(() => o.SaveWrite(Write(key, d2, Expect(e), "0000000b"))), "a save into a folder of another owner");
                    T.Eq(ConsoleOps.Sha(d1), FileSha(key), "the save is unchanged");
                    T.Eq("cart.sav", Listing(key), "no staging copy left");
                    Raw("echo '" + Num("$SIM/var/lib/ccs/data/saves") + " 55' > $SIM/.owners");   // the saves folder another user's
                    T.Eq("owner", o.SaveState(new List<object> { key })["chain"] as string, "save-state: a folder on the way of another owner");
                    var k2 = Key("other-owner-new");
                    T.Eq("save-folder:", Why(() => o.SaveWrite(Write(k2, d2, Absent(), "0000000c"))), "a first save under a saves folder of another owner");
                    T.Eq("no", Raw("[ -e " + Dir(k2) + " ] && echo yes || echo no"), "and no folder was made for it");
                    Raw("rm -f $SIM/.owners");
                    T.Eq("sent", Why(() => o.SaveWrite(Write(key, d2, Expect(Entry(o, key)), "0000000d"))), "the same folders as root's own again: sent");
                    T.Eq(ConsoleOps.Sha(d2), FileSha(key), "and read back");
                }
                finally { Raw("rm -f $SIM/.owners"); }
            });

            T.Add("save-fidelity", "a console that cannot give the file the sync's mark gets no save: nothing changed, no staging copy, no folder made", () =>
            {
                var o = Ops(); Usual(); Raw("mkdir -p $SIM/var/lib/ccs/data/saves");
                o.RequestBegin(Fence);
                var key = Key("unmarked"); var d1 = Bytes(2048, 50); var d2 = Bytes(2048, 51);
                o.SaveWrite(Write(key, d1, Absent(), "0000000a"));
                Raw(": > $SIM/.gen-refused");
                try
                {
                    T.Eq("save-unmarked", T.Code(() => o.SaveWrite(Write(key, d2, Expect(Entry(o, key)), "0000000b")), "replace"), "a replacement refused");
                    T.Eq(ConsoleOps.Sha(d1), FileSha(key), "the save is unchanged");
                    T.Eq("cart.sav", Listing(key), "no staging copy left");
                    var k2 = Key("unmarked-new");
                    T.Eq("save-unmarked", T.Code(() => o.SaveWrite(Write(k2, d2, Absent(), "0000000c")), "first"), "a first save refused");
                    T.Eq("none", Entry(o, k2)["dir"] as string, "and no folder was left for it");
                }
                finally { Raw("rm -f $SIM/.gen-refused"); }
            });

            T.Add("save-fidelity", "an operation given up does nothing: a save-write naming an earlier operation's word is refused", () =>
            {
                var o = Ops(); Usual(); Raw("mkdir -p $SIM/var/lib/ccs/data/saves");
                o.RequestBegin(Fence);
                var key = Key("six"); var d1 = Bytes(1024, 8);
                o.SaveWrite(Write(key, d1, Absent(), "0000000a"));
                o.RequestBegin("00000000000000aa");
                T.Eq("request-superseded", T.Code(() => o.SaveWrite(Write(key, Bytes(1024, 9), Expect(Entry(o, key)), "0000000b")), "superseded"), "refused");
                T.Eq(ConsoleOps.Sha(d1), FileSha(key), "the save is unchanged");
                o.RequestBegin(Fence);
            });

            T.Add("save-fidelity", "the largest layout: a nearly empty 524,800-byte flash save sent and read back exactly", () =>
            {
                var o = Ops(); Usual(); Raw("mkdir -p $SIM/var/lib/ccs/data/saves");
                o.RequestBegin(Fence);
                var key = Key("flash"); var d = Enumerable.Repeat((byte)0xFF, 524800).ToArray(); d[0] = 0x4E; d[524799] = 0x01; d[262144] = 0x30;
                var w = o.SaveWrite(Write(key, d, Absent(), "0000000a"));
                T.True((string)w["sha256"] == ConsoleOps.Sha(d) && (long)w["size"] == 524800, "committed and read back: 524,800 bytes");
                T.Eq(ConsoleOps.Sha(d), FileSha(key), "the file holds exactly those bytes");
                var e = Entry(o, key);
                T.True((long)e["size"] == 524800 && (string)e["sha256"] == ConsoleOps.Sha(d), "save-state reads it");
            });
        }
    }
}
