// Classic Cart Studio console backup and restore engine. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// Console Composer's Browse for Firmware: an owner's own system image (a SquashFS root, .hsqs, chosen on the PC) added as a CCS Nucleus
// choice, or such a choice removed (the registry and Nucleus's image folder). Under the strict policy, in
// the preparation image's session (ccsprep rput, rimport, rdrop), behind Gate.FirmwareWrites (its own boundary):
//   1 check     the file on the PC really is a console system's root and which one (SystemImage.Identify: hakchi's own rules, so an
//               SNES Classic system is told from an NES Classic or Famicom one and a kernel file is refused by name; PrivateRoles.Check
//               "root-squashfs"); the console identified; hakchi 3.9.3 and
//               CCS Nucleus installed (its registry readable), what the registry lists and the data storage's free space (ccsprep mstate,
//               read-only); the image and 8,000,000 bytes more must fit
//   2 protect   a complete, verified backup of the console as it is now, in this session
//   3 plan      add: rput (the image to Nucleus's staging folder, checked and read back), rimport (this image's own pinned CCS Nucleus
//               program imports it: one rename into roots/ID.hsqs, recorded as Nucleus's data, a registry option, read back);
//               remove: rdrop (only Nucleus's own unchanged image file; the option, then the file). The file's size and SHA-256 are bound
//               in the plan; a one-time confirmation for exactly this plan
//   4 recheck   at the confirmation: the protective backup and the image file held open read-only and checked again (the image's
//               SHA-256 computed again); the console's registry state read again, unchanged; the record saved before the first write
//   5 write     each step once; the first failure stops every later step
//   6 verify    the registry read again: the option is there with the image's SHA-256 and size (or gone)
// A system image is a second system on the console, which starts only from CCS Nucleus's startup chooser: when the chooser is not installed
// yet, the same reviewed change adds it first (method:ccs-nucleus-chooser, its package placed in hakchi's transfer folder; nstart, the chooser
// shown at start, everything else of the start setting kept), then the image; hakchi installs the chooser at the console's next start.
// The image never goes into hakchi's firmware folders (hakchi starts the first image there by itself, without a choice). In the chooser it
// starts only when chosen, for one start; the console's own system stays the start without a choice and the way back.
using CcsBackup.Archive;
using CcsBackup.Compose;
using CcsBackup.Device;
using CcsBackup.Library;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace CcsBackup.Engine
{
    public sealed class FirmwarePlan
    {
        public string Op, Id, Label, Hwid, ConsoleTag, Session, Digest, Nonce, Text, ImagePath, ImageSha256; public long ImageBytes; public DateTime ExpiresUtc, ImageWriteUtc;
        /// <summary>CCS Nucleus's start setting the change writes when it adds the chooser ("DEFAULT always HOME SELECTION TIMEOUT"), else null</summary>
        public string StartLine;
        public BoundArchive ProtectiveArchive; public MethodState Before; public SystemImageInfo System;
        public string ProtectivePath => ProtectiveArchive?.Path;
        public List<string> Steps = new List<string>(), Notes = new List<string>();
        public JObj ToJson() => new JObj
        {
            { "operation", Op }, { "id", Id }, { "label", Label }, { "console_tag", ConsoleTag }, { "text", Text }, { "steps", Steps }, { "notes", Notes },
            { "start", StartLine }, { "image", new JObj { { "file", ImagePath }, { "sha256", ImageSha256 }, { "bytes", ImageBytes }, { "size", Compose.Units.Size(ImageBytes) } } }, { "system", System?.ToJson() },
            { "console_state", Before?.ToJson() }, { "protective_backup", ProtectivePath }, { "evidence", new List<object> { ProtectiveArchive?.ToJson() } },
            { "digest", Digest }, { "nonce", Nonce }, { "expires_utc", ExpiresUtc.ToString("o", CultureInfo.InvariantCulture) },
        };
    }

    public sealed class FirmwareOutcome { public string State, Problem, RecordFile; public List<string> Done = new List<string>(); public FirmwarePlan Plan; public bool Ok => State == "added" || State == "removed"; }

    public static class FirmwareEngine
    {
        public static readonly string[] Steps = { "rput", "rimport", "rdrop", "method:" + Methods.Chooser, "nstart" };
        static readonly Regex IdRe = new Regex("^[a-z0-9][a-z0-9-]{0,30}$"), LabelRe = new Regex("^[A-Za-z0-9 .,'!&()+:-]{1,60}$");
        public static bool IdOk(string id) => id != null && IdRe.IsMatch(id) && id != "native" && id != "ccs-home";
        public static string DefaultId(string sha256) => "owner-" + sha256.Substring(0, 8);
        public static string StepLabel(string s) => s == "rput" ? global::CcsBackup.L10n.Msg.T("workbench.firmware_engine.system_image_sent_to_the_console") : s == "rimport" ? global::CcsBackup.L10n.Msg.T("workbench.firmware_engine.system_image_added_to_ccs_nucleus")
            : s.StartsWith("method:", StringComparison.Ordinal) || s == "nstart" ? MethodEngine.StepLabel(s) : global::CcsBackup.L10n.Msg.T("workbench.firmware_engine.choice_and_its_system_image_removed");

        static (string sha, long bytes, string why) Hash(string file)
        {
            try
            {
                using (var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    var why = PrivateRoles.Check("root-squashfs", f); if (why != null) return (null, f.Length, why.In("chosen_file"));
                    f.Position = 0; using (var h = SHA256.Create()) return (Hex.Of(h.ComputeHash(f)), f.Length, null);
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return (null, -1, global::CcsBackup.L10n.Msg.T("workbench.firmware_engine.chosen_file_unreadable", "error", ex.Message)); }
        }

        /// <summary>Phases 1 to 3 (nothing written to the console). add: file (on this PC), id (or null: owner-&lt;first 8 hex&gt;), label;
        /// remove: id.</summary>
        public static (FirmwarePlan plan, FirmwareOutcome refused) Prepare(RecoveryConsole con, EngineContext ctx, string op, string id, string label, string file)
        {
            var o = new FirmwareOutcome();
            FirmwareOutcome Refuse(string why) { o.State = "refused"; o.Problem = why; return o; }
            if (con.Profile != SessionProfile.Prepare) return (null, Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.console_is_not_in_a_preparation")));
            if (op != "add" && op != "remove") return (null, Refuse(global::CcsBackup.L10n.Msg.T("workbench.firmware_engine.choose_whether_to_add_a_system")));
            var p = new FirmwarePlan { Op = op, Session = con.SessionId };
            if (op == "add")
            {
                if (string.IsNullOrEmpty(file) || !File.Exists(file)) return (null, Refuse(global::CcsBackup.L10n.Msg.T("workbench.firmware_engine.chosen_file_is_not_there")));
                var sys = SystemImage.Identify(file);
                if (!sys.Ok) return (null, Refuse(global::CcsBackup.L10n.Msg.T("workbench.firmware_engine.chosen_file", "why", sys.Why)));
                label = string.IsNullOrWhiteSpace(label) ? sys.DefaultLabel : label.Trim();
                if (!LabelRe.IsMatch(label)) return (null, Refuse(global::CcsBackup.L10n.Msg.T("workbench.firmware_engine.name_shown_in_the_chooser_can")));
                p.System = sys;
                var (sha, bytes, why) = Hash(file);
                if (why != null) return (null, Refuse(why));
                id = string.IsNullOrEmpty(id) ? DefaultId(sha) : id;
                if (!IdOk(id)) return (null, Refuse(global::CcsBackup.L10n.Msg.T("workbench.firmware_engine.choice_s_id_can_have_lower")));
                p.Id = id; p.Label = label; p.ImagePath = Path.GetFullPath(file); p.ImageSha256 = sha; p.ImageBytes = bytes; p.ImageWriteUtc = File.GetLastWriteTimeUtc(file);
            }
            else { if (!IdOk(id)) return (null, Refuse(global::CcsBackup.L10n.Msg.T("workbench.firmware_engine.choose_the_system_image_to_remove"))); p.Id = id; }
            ConsoleIdentity cid;
            try { cid = con.Identify(); Support.CheckForBackup(cid, ctx.RecoveryImageId, "firmware"); }
            catch (ConsoleRefusedException ex) { return (null, Refuse(ex.Message)); }
            var dw = ConsoleData.Refusal(cid); if (dw != null) return (null, Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.nothing_was_changed", "value", dw)));
            if (p.System != null) p.System.Notes = SystemImage.NotesOn(p.System, cid.Model ?? ConsoleModels.Nes);
            p.Hwid = cid.Hwid; p.ConsoleTag = cid.ShortTag;
            var st = con.PrepState();
            if (!st.Ok) return (null, Refuse(global::CcsBackup.L10n.Msg.T("workbench.firmware_engine.console_s_ccs_nucleus_could_not", "problem", st.Problem)));
            if (st.Hakchi != Preparation.PinnedHakchiVersion) return (null, Refuse(HakchiRequirement.Refusal(HakchiRequirement.Detected(st.Hakchi))));
            if (!st.Installed("ccs-nucleus") || st.Registry != "ok") return (null, Refuse(st.Installed("ccs-nucleus") ? global::CcsBackup.L10n.Msg.T("workbench.firmware_engine.ccs_nucleus_s_list_of_choices") : global::CcsBackup.L10n.Msg.T("workbench.firmware_engine.ccs_nucleus_is_not_installed_on")));
            p.Before = st;
            if (op == "add")
            {
                if (st.Options.TryGetValue(p.Id, out var have)) return (null, Refuse(have.sha256 == p.ImageSha256 ? global::CcsBackup.L10n.Msg.T("workbench.firmware_engine.this_system_image_is_already_one", "id", p.Id) : global::CcsBackup.L10n.Msg.T("workbench.firmware_engine.another_choice_already_has_the_id", "id", p.Id)));
                var same = st.Options.FirstOrDefault(x => x.Value.sha256 == p.ImageSha256).Key;
                if (same != null) return (null, Refuse(global::CcsBackup.L10n.Msg.T("workbench.firmware_engine.this_system_image_is_already_one_of_ccs", "same", same)));
                if (st.Free < 0) return (null, Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.console_s_free_space_could_not")));
                // the shared storage accounting: the image in whole blocks, room kept for saves and the safety margin, against df's figure
                var room = StorageSpec.Account(new Dictionary<string, object>
                {
                    ["profile"] = cid.Model?.Id ?? StorageSpec.NesModel, ["storage"] = new Dictionary<string, object> { ["source"] = "measured", ["available_bytes"] = st.Free },
                    ["items"] = new object[] { new Dictionary<string, object> { ["category"] = "image", ["label"] = global::CcsBackup.L10n.Msg.T("workbench.firmware_engine.system_image"), ["files"] = new object[] { new Dictionary<string, object> { ["bytes"] = p.ImageBytes } } } },
                });
                if (!(bool)room["write_ok"]) return (null, Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.nothing_was_changed_2", "why", Capacity.Why(room, out _, out _))));
                // a second system starts only from the startup chooser: without it, the chooser comes in the same change, first
                if (!st.Installed(Methods.Chooser))
                {
                    var sp = st.StartParts;
                    if (sp == null || !Hex.IsHex(Methods.Sha256(Methods.Chooser), 64)) return (null, Refuse(sp == null ? global::CcsBackup.L10n.Msg.T("workbench.engine_shared.ccs_nucleus_s_start_setting_cannot") : global::CcsBackup.L10n.Msg.T("workbench.firmware_engine.this_build_does_not_carry_the")));
                    p.StartLine = sp[0] + " always " + sp[2] + " " + sp[3] + " " + sp[4];
                    var wp = MethodEngine.WaitingProblem(st, new Dictionary<string, string> { { Methods.Waiting(Methods.Chooser), Methods.Sha256(Methods.Chooser) } });
                    if (wp != null) return (null, Refuse(global::CcsBackup.L10n.Msg.T("workbench.firmware_engine.adding_a_system_image_is_refused", "value", wp)));
                    p.Steps.Add("method:" + Methods.Chooser); if (st.Start != p.StartLine) p.Steps.Add("nstart");
                    p.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.firmware_engine.system_image_starts_only_from_ccs"));
                }
                p.Steps.Add("rput"); p.Steps.Add("rimport");
                p.Text = global::CcsBackup.L10n.Msg.T("workbench.firmware_engine.add_the_as_the_choice_in", "start_line", (p.StartLine != null ? "yes" : "no"), "text", p.System.Text, "size", Compose.Units.Size(p.ImageBytes), "label", p.Label);
                p.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.firmware_engine.it_goes_to_ccs_nucleus_s"));
                p.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.firmware_engine.console_s_startup_software_bootloader_own"));
                if (p.System.Version != null) p.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.firmware_engine.image_records_its_system_version_as", "version", p.System.Version));
                p.Notes.AddRange(p.System.Notes);
                p.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.firmware_engine.free_on_the_console_now_after", "size", Compose.Units.Size(st.Free), "size_2", Compose.Units.Size(st.Free - p.ImageBytes)));
            }
            else
            {
                if (!st.Options.TryGetValue(p.Id, out var have) || have.kind != "owner-root" || !Hex.IsHex(have.sha256, 64)) return (null, Refuse(global::CcsBackup.L10n.Msg.T("workbench.firmware_engine.ccs_nucleus_has_no_system_image", "id", p.Id)));
                p.ImageSha256 = have.sha256; p.ImageBytes = have.bytes; p.Steps.Add("rdrop");
                p.Text = global::CcsBackup.L10n.Msg.T("workbench.firmware_engine.remove_the_choice_and_its_system", "id", p.Id);
                p.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.firmware_engine.only_ccs_nucleus_s_own_unchanged"));
            }
            ctx.Say("protect", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.backing_up_the_console_as_it"));
            var prot = CaptureEngine.Run(con, ctx);
            if (!prot.Ok || prot.Verification == null || !prot.Verification.Ok) { o.State = "stopped"; o.Problem = global::CcsBackup.L10n.Msg.T("workbench.engine_shared.backup_of_the_console_as_it", "problem", prot.Problem ?? prot.State); return (null, o); }
            if (!ConsoleIdentity.SameConsole(prot.Verification.Hwid, cid.Hwid) || prot.Verification.Simulated != con.Simulated || !prot.Verification.RestoreReady) return (null, Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.backup_made_just_now_is_not")));
            p.ProtectiveArchive = BoundArchive.From(global::CcsBackup.L10n.Msg.T("workbench.firmware_engine.backup_made_just_now_before_changing"), prot.PrimaryPath, prot.Verification, con.SessionId);
            p.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.firmware_engine.backup_just_made_is_checked_again", "form", (op == "add" ? "yes" : "no")));
            p.Nonce = Hex.Of(Guid.NewGuid().ToByteArray()); p.ExpiresUtc = DateTime.UtcNow + RestoreEngine.ConfirmWindow;
            p.Digest = DigestOf(p);
            return (p, null);
        }

        static string DigestOf(FirmwarePlan p)
        {
            using (var h = SHA256.Create())
                return Hex.Of(h.ComputeHash(Encoding.UTF8.GetBytes("ccs-firmware-plan/2\n" + ConsoleIdentity.NormalizeHwid(p.Hwid) + "\n" + p.Session + "\n" + p.Op + " " + p.Id + "\n" + p.Label + "\n" + p.System?.Text + "\n" + p.ImagePath + " " + p.ImageSha256 + " " +
                    p.ImageBytes.ToString(CultureInfo.InvariantCulture) + "\n" + p.Before?.Digest() + "\n" + p.ProtectiveArchive?.DigestLine() + "\n" + string.Join(",", p.Steps) + "\n" + p.StartLine + "\n" + p.Nonce)));
        }

        public static FirmwareOutcome Execute(RecoveryConsole con, FirmwarePlan plan, string digest, string nonce, EngineContext ctx)
        {
            var o = new FirmwareOutcome { Plan = plan };
            FirmwareOutcome Refuse(string why) { o.State = "refused"; o.Problem = why; return o; }
            if (plan == null) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.no_plan"));
            if (digest != plan.Digest || nonce != plan.Nonce || plan.Nonce == null || DigestOf(plan) != plan.Digest) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.confirmation_does_not_match_the_reviewed"));
            if (DateTime.UtcNow > plan.ExpiresUtc) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.confirmation_is_more_than_10_minutes"));
            if (con.SessionId != plan.Session || plan.ProtectiveArchive?.Session != plan.Session) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.console_was_connected_again_after_the"));
            var id = con.Identify();
            if (!ConsoleIdentity.SameConsole(id.Hwid, plan.Hwid)) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.different_console_is_connected_now_nothing"));
            using (var hold = Evidence.Hold.Open(plan.ProtectivePath, plan.Op == "add" ? plan.ImagePath : null))
            {
                if (hold.Problem != null) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.file_the_change_relies_on_cannot", "problem", hold.Problem));
                ctx.Say("validate", global::CcsBackup.L10n.Msg.T("workbench.firmware_engine.checking_the_backup_again", "form", (plan.Op == "add" ? "yes" : "no")));
                var why = Evidence.Recheck(plan.ProtectiveArchive, plan.Hwid, con.Simulated, con.SessionId, ctx.Cancelled);
                if (why != null) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.nothing_was_changed_review_the_change", "why", why));
                if (plan.Op == "add")
                {
                    var (sha, bytes, bad) = Hash(plan.ImagePath);
                    if (bad != null || sha != plan.ImageSha256 || bytes != plan.ImageBytes) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.firmware_engine.chosen_system_image_changed_after_the", "form", (bad != null ? "yes" : "no"), "bad", (bad != null) ? (object)(bad) : null));
                }
                var now = con.PrepState();
                if (!now.Ok || now.Digest() != plan.Before.Digest()) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.firmware_engine.ccs_nucleus_s_choices_on_the"));
                Record rec;
                try { rec = Record.Start(ctx.Settings.RecordsFolder, Guid.NewGuid().ToString("N").Substring(0, 12), "firmware", new JObj { { "plan", plan.ToJson() }, { "console_tag", plan.ConsoleTag }, { "simulated", con.Simulated } }); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.change_s_record_could_not_be", "records_folder", ctx.Settings.RecordsFolder, "error", ex.Message)); }
                plan.Nonce = null;   // used up only now
                o.RecordFile = rec.File; var phases = new List<object>();
                var auth = new WriteAuthority(plan.Digest, plan.Hwid, plan.Steps.Select(x => x.StartsWith("method:", StringComparison.Ordinal) ? "method" : x).Distinct().ToArray(), () => con.Simulated || Gate.FirmwareWrites, Gate.FirmwareText);
                rec.State("writing"); con.Card("writing");
                foreach (var s in plan.Steps)
                {
                    if (ctx.Cancelled()) { rec.State("stopped", global::CcsBackup.L10n.Msg.T("workbench.firmware_engine.canceled_between_steps")); o.State = "stopped"; o.Problem = global::CcsBackup.L10n.Msg.T("workbench.firmware_engine.canceled_steps_done_adding_the_same", "done", (o.Done.Count == 0 ? "yes" : "no"), "list", !(o.Done.Count == 0) ? (object)(string.Join("; ", o.Done.Select(StepLabel))) : null); return o; }
                    ctx.Say("firmware", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.do_not_unplug_the_console", "step_label", StepLabel(s)));
                    phases.Add(new JObj { { "step", s }, { "state", "began" }, { "at", Record.Now() } }); rec.Set("phases", phases).Save();
                    WriteResult r; string want;
                    try
                    {
                        if (s == "rput")
                            using (var f = new FileStream(plan.ImagePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                                r = con.PrepStepStream("rput", auth, new[] { plan.Id, plan.ImageBytes.ToString(CultureInfo.InvariantCulture), plan.ImageSha256 }, f, plan.ImageBytes);
                        else if (s == "rimport") r = con.PrepStep("rimport", auth, new[] { plan.Id, plan.ImageSha256, plan.ImageBytes.ToString(CultureInfo.InvariantCulture), Convert.ToBase64String(Encoding.ASCII.GetBytes(plan.Label)) });
                        else if (s.StartsWith("method:", StringComparison.Ordinal)) r = con.PrepStep("method", auth, new[] { Methods.Chooser, Methods.Sha256(Methods.Chooser) });
                        else if (s == "nstart") r = con.PrepStep("nstart", auth, plan.StartLine.Split(' '));
                        else r = con.PrepStep("rdrop", auth, new[] { plan.Id, plan.ImageSha256 });
                    }
                    catch (GateClosedException ex) { rec.State("refused", ex.Message); o.State = "refused"; o.Problem = ex.Message; return o; }
                    want = s == "rput" ? "ok( already)? " + plan.ImageSha256 : s == "rimport" ? "ok " + plan.Id + " " + plan.ImageSha256 : "ok " + plan.Id;
                    var ok = s.StartsWith("method:", StringComparison.Ordinal) ? MethodEngine.Answer(r, "method", Methods.Sha256(Methods.Chooser))
                        : s == "nstart" ? MethodEngine.StartAnswer(r, plan.StartLine) : r.Ok && Regex.IsMatch(r.Line ?? "", "^result " + s + " " + want + "$");
                    phases.Add(new JObj { { "step", s }, { "state", ok ? (r.Line.Contains(" ok already ") ? "already-there" : "done-and-read-back") : "failed" }, { "detail", r.Line ?? r.Problem }, { "at", Record.Now() } }); rec.Set("phases", phases).Save();
                    ctx.At("firmware-" + s);
                    if (!ok)
                    {
                        auth.Revoke(s + ": " + (r.Problem ?? r.Line)); rec.State("stopped", r.Problem ?? r.Line); con.Card("stopped"); o.State = "stopped";
                        o.Problem = global::CcsBackup.L10n.Msg.T("workbench.firmware_engine.stopped_at_nothing_more_was_written", "done", (o.Done.Count == 0 ? "yes" : "no"), "step_label", StepLabel(s), "problem", global::CcsBackup.L10n.Msg.Reason(r.Problem ?? r.Line), "list", !(o.Done.Count == 0) ? (object)(string.Join("; ", o.Done.Select(StepLabel))) : null);
                        return o;
                    }
                    o.Done.Add(s);
                }
                var after = con.PrepState();
                bool good = after.Ok && (plan.Op == "add" ? after.Options.TryGetValue(plan.Id, out var a) && a.kind == "owner-root" && a.sha256 == plan.ImageSha256 && a.bytes == plan.ImageBytes : !after.Options.ContainsKey(plan.Id))
                    && (plan.StartLine == null || after.Start == plan.StartLine && after.Waiting.TryGetValue(Methods.Waiting(Methods.Chooser), out var cw) && cw == Methods.Sha256(Methods.Chooser));
                if (!good) { rec.State("stopped", global::CcsBackup.L10n.Msg.T("workbench.firmware_engine.ccs_nucleus_s_registry_does_not")); o.State = "stopped"; o.Problem = global::CcsBackup.L10n.Msg.T("workbench.firmware_engine.every_step_reported_success_but_ccs"); return o; }
                rec.Set("after", new JObj { { "console_state", after.ToJson() } });
                o.State = plan.Op == "add" ? "added" : "removed"; rec.State(o.State); con.Card("done"); return o;
            }
        }
    }
}
