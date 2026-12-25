// Classic Cart Studio console backup and restore engine. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// First-time console preparation, Classic Cart Studio's own (in CCS Console Workbench, standalone or opened from Classic Cart Studio):
// Hakchi2 CE 3.9.3's installation, from its pinned files, as checked steps (ram/ccsprep), with the backup prerequisite first and no
// separately installed Hakchi PC program.
//   1 admit     a verified recovery baseline of this console (Admission "prepare", bound to this session)
//   2 check     the console identified in the preparation session: supported (its model from its own board and region: the NES Classic
//               or a North American or European Super NES Classic, whose installation is the same pinned hakchi's, its kernel getting this
//               console's own key from the console itself), the same console, its table hakchi's (system on nandb, data on nandc), its
//               startup software classified against its own model's and region's stock kernels; every backup it relies on of the same model
//   2b protect  a complete, verified backup of the console as it is now: the exact pre-preparation snapshot, with every save made
//               since any earlier backup; none, no preparation. Proved in this same session (Engine/Continuity.cs): the first-time setup's
//               backup carried into it (the backup program that made it started this preparation program, by its one-time token, with no
//               restart since), or the newest backup the console matches part for part when read again on its own now; otherwise one new
//               backup captured in this session (CaptureEngine), after the person is told why when the caller asks (AskSafety). The plan
//               is bound to it and to this session (a reconnection is a new session and needs a new plan)
//   3 plan      already prepared with the pinned hakchi (its files and kernel are there, the original kernel in the spare slot): nothing to
//               do; the original Nintendo software: the four steps; anything else (another modification, an unknown kernel): refused.
//               With add-ons chosen (Engine/MethodEngine.cs AddonChoice: CCS Mod; CCS Nucleus direct or with its chooser; what opens
//               at power-on): each missing package (carried by the preparation image, pinned) is placed in hakchi's transfer folder by a
//               "method" step, and CCS Nucleus's start is set by "nstart", both after hakchi's files and before the kernel (so the kernel
//               stays last); hakchi itself installs the packages at the console's next normal start. On a console already prepared with
//               the pinned hakchi those are the only steps (no kernel, bootloader or system write); the console's hakchi packages and
//               transfer folder are read first (ccsprep mstate) and must be read the same at the confirmation. CCS Mod's CCS HOME package
//               (Engine/HomePackage: the one this build carries, or the caller's) follows in the same session, hput then huse (sent after
//               the image started, checked file by file on the console, then switched to), unless that exact package is already in use.
//               Preparation only adds; changing or removing add-ons is in Console Restore (MethodEngine). The console's own Auto-Shutdown
//               (Engine/MethodEngine.cs AutoShutdownSetting; Off by default the first time Classic Cart Studio sets up the console) is read
//               with the same state and, when the review shows a change, written by its own step ("ashut") before the kernel (an already
//               prepared console: after the others), then read back; the preparation image runs without the console's menu
//   4 confirm   a one-time confirmation for exactly this plan
//   5 steps     files, uboot, slot68, kernel, in hakchi's own order (the kernel last: until it is written the console starts its original
//               system); the first failure stops every later step; nothing is burned twice
//   6 verify    the console identified again: the hakchi kernel running state recorded, the original kernel in the spare slot
//   7 record    the preparation record keeps the pre-preparation snapshot and the exact state preparation left (bootloader, startup
//               software, spare slot, storage table): what Return to Original Software (ReturnEngine) requires before it changes anything
// A failure is never undone automatically; recovery is its own approved operation.
using CcsBackup.Device;
using CcsBackup.Ext4;
using CcsBackup.Library;
using CcsWorker.Shell;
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
    public sealed class PrepPlan
    {
        public string Hwid, ConsoleTag, State, Text, Digest, Nonce, Session; public DateTime ExpiresUtc;
        /// <summary>the add-ons chosen (null: hakchi only), the packages this preparation places (in the order hakchi installs them), CCS
        /// Nucleus's start ("DEFAULT CHOOSER HOME") when it is set, and the console's hakchi packages and transfer folder as the review read them</summary>
        public AddonChoice Addons; public List<string> Add = new List<string>(); public string StartLine; public MethodState MethodBefore;
        /// <summary>CCS HOME's package for the method (Engine/HomePackage): the archive the plan sends (its size and SHA-256 bound in the
        /// digest) and the copy in use it replaces ("absent": none); null when no HOME step is needed</summary>
        public HomeArchive Home; public string HomePrior; public EarlierPlan Earlier;
        /// <summary>the console's own Auto-Shutdown as the review read it and what the choice does there (its step "ashut" only with a change)</summary>
        public AutoShutdownSetting.Review AutoShutdown;
        /// <summary>the console's baseline (admitted) and the backup made in this session just before the plan, as the review saw them</summary>
        public BoundArchive BaselineArchive, CurrentArchive;
        public string CurrentBackup => CurrentArchive?.Path; public string CurrentSha256 => CurrentArchive?.Sha256; public string BaselineBackup => BaselineArchive?.Path; public string BaselineSha256 => BaselineArchive?.Sha256;
        public List<string> Steps = new List<string>(); public List<string> Notes = new List<string>(); public string Refusal;
        public JObj ToJson() => new JObj { { "console_tag", ConsoleTag }, { "state", State }, { "text", Text }, { "steps", Steps }, { "notes", Notes }, { "refusal", Refusal }, { "digest", Digest }, { "nonce", Nonce }, { "current_backup", CurrentBackup }, { "current_sha256", CurrentSha256 }, { "baseline_backup", BaselineBackup },
            { "addons", Addons?.ToJson() }, { "add", Add.Select(a => (object)new JObj { { "name", a }, { "sha256", Methods.Sha256(a) } }).ToList() }, { "start", StartLine }, { "console_state", MethodBefore?.ToJson() },
            { "home", Home == null ? null : Home.ToJson().Set("replaces", HomePrior) }, { "earlier_home", Earlier?.ToJson() }, { "auto_shutdown", AutoShutdown?.ToJson() },
            { "evidence", new List<object> { BaselineArchive?.ToJson(), CurrentArchive?.ToJson() } } };
    }

    public sealed class PrepOutcome { public string State, Problem; public List<string> Done = new List<string>(); public PrepPlan Plan; public string RecordFile; public bool Ok => State == "prepared" || State == "already-prepared" || State == "method-scheduled" || State == "home-placed" || State == "setting-set"; }

    public static class Preparation
    {
        public static readonly string[] Order = { "files", "uboot", "slot68", "kernel" };
        /// <summary>a console returned to its original software by Return to Original Software: Nintendo's kernel runs and the spare slot keeps
        /// a copy of that same kernel (Return leaves it there as a safety copy); prepared, and offered its add-ons, like an original console</summary>
        public static bool ReturnedToOriginal(ConsoleIdentity id, Classification cls) => cls != null && id != null && cls.ActiveIsStock && id.Slot68Valid
            && !string.IsNullOrEmpty(id.Slot68Md5) && string.Equals(id.Slot68Md5, id.ActiveMd5, StringComparison.OrdinalIgnoreCase);
        public const string PinnedHakchiVersion = "v1.0.4-126";
        /// <summary>the change record's list of the earlier CCS HOME versions removed (null: none placed), and how to put them back</summary>
        static List<object> EarlierRemoved(PrepPlan plan) => plan.Earlier == null ? null : plan.Earlier.Remove.Cast<object>().ToList();
        static string EarlierRestore(PrepPlan plan) => plan.Earlier == null || plan.Earlier.Remove.Count == 0 ? null : EarlierHome.RestoreText;

        public static string StepLabel(string s) => s == "files" ? global::CcsBackup.L10n.Msg.T("workbench.preparation.hakchi_s_files_on_the_data") : s == "uboot" ? global::CcsBackup.L10n.Msg.T("workbench.preparation.hakchi_s_bootloader_u_boot") : s == "slot68" ? global::CcsBackup.L10n.Msg.T("workbench.preparation.copy_of_the_original_nintendo_startup") : s.StartsWith("method:", StringComparison.Ordinal) || s == "nstart" || s == "ashut" ? MethodEngine.StepLabel(s)
            : HomeSteps.IsStep(s) ? HomePackage.StepLabel(s) : global::CcsBackup.L10n.Msg.T("workbench.preparation.hakchi_s_kernel_the_startup_software");

        /// <summary>Phases 1 to 3 (no write but the protective backup on the PC). admission: this console's baseline, for this session. home: the
        /// CCS HOME package CCS Mod gets (null: the one this build carries). addons: the add-ons to add (null or none: hakchi only); adding
        /// is done here, changing or removing add-ons is in Console Restore. scope: the caller's hold while the plan is worked out
        /// (Evidence.Hold): a backup the admission already checked under it is not read again here.</summary>
        public static (PrepPlan plan, PrepOutcome refused) Prepare(RecoveryConsole con, EngineContext ctx, AdmissionResult admission, AddonChoice addons = null, HomePackage home = null, Evidence.Hold scope = null)
        {
            var o = new PrepOutcome();
            if (con.Profile != SessionProfile.Prepare) { o.State = "refused"; o.Problem = global::CcsBackup.L10n.Msg.T("workbench.engine_shared.console_is_not_in_a_preparation"); return (null, o); }
            // the console's own Auto-Shutdown is chosen on the add-on pages, also when no add-on is
            var asdChoice = addons?.AutoShutdown ?? "default";
            if (Array.IndexOf(AutoShutdownSetting.Choices, asdChoice) < 0) { o.State = "refused"; o.Problem = global::CcsBackup.L10n.Msg.T("workbench.method_engine.auto_shutdown_choose"); return (null, o); }
            if (addons != null && !addons.Mod && addons.Nucleus == "none") addons = null;
            if (addons != null && addons.Problem() != null) { o.State = "refused"; o.Problem = addons.Problem(); return (null, o); }
            foreach (var pk in new[] { Methods.Mod, Methods.Nucleus, Methods.Chooser })
                if (addons != null && (pk == Methods.Mod ? addons.Mod : pk == Methods.Nucleus ? addons.Nucleus != "none" : addons.Nucleus == "chooser") && !Hex.IsHex(Methods.Sha256(pk), 64))
                { o.State = "refused"; o.Problem = global::CcsBackup.L10n.Msg.T("workbench.preparation.this_build_does_not_carry_s", "label", Methods.Label(pk)); return (null, o); }
            if (admission == null || !admission.Ok || admission.BaselinePath == null) { o.State = "refused"; o.Problem = global::CcsBackup.L10n.Msg.T("workbench.preparation.back_up_the_console_first_preparation"); return (null, o); }
            ConsoleIdentity id; List<PartitionEntry> parts;
            try { id = con.Identify(); parts = Support.CheckForBackup(id, ctx.RecoveryImageId, "preparation"); }
            catch (ConsoleRefusedException ex) { o.State = "refused"; o.Problem = ex.Message; return (null, o); }
            var model = id.Model;   // never null past CheckForBackup: the console's own board and region
            var lw = Support.HakchiLayout(id); if (lw != null) { o.State = "refused"; o.Problem = lw; return (null, o); }
            // 2b protect: the console as it is now, proved in this session (Engine/Continuity.cs): the first-time setup's backup carried into
            // it, then the newest backup compared part for part on the console; only when neither holds, one new backup (the same capture a
            // backup makes; a new file, never over another), after the person is told why when the caller asks
            Archive.Verification cur; BoundArchive curBound; string why = null, proofNote;
            if (!string.IsNullOrEmpty(id.Get("carry"))) ctx.Say("reuse", global::CcsBackup.L10n.Msg.T("workbench.preparation.reuse_checking"));
            var ev = Continuity.Claim(ctx.Settings, con, id, global::CcsBackup.L10n.Msg.T("workbench.preparation.role_carried"), ctx.Cancelled,
                (d, t) => ctx.Say("reuse", global::CcsBackup.L10n.Msg.T("workbench.preparation.reuse_verifying"), d, t), scope);
            if (ev != null && ev.Bound == null) why = ev.Why;
            if (ev == null || ev.Bound == null)
            {
                ctx.Say("match", global::CcsBackup.L10n.Msg.T("workbench.preparation.match_checking"));
                var m = Continuity.Match(ctx.Settings, con, id, parts, global::CcsBackup.L10n.Msg.T("workbench.preparation.role_matched"), ctx, scope);
                if (m.Bound != null) ev = m; else why = why == null ? m.Why : why + " " + m.Why;
            }
            string capturedPath = null;
            if (ev != null && ev.Bound != null)
            {
                cur = ev.Verification; curBound = ev.Bound;
                proofNote = global::CcsBackup.L10n.Msg.T(ev.Bound.Proof == "carried" ? "workbench.preparation.note_carried" : "workbench.preparation.note_matched");
            }
            else
            {
                if (ctx.Cancelled()) { o.State = "canceled"; o.Problem = global::CcsBackup.L10n.Msg.T("workbench.engine_shared.nothing_was_changed_3"); return (null, o); }
                if (ctx.AskSafety != null && !ctx.AskSafety(why)) { o.State = "canceled"; o.Problem = global::CcsBackup.L10n.Msg.T("workbench.engine_shared.nothing_was_changed_3"); return (null, o); }
                ctx.Say("protect", global::CcsBackup.L10n.Msg.T("workbench.preparation.safety_backup"));
                var cap = CaptureEngine.Run(con, ctx);
                if (!cap.Ok || cap.Verification == null || !cap.Verification.Ok) { o.State = "stopped"; o.Problem = global::CcsBackup.L10n.Msg.T("workbench.preparation.backup_of_the_console_as_it", "problem", cap.Problem ?? cap.State); return (null, o); }
                cur = cap.Verification; capturedPath = cap.PrimaryPath;
                curBound = BoundArchive.From(global::CcsBackup.L10n.Msg.T("workbench.preparation.backup_made_just_now_before_preparing"), cap.PrimaryPath, cur, con.SessionId);
                proofNote = global::CcsBackup.L10n.Msg.T("workbench.preparation.note_new_backup", "why", why ?? "").Trim();
            }
            if (!ConsoleIdentity.SameConsole(cur.Hwid, id.Hwid) || cur.Simulated != con.Simulated || !cur.RestoreReady || cur.Model != model) { o.State = "refused"; o.Problem = global::CcsBackup.L10n.Msg.T("workbench.preparation.backup_made_for_this_preparation_is"); return (null, o); }
            // the baseline: verified again here, unless it is the very backup just checked (a first-time setup's first backup is both)
            var bv = capturedPath == null && string.Equals(admission.BaselinePath, curBound.Path, StringComparison.OrdinalIgnoreCase) ? cur : scope != null ? scope.Verify(admission.BaselinePath, ctx.Cancelled) : Archive.Verifier.VerifyFile(admission.BaselinePath, null, ctx.Cancelled);
            if (!bv.Ok || !ConsoleIdentity.SameConsole(bv.Hwid, id.Hwid) || bv.Simulated != con.Simulated || !bv.RecoveryBaseline) { o.State = "refused"; o.Problem = global::CcsBackup.L10n.Msg.T("workbench.preparation.console_s_baseline_backup_no_longer"); return (null, o); }
            if (bv.Model != model) { o.State = "refused"; o.Problem = global::CcsBackup.L10n.Msg.T("workbench.preparation.console_s_baseline_backup_is_of", "name", bv.Model?.Name ?? global::CcsBackup.L10n.Msg.T("workbench.engine_shared.console_this_version_does_not_support"), "name_2", model.Name); return (null, o); }
            var p = new PrepPlan { Hwid = id.Hwid, ConsoleTag = id.ShortTag, Session = con.SessionId,
                CurrentArchive = curBound, BaselineArchive = BoundArchive.From(global::CcsBackup.L10n.Msg.T("workbench.preparation.baseline_backup"), admission.BaselinePath, bv) };
            var cls = Support.Classify(id);
            p.Notes.Add(proofNote);
            var inv = HakchiFiles(curBound.Path);
            // a console returned to its original software by Return to Original Software: Nintendo's kernel runs and the spare slot keeps a
            // copy of that same kernel (Return leaves it as a safety copy), no hakchi files: prepared like an original console, the copy kept
            bool returned = ReturnedToOriginal(id, cls) && inv == null;
            if (cls.ActiveIsStock && (!id.Slot68Valid || returned) && inv == null)
            {
                p.State = "original"; p.Text = global::CcsBackup.L10n.Msg.T("workbench.preparation.original_nintendo_software_classic_cart_studio"); p.Steps.AddRange(Order);
                if (returned) p.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.preparation.console_s_spare_startup_slot_already"));
            }
            else if (!cls.ActiveIsStock && cls.OriginalSource == "slot68" && inv == PinnedHakchiVersion && id.ActiveHakchiEntries > 0)
            { p.State = "already"; p.Text = global::CcsBackup.L10n.Msg.T("workbench.preparation.already_prepared_with_hakchi2_ce_3", "inv", inv); }
            else
            {
                p.State = "unsupported"; p.Refusal = cls.ActiveIsStock && (id.Slot68Valid || inv != null)
                    ? global::CcsBackup.L10n.Msg.T("workbench.preparation.this_console_has_leftovers_of_an", "slot68_valid", (id.Slot68Valid ? "yes" : "no"))
                    : global::CcsBackup.L10n.Msg.T("workbench.preparation.this_console_s_startup_software_was", "inv", inv ?? global::CcsBackup.L10n.Msg.T("workbench.preparation.unknown_version"));
            }
            if (p.State == "original") p.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.preparation.this_changes_the_console_s_startup", "stock_games", model.StockGames.ToString()));
            if (addons != null && p.Refusal == null)
            {
                // the add-ons: the console's hakchi packages and transfer folder as they are now (read only), then each missing package placed
                // (before the kernel, after hakchi's files, so the kernel stays last), CCS Nucleus's start, and CCS HOME's package for CCS Mod
                p.Addons = addons;
                var ms = con.PrepState();
                if (!ms.Ok) { o.State = "refused"; o.Problem = global::CcsBackup.L10n.Msg.T("workbench.preparation.console_s_hakchi_packages_could_not", "problem", ms.Problem); return (null, o); }
                p.MethodBefore = ms;
                var have = AddonChoice.FromState(ms);
                if (have.Mod && !addons.Mod || have.Nucleus == "chooser" && addons.Nucleus != "chooser" || have.Nucleus == "direct" && addons.Nucleus == "none")
                    p.Refusal = global::CcsBackup.L10n.Msg.T("workbench.preparation.this_console_already_has_add_ons");
                else
                {
                    if (addons.Mod && !have.Mod) p.Add.Add(Methods.Mod);
                    if (addons.Nucleus != "none" && have.Nucleus == "none") p.Add.Add(Methods.Nucleus);
                    if (addons.Nucleus == "chooser" && have.Nucleus != "chooser") p.Add.Add(Methods.Chooser);
                    var mine = p.Add.ToDictionary(Methods.Waiting, Methods.Sha256, StringComparer.Ordinal);
                    var wp = MethodEngine.WaitingProblem(ms, mine);
                    if (wp != null) p.Refusal = global::CcsBackup.L10n.Msg.T("workbench.preparation.adding_the_add_ons_is_refused", "value", wp);
                    else
                    {
                        var steps = p.Add.Select(a2 => "method:" + a2).ToList();
                        if (addons.Nucleus != "none" && ms.Start != addons.StartLine) { p.StartLine = addons.StartLine; steps.Add("nstart"); }
                        if (p.State == "original") p.Steps.InsertRange(p.Steps.IndexOf("kernel"), steps); else p.Steps.AddRange(steps);
                        if (p.State == "already" && steps.Count > 0)
                            p.Text = global::CcsBackup.L10n.Msg.T("workbench.preparation.already_prepared_with_hakchi2_ce_3_9_3", "add", (p.Add.Count > 0 ? "yes" : "no"), "inv", inv, "list", (p.Add.Count > 0) ? (object)(string.Join(" and ", p.Add.Select(Methods.Label))) : null);
                        if (p.Add.Count > 0) p.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.preparation.s_packages_are_placed_in_hakchi", "list", string.Join(" and ", p.Add.Select(Methods.Label)), "count", p.Add.Count));
                        p.Notes.Add(addons.StartText);
                    }
                }
                // CCS HOME's package, which CCS Mod provides: sent in this same session (after the add-ons' packages, the kernel still last)
                if (p.Refusal == null && addons.Mod)
                {
                    HomeSteps.Decision hd;
                    try { hd = HomeSteps.Plan(home ?? HomePackage.Embedded(HomePackage.ModLayout), ms, id.Hwid, id.Model?.Id ?? StorageSpec.NesModel); }
                    catch (HomePackageException ex) { hd = new HomeSteps.Decision { Refusal = global::CcsBackup.L10n.Msg.T("workbench.engine_shared.ccs_home_s_package_cannot_be", "error", ex.Message) }; }
                    if (hd.Refusal != null) p.Refusal = hd.Refusal;
                    else if (hd.Steps.Count > 0)
                    {
                        p.Home = hd.Archive; p.HomePrior = hd.Prior;
                        // the earlier versions the setting keeps stay; the others go right after the switch, each checked again on the console
                        var hsteps = hd.Steps.ToList();
                        p.Earlier = EarlierHome.Decide(EarlierHome.FromState(ms), hd.Archive.Copy, hd.Prior == "absent" ? null : hd.Prior, ctx.Settings?.EarlierHomeKeep ?? StorageSpec.EarlierKeep(null));
                        if (p.Earlier != null) { hsteps.AddRange(p.Earlier.Remove.Select(c => "hdrop:" + c)); p.Notes.Add(MethodEngine.EarlierNote(p.Earlier)); }
                        if (p.State == "original") p.Steps.InsertRange(p.Steps.IndexOf("kernel"), hsteps); else p.Steps.AddRange(hsteps);
                        if (p.State == "already" && p.Add.Count == 0 && p.StartLine == null) p.Text = global::CcsBackup.L10n.Msg.T("workbench.preparation.already_prepared_with_hakchi2_ce_3_9_3_hakchi_with", "inv", inv);
                        p.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.preparation.it_writes_files_on_the_data", "text", hd.Text));
                    }
                    else if (hd.Text != null) p.Notes.Add(hd.Text);
                }
                if (p.Refusal != null) p.Steps.Clear();
            }
            if (p.Refusal == null)
            {
                // the console's own Auto-Shutdown, read with the same state (read only); written only when the review shows a change, by its own
                // step: before the kernel (which stays last), or after the others on a console already prepared
                var ms = p.MethodBefore ?? con.PrepState();
                var asd = AutoShutdownSetting.Of(ms.Ok ? ms : null, model.Id, asdChoice);
                if (asd.Refusal != null) { o.State = "refused"; o.Problem = asd.Refusal; return (null, o); }
                p.AutoShutdown = asd;
                if (asd.Change != null)
                {
                    p.MethodBefore = ms;
                    if (p.State == "original") p.Steps.Insert(p.Steps.IndexOf("kernel"), "ashut"); else p.Steps.Add("ashut");
                    p.Notes.Add(asd.Text);
                    p.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.method_engine.auto_shutdown_where", "file", AutoShutdownSetting.FilePath, "record", AutoShutdownSetting.RecordPath, "flag", asd.Flag ? "yes" : "no", "save", MenuSave.Path));
                }
                if (asd.LastingText != null) p.Notes.Add(asd.LastingText);
            }
            p.Nonce = Hex.Of(Guid.NewGuid().ToByteArray()); p.ExpiresUtc = DateTime.UtcNow + RestoreEngine.ConfirmWindow;
            p.Digest = DigestOf(p);
            return (p, null);
        }

        static string DigestOf(PrepPlan p)
        {
            using (var h = SHA256.Create()) return Hex.Of(h.ComputeHash(Encoding.UTF8.GetBytes("ccs-prepare-plan/8\n" + (p.AutoShutdown?.DigestLine ?? "-") + "\n" + ConsoleIdentity.NormalizeHwid(p.Hwid) + "\n" + p.State + "\n" + string.Join(",", p.Steps) + "\n" + p.CurrentArchive?.DigestLine() + "\n" + p.Session + "\n" + p.BaselineArchive?.DigestLine() + "\n" +
                    (p.Addons == null ? "-" : Json.Write(p.Addons.ToJson())) + string.Join(",", p.Add.Select(a => a + " " + Methods.Sha256(a))) + " " + (p.MethodBefore?.Digest() ?? "-") + "\n" + (p.Home?.DigestLine() ?? "-") + " " + (p.HomePrior ?? "-") + "\nstart=" + (p.StartLine ?? "-") + "\n" + p.Nonce)));
        }

        /// <summary>hakchi's version from a backup's captured data storage (null when hakchi's files are not there)</summary>
        public static string HakchiFiles(string backup)
        {
            try
            {
                using (var z = Archive.ZipReader.Open(backup, Archive.BackupFormat.Allowed))
                {
                    var m = Library.History.Peek(backup); var dev = (m?.O("layout")?.A("partitions") ?? new List<object>()).OfType<Dictionary<string, object>>().FirstOrDefault(x => x.S("label") == "data" || x.S("label") == "rootfs_data")?.S("device");
                    var e = dev == null ? null : z.Find("restore/" + dev + ".img"); if (e == null || e.Method != 0) return null;
                    var fs = new Ext4Reader(z.StoredWindow(e));
                    var d = fs.Lookup("/hakchi/rootfs/etc/preinit.d/b0000_defines"); if (d == null) return fs.Lookup("/hakchi") != null ? "unknown" : null;
                    var t = Encoding.UTF8.GetString(fs.ReadAll(d.Value, 100000));
                    var mm = Regex.Match(t, "hakchiVersion='([^']{1,40})'"); return mm.Success ? mm.Groups[1].Value : "unknown";
                }
            }
            catch (Exception) { return null; }
        }

        /// <summary>use: the console worker's admission check (Admission.Use with this session's capture); it runs under the evidence hold,
        /// after every plan check, so a refused confirmation never uses up the admission. Every check that can refuse runs before the
        /// confirmation is used up and before the first step.</summary>
        public static PrepOutcome Execute(RecoveryConsole con, PrepPlan plan, string digest, string nonce, EngineContext ctx, Func<AdmissionResult> use = null)
            => Execute(con, plan, digest, nonce, ctx, use == null ? (Func<Evidence.Hold, AdmissionResult>)null : _ => use());

        /// <summary>the same; use gets the hold that keeps the plan's backups open, so its check of a backup the plan's own check has just
        /// read completely uses that one reading (Evidence.Hold.Verify): each backup file is read completely once at the confirmation,
        /// and every comparison of the plan and of the admission is still made.</summary>
        public static PrepOutcome Execute(RecoveryConsole con, PrepPlan plan, string digest, string nonce, EngineContext ctx, Func<Evidence.Hold, AdmissionResult> use) => Execute(con, plan, digest, nonce, ctx, use, null);

        /// <summary>the same; planHold: the hold that has kept the plan's backups open since the plan checked them, in this session
        /// (WorkerHost.Prepare keeps it from the admission to here). When it still keeps every backup the plan names open and each is
        /// still the same file (Evidence.Hold.Intact: by its handle and its path), their one complete check stands and every comparison
        /// is made again from it; otherwise, or without it, each is opened and read completely again here.</summary>
        public static PrepOutcome Execute(RecoveryConsole con, PrepPlan plan, string digest, string nonce, EngineContext ctx, Func<Evidence.Hold, AdmissionResult> use, Evidence.Hold planHold)
        {
            var o = new PrepOutcome { Plan = plan };
            PrepOutcome Refuse(string why) { o.State = "refused"; o.Problem = why; return o; }
            if (plan == null || plan.Refusal != null) return Refuse(plan?.Refusal ?? global::CcsBackup.L10n.Msg.T("workbench.engine_shared.no_plan"));
            if (digest != plan.Digest || nonce != plan.Nonce || plan.Nonce == null || DigestOf(plan) != plan.Digest) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.preparation.confirmation_does_not_match_the_reviewed"));
            if (con.SessionId != plan.Session || plan.CurrentArchive?.Session != plan.Session) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.preparation.console_was_connected_again_after_the"));
            if (DateTime.UtcNow > plan.ExpiresUtc) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.preparation.confirmation_is_more_than_10_minutes"));
            if (plan.State == "already" && plan.Steps.Count == 0) { plan.Nonce = null; o.State = "already-prepared"; return o; }
            var id = con.Identify();
            if (!ConsoleIdentity.SameConsole(id.Hwid, plan.Hwid)) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.different_console_is_connected_now_nothing"));
            if (plan.CurrentArchive?.Proof == "carried" && id.Get("carry") != plan.CurrentArchive.ProofRef) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.continuity.carry_lost"));
            var named = new[] { plan.BaselineBackup, plan.CurrentBackup }.Where(x => x != null).ToArray();
            bool carried = planHold != null && named.All(planHold.Holds);
            if (carried) { var lapse = planHold.Intact(); if (lapse != null) carried = false; }
            using (var own = carried ? null : Evidence.Hold.Open(plan.BaselineBackup, plan.CurrentBackup))
            {
                var hold = own ?? planHold;
                if (hold.Problem != null) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.preparation.backup_the_preparation_relies_on_cannot", "problem", hold.Problem));
                // a check that reads nothing is not said as one (each file still kept open since its one complete check)
                bool reads = named.Any(x => !hold.Verified(x));
                var checking = global::CcsBackup.L10n.Msg.T(reads ? "workbench.preparation.checking_the_backups_again" : "workbench.preparation.backups_still_held");
                ctx.Say("validate", checking);
                // the amounts: each held file is read twice by its one check (its parts, then the whole file)
                long all = 2 * hold.Bytes, before = 0;
                Action<long, long> read = (d, t) => ctx.Say("validate", checking, Math.Min(all, before + d), all);
                var why = Evidence.Recheck(plan.BaselineArchive, plan.Hwid, con.Simulated, null, ctx.Cancelled, out _, hold, read);
                if (why == null) { before = hold.Passes > 0 ? all / 2 : 0; why = Evidence.Recheck(plan.CurrentArchive, plan.Hwid, con.Simulated, con.SessionId, ctx.Cancelled, out _, hold, read); }
                if (why != null) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.preparation.nothing_was_changed_review_the_preparation", "why", why));
                if (plan.MethodBefore != null && (plan.Add.Count > 0 || plan.Home != null || plan.StartLine != null || plan.AutoShutdown?.Change != null))
                {
                    var ms = con.PrepState();
                    if (ms.Ok && ms.Digest() != plan.MethodBefore.Digest() && ms.Digest(false) == plan.MethodBefore.Digest(false)) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.method_engine.auto_shutdown_changed_since_review"));
                    if (!ms.Ok || ms.Digest() != plan.MethodBefore?.Digest()) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.preparation.console_s_hakchi_packages_ccs_home", "form", (ms.Ok ? "yes" : "no"), "problem", !(ms.Ok) ? (object)(ms.Problem) : null));
                }
                if (use == null) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.preparation.preparation_s_backup_admission_was_not"));
                var adm = use(hold);
                if (adm == null || !adm.Ok) return Refuse(adm?.Text ?? global::CcsBackup.L10n.Msg.T("workbench.preparation.backup_admission_was_refused_nothing_was"));
                Record rec;
                try
                {
                    rec = Record.Start(ctx.Settings.RecordsFolder, Guid.NewGuid().ToString("N").Substring(0, 12), "prepare", new JObj
                    {
                        { "plan", plan.ToJson() }, { "console_tag", plan.ConsoleTag }, { "simulated", con.Simulated },
                        { "before", new JObj { { "snapshot", plan.CurrentBackup }, { "snapshot_sha256", plan.CurrentSha256 }, { "snapshot_proof", plan.CurrentArchive?.Proof ?? "session-capture" }, { "baseline", plan.BaselineBackup }, { "baseline_sha256", plan.BaselineSha256 }, { "parttable", id.Get("parttable") }, { "active_md5", id.ActiveMd5 }, { "slot68_md5", id.Slot68Valid ? id.Slot68Md5 : null } } },
                    });
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return Refuse(global::CcsBackup.L10n.Msg.T("workbench.preparation.preparation_s_record_could_not_be", "records_folder", ctx.Settings.RecordsFolder, "error", ex.Message)); }
                plan.Nonce = null;   // used up only now
                return ExecuteHeld(con, plan, ctx, o, rec);
            }
        }

        static PrepOutcome ExecuteHeld(RecoveryConsole con, PrepPlan plan, EngineContext ctx, PrepOutcome o, Record rec)
        {
            o.RecordFile = rec.File; var phases = new List<object>();
            var auth = new WriteAuthority(plan.Digest, plan.Hwid, plan.Steps.Select(x => x.StartsWith("method:", StringComparison.Ordinal) ? "method" : HomeSteps.Target(x)).Distinct().ToArray(), () => con.Simulated || CcsBackup.Gate.PreparationWrites, CcsBackup.Gate.PreparationText); string ubootMd5 = null;
            rec.State("writing"); con.Card("writing");
            foreach (var s in plan.Steps)
            {
                if (ctx.Cancelled()) { rec.State("stopped", global::CcsBackup.L10n.Msg.T("workbench.preparation.canceled_between_steps")); o.State = "stopped"; o.Problem = global::CcsBackup.L10n.Msg.T("workbench.preparation.canceled_steps_done_the_console_s", "done", (o.Done.Count == 0 ? "yes" : "no"), "list", !(o.Done.Count == 0) ? (object)(string.Join(", ", o.Done)) : null); return o; }
                ctx.Say("prepare", global::CcsBackup.L10n.Msg.T("workbench.preparation.preparing_do_not_unplug_the_console", "step_label", StepLabel(s)));
                phases.Add(new JObj { { "step", s }, { "state", "began" }, { "at", Record.Now() } }); rec.Set("phases", phases).Save();
                WriteResult r;
                try { r = s.StartsWith("method:", StringComparison.Ordinal) ? con.PrepStep("method", auth, new[] { s.Substring(7), Methods.Sha256(s.Substring(7)) }) : s == "nstart" ? con.PrepStep("nstart", auth, plan.StartLine.Split(' ')) : s == "ashut" ? con.PrepStep("ashut", auth, plan.AutoShutdown.StepArgs, plan.AutoShutdown.StepInput) : HomeSteps.IsStep(s) ? HomeSteps.Run(con, auth, s, plan.Home, plan.HomePrior) : con.PrepStep(s, auth); }
                catch (GateClosedException ex) { rec.State("refused", ex.Message); o.State = "refused"; o.Problem = ex.Message; return o; }
                phases.Add(new JObj { { "step", s }, { "state", r.Ok ? (r.Line != null && r.Line.Contains(" ok already ") ? "already-there" : "done-and-read-back") : "failed" }, { "detail", r.Line ?? r.Problem }, { "at", Record.Now() } }); rec.Set("phases", phases).Save();
                ctx.At("prepare-" + s);
                if (!r.Ok)
                {
                    rec.State("stopped", r.Problem); con.Card("stopped"); o.State = "stopped";
                    o.Problem = global::CcsBackup.L10n.Msg.T("workbench.preparation.preparing_stopped_at_nothing_more_was", "form", (o.Done.Count == 0 ? "yes" : "no") + "_" + (s == "hput" || s == "huse" ? "yes" : "no"), "step_label", StepLabel(s), "problem", global::CcsBackup.L10n.Msg.Reason(r.Problem), "list", !(o.Done.Count == 0) ? (object)(string.Join(", ", o.Done.Select(StepLabel))) : null);
                    if (s == "ashut" && AutoShutdownSetting.MaybeOpen(r, plan.AutoShutdown)) o.Problem += " " + global::CcsBackup.L10n.Msg.T("workbench.method_engine.auto_shutdown_menu_save_next");
                    return o;
                }
                if (s.StartsWith("method:", StringComparison.Ordinal) && !MethodEngine.Answer(r, "method", Methods.Sha256(s.Substring(7))) || s == "nstart" && !MethodEngine.StartAnswer(r, plan.StartLine) || s == "ashut" && !AutoShutdownSetting.Answer(r, plan.AutoShutdown) || HomeSteps.IsStep(s) && !HomeSteps.Answer(r, s, plan.Home))
                {
                    rec.State("stopped", global::CcsBackup.L10n.Msg.T("workbench.preparation.step_reads_back_as", "value", global::CcsBackup.L10n.Msg.Reason(r.Line))); con.Card("stopped"); o.State = "stopped";
                    o.Problem = global::CcsBackup.L10n.Msg.T("workbench.preparation.preparing_stopped_at_the_console_reports", "step_label", StepLabel(s), "value", global::CcsBackup.L10n.Msg.Reason(r.Line));
                    if (s == "ashut" && AutoShutdownSetting.MaybeOpen(r, plan.AutoShutdown)) o.Problem += " " + global::CcsBackup.L10n.Msg.T("workbench.method_engine.auto_shutdown_menu_save_next");
                    return o;
                }
                o.Done.Add(s); if (s == "uboot") { var mm = Regex.Match(r.Line ?? "", "^result uboot ok ([0-9a-f]{32})"); ubootMd5 = mm.Success ? mm.Groups[1].Value : null; }
            }
            ctx.Say("verify", global::CcsBackup.L10n.Msg.T("workbench.preparation.reading_back"));   // every step is done and was read back by itself: now the console as a whole
            JObj method = null, home = null, asd = null;
            if (plan.Add.Count > 0 || plan.Home != null || plan.StartLine != null || plan.AutoShutdown?.Change != null)
            {
                var ms = con.PrepState();
                if (plan.Add.Count > 0 && (!ms.Ok || !plan.Add.All(a => ms.Waiting.TryGetValue(Methods.Waiting(a), out var ws) && ws == Methods.Sha256(a)))) { rec.State("stopped", global::CcsBackup.L10n.Msg.T("workbench.preparation.package_does_not_read_back_in")); o.State = "stopped"; o.Problem = global::CcsBackup.L10n.Msg.T("workbench.preparation.every_step_reported_success_but_does", "list", string.Join(" and ", plan.Add.Select(Methods.Label))); return o; }
                if (plan.Earlier != null && plan.Earlier.Remove.Any(c => ms.HomeCopies.ContainsKey(c))) { rec.State("stopped", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.earlier_ccs_home_copy_still_reads")); o.State = "stopped"; o.Problem = global::CcsBackup.L10n.Msg.T("workbench.engine_shared.every_step_reported_success_but_an"); return o; }
                if (plan.Home != null && !HomeSteps.InUse(ms, plan.Home)) { rec.State("stopped", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.ccs_home_s_package_does_not")); o.State = "stopped"; o.Problem = global::CcsBackup.L10n.Msg.T("workbench.preparation.every_step_reported_success_but_the"); return o; }
                if (plan.StartLine != null && ms.Start != plan.StartLine) { rec.State("stopped", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.ccs_nucleus_s_start_does_not")); o.State = "stopped"; o.Problem = global::CcsBackup.L10n.Msg.T("workbench.preparation.every_step_reported_success_but_ccs"); return o; }
                if (plan.AutoShutdown?.Change != null && !AutoShutdownSetting.ReadsBack(ms, plan.AutoShutdown)) { rec.State("stopped", global::CcsBackup.L10n.Msg.T("workbench.method_engine.auto_shutdown_does_not_read_back")); o.State = "stopped"; o.Problem = global::CcsBackup.L10n.Msg.T("workbench.method_engine.auto_shutdown_not_read_back"); return o; }
                if (plan.AutoShutdown?.Change != null) asd = AutoShutdownSetting.RecordOf(plan.AutoShutdown, ms);
                if (plan.Add.Count > 0 || plan.StartLine != null) method = new JObj { { "addons", plan.Addons.ToJson() }, { "add", plan.Add.Select(a => (object)new JObj { { "name", a }, { "sha256", Methods.Sha256(a) } }).ToList() }, { "start", plan.StartLine }, { "state", plan.Add.Count > 0 ? global::CcsBackup.L10n.Msg.T("workbench.preparation.waiting_for_the_next_start_hakchi") : "set" } };
                if (plan.Home != null) home = plan.Home.ToJson().Set("replaced", plan.HomePrior).Set("state", "in use");
                if (plan.State == "already")
                {   // only the method, the HOME and/or the console's Auto-Shutdown: this console's preparation record (the way back) stays the earlier one
                    var st = method != null ? "method-scheduled" : home != null ? "home-placed" : "setting-set";
                    rec.Set("after", new JObj { { "method", method }, { "home", home }, { "earlier_home_removed", EarlierRemoved(plan) }, { "earlier_home_restore", EarlierRestore(plan) }, { "auto_shutdown", asd } }); rec.State(st); con.Card("done"); o.State = st; return o;
                }
            }
            var after = con.Identify();
            bool ok = ConsoleIdentity.SameConsole(after.Hwid, plan.Hwid) && after.Slot68Valid && KnownKernels.IsStockFor(after.Model, after.Region, after.Slot68Md5) && after.ActiveHakchiEntries > 0;
            if (!ok) { rec.State("stopped", global::CcsBackup.L10n.Msg.T("workbench.preparation.console_does_not_read_back_as")); o.State = "stopped"; o.Problem = global::CcsBackup.L10n.Msg.T("workbench.preparation.every_step_reported_success_but_the_console_does"); return o; }
            // the exact state this preparation left: what the way back (ReturnEngine) must find before it changes anything
            rec.Set("after", new JObj { { "parttable", after.Get("parttable") }, { "active_md5", after.ActiveMd5 }, { "slot68_md5", after.Slot68Md5 }, { "boot1_md5", ubootMd5 ?? con.Digest("boot1").md5 }, { "active_hakchi_entries", (long)after.ActiveHakchiEntries }, { "method", method }, { "home", home }, { "earlier_home_removed", EarlierRemoved(plan) }, { "earlier_home_restore", EarlierRestore(plan) }, { "auto_shutdown", asd } });
            rec.State("prepared"); con.Card("done"); o.State = "prepared"; return o;
        }
    }
}
