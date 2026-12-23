// Classic Cart Studio console backup and restore engine. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// Opening a recovery session.
//   Images     the Classic Cart Studio recovery images (tools/console-backup/ram/build_images.py: ccs-backup, ccs-restore, ccs-prepare),
//              embedded in this assembly and loaded from memory (RamImage.FromSource): nothing is extracted to disk to use them.
//   Refusal    the boundaries a real console's session of a kind needs (Gate): ConsoleSessions, and for every kind but the backup image
//              (Back Up Console, the Console Browser check-up) its own write boundary as well. In this version ConsoleSessions is open and
//              every write boundary is closed, so only backup-image sessions open; the window asks the same function before it starts a
//              task (KindOf: the worker request's kind).
//   OpenReal   Refusal first, before any USB device is listed or opened. Then: exactly one console in
//              FEL mode, the image loaded into its RAM by the first-party FEL loader (CcsConsole.RamBoot, Hakchi2 CE's memboot sequence),
//              the clovershell link the image starts (the same USB identity and Windows driver as FEL), and the image's own id checked.
//              The physical step (USB in with POWER off, hold RESET, POWER on, hold about 5 s) is the owner's; nothing here can do it.
//              A console whose boot ROM shows its USB update mode instead (the same USB identity, other endpoints) is asked to switch to
//              FEL inside this same task (CcsConsole.RamBoot.FelEntry: bounded, canceled with the task, the same single console); when
//              that does not work, the refusal says why and that the physical step is needed again (SendImage).
//   AwaitEntry  OpenReal's first step (December 21, 2026): the console's USB identity is also the link of a console program already
//              running in its memory (a backup image left running, for example), which is neither FEL nor the update mode. The step waits
//              (bounded, canceled with the task) for one console in FEL or the update mode and looks at the device only to read its
//              endpoints. A console program found there is identified read only; when it is this request's own image it is used as it is
//              (nothing is sent again); when it is this PC's backup image on the console this request is for, it is asked once to restart
//              into the console's own system (ccsbr finish: nothing on the console is written); anything else gets no command, only the
//              person's way out (unplug the USB cable, then start in recovery mode). The image is then sent once, as before.
//   OpenHandoff  Back Up Console's automatic start: the backup image was already sent to the console in its normal mode by hakchi's own
//              memory boot (the console worker's backup-entry, WorkerHostEntry.cs); no FEL step. The clovershell link the image starts and the
//              image's own id checked, as OpenReal.
//   OpenSimulated   a SimulatedConsole folder "loaded" with the same image id and profile.
using CcsBackup.Library;
using CcsConsole.RamBoot;
using CcsConsole.Usb;
using CcsWorker.Shell;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace CcsBackup.Device
{
    public enum ImageKind { Backup, Restore, Prepare, Return, Rescue, Files, Method, Firmware, Community }   // Return, Method and Community: the preparation image (its ccsprep has the return and method steps, ccscomm the community steps), each under its own boundary; Rescue: ccs-rescue (ccsrescue)

    public static class RecoveryImages
    {
        public static string Variant(ImageKind k) => k == ImageKind.Backup ? "ccs-backup" : k == ImageKind.Restore ? "ccs-restore" : k == ImageKind.Rescue ? "ccs-rescue" : k == ImageKind.Files ? "ccs-files" : "ccs-prepare";
        public static SessionProfile ProfileOf(ImageKind k) => k == ImageKind.Backup ? SessionProfile.Backup : k == ImageKind.Restore ? SessionProfile.Restore : k == ImageKind.Rescue ? SessionProfile.Rescue : k == ImageKind.Files ? SessionProfile.Files : SessionProfile.Prepare;

        /// <summary>the profile of the console program that reported this image id (the image of this build it is: the backup image is a
        /// backup session, the preparation image a preparation session, and so on); null for an id this build does not carry</summary>
        public static SessionProfile? ProfileOfImage(string image)
        {
            if (string.IsNullOrEmpty(image)) return null;
            foreach (var k in new[] { ImageKind.Backup, ImageKind.Restore, ImageKind.Prepare, ImageKind.Rescue, ImageKind.Files })
                if (Embedded(k) && IdOf(k).id == image) return ProfileOf(k);
            return null;
        }

        /// <summary>every console program comes from this shared engine's own resources (the same bytes in the standalone Workbench and in
        /// Classic Cart Studio); nothing is read from a host or from disk</summary>
        static byte[] Resource(string name)
        {
            var asm = typeof(RecoveryImages).Assembly;
            using (var s = asm.GetManifestResourceStream(name)) { if (s != null) { var m = new MemoryStream(); s.CopyTo(m); return m.ToArray(); } }
            return null;
        }
        public static bool Embedded(ImageKind k) => Resource("ram/" + Variant(k) + "/MANIFEST.json") != null;

        public static RamImage Load(ImageKind k)
        {
            var v = Variant(k);
            if (!Embedded(k)) throw new RamImageException(global::CcsBackup.L10n.Msg.T("workbench.sessions.console_program_is_not_part_of", "value", v));
            var img = RamImage.FromSource("embedded " + v, n => Resource("ram/" + v + "/" + n));
            if (img.Variant != v) throw new RamImageException(global::CcsBackup.L10n.Msg.T("workbench.sessions.embedded_console_program_is_not", "value", v));
            return img;
        }

        /// <summary>the SHA-256 of an install-method package (ccs-mod, ccs-nucleus) the preparation image carries (its MANIFEST.json
        /// "methods"; build_images.py pins them); null when this build's image does not carry it</summary>
        public static string MethodSha(string package)
        {
            if (!Engine.Methods.IsPackage(package)) return null;
            var b = Resource("ram/ccs-prepare/MANIFEST.json"); if (b == null) return null;
            var s = Json.Parse(Encoding.UTF8.GetString(b)).O("methods")?.O(package)?.S("sha256");
            return Hex.IsHex(s, 64) ? s : null;
        }

        /// <summary>a file of the release-built CCS HOME package this build carries (ram/ccs-home/: tools/console-nucleus/build_home_package.py;
        /// Engine/HomePackage checks each against its layout's MANIFEST.json; sample.json lists HOME Designer's preview-only sample games, which
        /// no layout names, so they are never sent to a console); null when this build does not carry it</summary>
        public static byte[] HomeResource(string name) => System.Text.RegularExpressions.Regex.IsMatch(name ?? "", "^((mod|nucleus)\\.MANIFEST\\.json|[0-9a-f]{64}\\.blob|HOME\\.json|sample\\.json)$") ? Resource("ram/ccs-home/" + name) : null;

        /// <summary>the image file itself (its own bytes, not padded for FEL), after every check Load makes: Back Up Console's automatic start
        /// sends exactly these bytes to hakchi's memory boot on the console (sntool checks them there, kexec loads them)</summary>
        public static (byte[] bytes, string sha256) ImageFile(ImageKind k)
        {
            var img = Load(k); var v = Variant(k);
            var name = Json.Parse(Encoding.UTF8.GetString(Resource("ram/" + v + "/MANIFEST.json"))).S("image");
            var raw = name == null ? null : Resource("ram/" + v + "/" + name);
            if (raw == null || RamImage.Sha256(raw) != img.ImageSha256) throw new RamImageException(global::CcsBackup.L10n.Msg.T("workbench.sessions.embedded_console_program_is_not", "value", v));
            return (raw, img.ImageSha256);
        }

        /// <summary>the console helper and static loader of the pinned Hakchi2 CE 3.9.3 package (tools/arm/detached-fallback, GPL-3.0;
        /// tools/arm/kexec.static, kexec-tools 2.0.15, GPL-2.0), which its Tasks/MembootTasks.cs Memboot puts beside the image for the online
        /// memory boot; build_images.py carries them unchanged beside the backup image</summary>
        public const string EntryHelperSha256 = "c6d3d498fa400f1dc0f0ab021d1465347f5b9d9756c95a3b37c68363f644ed2f", EntryLoaderSha256 = "b38abcb593cf397cfb444faf81c9b0c991026b5187366dcc6802a10942df7bda";
        public const long EntryHelperBytes = 1873, EntryLoaderBytes = 722876;

        /// <summary>the helper and loader Back Up Console's automatic start stages beside the image: the backup image's own folder of this
        /// build (MANIFEST.json online_start names them; its outputs, SHA256SUMS and the pins above must all agree), never read from disk</summary>
        public static (byte[] helper, byte[] loader) EntryTools()
        {
            const string v = "ccs-backup";
            var mb = Resource("ram/" + v + "/MANIFEST.json"); var sums = Resource("ram/" + v + "/SHA256SUMS");
            if (mb == null || sums == null) throw new RamImageException(global::CcsBackup.L10n.Msg.T("workbench.sessions.console_program_is_not_part_of", "value", v));
            var m = Json.Parse(Encoding.UTF8.GetString(mb)); var os = m.O("online_start");
            var listed = Encoding.ASCII.GetString(sums).Replace("\r", "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
            byte[] One(string name, string pin, long size)
            {
                var b = name == null ? null : Resource("ram/" + v + "/" + name);
                var o = name == null ? null : m.O("outputs")?.O(name);
                if (b == null || b.LongLength != size || RamImage.Sha256(b) != pin || o?.S("sha256") != pin || o.L("size") != size
                    || !listed.Any(l => l == pin + "  " + name || l == pin + " *" + name))
                    throw new RamImageException(global::CcsBackup.L10n.Msg.T("workbench.sessions.embedded_console_program_is_not", "value", v));
                return b;
            }
            if (os == null || os.S("image") != m.S("image")) throw new RamImageException(global::CcsBackup.L10n.Msg.T("workbench.sessions.embedded_console_program_is_not", "value", v));
            return (One(os.S("helper"), EntryHelperSha256, EntryHelperBytes), One(os.S("loader"), EntryLoaderSha256, EntryLoaderBytes));
        }

        /// <summary>the image's id (MANIFEST.json image_id), which the console reports back once the image runs</summary>
        public static (string id, string sha256) IdOf(ImageKind k)
        {
            var v = Variant(k);
            if (!Embedded(k)) return ("not-built:" + v, null);
            var m = Json.Parse(Encoding.UTF8.GetString(Resource("ram/" + v + "/MANIFEST.json")));
            var img = m.S("image"); var sha = m.O("outputs")?.O(img ?? "")?.S("sha256");
            return (m.S("image_id"), sha);
        }
    }

    public static class RecoverySessions
    {
        public const int ClovershellWaitMs = 150000;
        /// <summary>how long Back Up Console's automatic start waits for the console to restart into the backup image</summary>
        public const int HandoffWaitMs = 120000;

        public static RecoveryConsole OpenSimulated(string folder, ImageKind kind)
        {
            var id = RecoveryImages.IdOf(kind).id;
            SimulatedConsole.Boot(folder, id, RecoveryImages.ProfileOf(kind));
            return new RecoveryConsole(new SimulatedConsole(folder), RecoveryImages.ProfileOf(kind), true);
        }

        /// <summary>the kind of console session a worker request opens (WorkerHost's dispatch; the window asks it too)</summary>
        public static ImageKind KindOf(string cmd) => cmd == "backup" || cmd == "browse" ? ImageKind.Backup : cmd == "prepare-plan" ? ImageKind.Prepare : cmd == "return-plan" ? ImageKind.Return
            : cmd == "method-plan" ? ImageKind.Method : cmd == "firmware-plan" ? ImageKind.Firmware : cmd == "community" ? ImageKind.Community : cmd == "rescue" ? ImageKind.Rescue
            : cmd == "files" || cmd == "compose" || cmd == "home-design" || cmd == "sega-pictures" ? ImageKind.Files : cmd == "identify" ? ImageKind.Backup : ImageKind.Restore;

        /// <summary>why a session of this kind cannot be opened on a real console in this version (the closed boundary's own sentence), or
        /// null when it can: ConsoleSessions, then the kind's own write boundary (a backup-image session needs none: its image has no write
        /// code). Reads nothing and touches no device.</summary>
        public static GateClosedException Refusal(ImageKind kind)
        {
            if (!CcsBackup.Gate.ConsoleSessions) return new GateClosedException(CcsBackup.Gate.SessionsText, "open a console session (" + RecoveryImages.Variant(kind) + ")");
            if (kind == ImageKind.Restore && !CcsBackup.Gate.RestoreWrites) return new GateClosedException(CcsBackup.Gate.RestoreText, "open a restore session");
            if (kind == ImageKind.Prepare && !CcsBackup.Gate.PreparationWrites) return new GateClosedException(CcsBackup.Gate.PreparationText, "open a preparation session");
            if (kind == ImageKind.Return && !CcsBackup.Gate.ReturnWrites) return new GateClosedException(CcsBackup.Gate.ReturnText, "open a return session");
            if (kind == ImageKind.Method && !CcsBackup.Gate.MethodWrites) return new GateClosedException(CcsBackup.Gate.MethodText, "open a method session");
            if (kind == ImageKind.Firmware && !CcsBackup.Gate.FirmwareWrites) return new GateClosedException(CcsBackup.Gate.FirmwareText, "open a session to add a system image");
            if (kind == ImageKind.Community && !CcsBackup.Gate.CommunityWrites) return new GateClosedException(CcsBackup.Gate.CommunityText, "open a community mods session");
            if (kind == ImageKind.Rescue && !CcsBackup.Gate.RescueWrites) return new GateClosedException(CcsBackup.Gate.RescueText, "open a rescue session");
            if (kind == ImageKind.Files && !CcsBackup.Gate.ExpertWrites && !CcsBackup.Gate.DeveloperWrites && !CcsBackup.Gate.ComposerWrites && !CcsBackup.Gate.CleanupWrites) return new GateClosedException(CcsBackup.Gate.ExpertText, "open a file session");
            if (kind != ImageKind.Backup && kind != ImageKind.Restore && kind != ImageKind.Prepare && kind != ImageKind.Return && kind != ImageKind.Method && kind != ImageKind.Firmware
                && kind != ImageKind.Community && kind != ImageKind.Rescue && kind != ImageKind.Files) return new GateClosedException(CcsBackup.Gate.SessionsText, "an unknown session kind");
            return null;
        }

        /// <summary>the wait for the console was canceled while its one request to end the program found on the console stood refused
        /// or not confirmed: the message is the one safe instruction with the console's answer, never "nothing was asked"</summary>
        public sealed class EntryHeldCanceledException : OperationCanceledException { public EntryHeldCanceledException(string text) : base(text) { } }

        /// <summary>how long OpenReal waits for the console in recovery mode (FEL) or its update mode before it gives up</summary>
        public const int EntryWaitMs = 600000;
        /// <summary>how long a console program's link may stay on the USB before it is looked at (one the PC has just asked to restart goes)</summary>
        public const int ShellSettleMs = 10000;
        /// <summary>the same wait when the window left this PC's console program running for the next step of a first-time setup (nothing
        /// was asked to restart), and for the preparation program the backup program has just started in its place</summary>
        public const int ResumeSettleMs = 1500;
        /// <summary>a resumed step's first seconds (the program the previous step left running is let go by that step's worker, and Windows
        /// may show it briefly as missing, busy or twice): what the USB shows then is said as "connecting", never as a step for the person</summary>
        public const int ResumeGraceMs = 10000;
        /// <summary>during the hand-over, how long "several devices" must last before it is said (the backup program's link going and the
        /// preparation program's link coming can both be listed for a moment)</summary>
        public const int SeveralSettleMs = 5000;

        /// <summary>whether a usb-wait mode means the person has to do something now (switch the console off, start it in recovery mode,
        /// disconnect another device): AwaitEntry says such a mode only when it is established, never for a moment of a planned start or
        /// hand-over ("connecting", "shell", "handoff", "running", "restarting", "fel", "update" need nothing)</summary>
        public static bool NeedsPerson(string mode) => mode == "none" || mode == "restarted" || mode == "shell-other" || mode == "several" || mode == "other" || mode == "handoff-failed";

        /// <summary>the backup program's hand-over to the preparation program (first-time setup): the pinned preparation image and the pinned
        /// loader that the backup program receives and checks in the console's RAM (ccsbr hstage, handoff)</summary>
        internal static (byte[] image, string sha256, byte[] loader) HandoffInputs()
        {
            var (image, sha) = RecoveryImages.ImageFile(ImageKind.Prepare); var (_, loader) = RecoveryImages.EntryTools();
            return (image, sha, loader);
        }

        /// <summary>FEL RAM boot of the embedded image, then the clovershell link. say: progress text; cancelled: stop waiting. expectKey and
        /// expectModel: the console this request is for, when the window has already checked one (null: none named). seen: the USB state
        /// while it waits (AwaitEntry's mode, its plain text and, when there is one, its technical detail), for the window. resume: the
        /// window left this PC's console program running for this step (first-time setup), so a program found running is looked at after
        /// ResumeSettleMs. alsoPreparation: the preparation program, found running, is also this request's (Install on Console's
        /// identification, which only reads the console's identity).
        /// A preparation request on a named console starts the preparation program from this PC's backup program found running there (its
        /// hand-over in RAM: AwaitEntry), so a first-time setup needs one start in recovery mode.</summary>
        public static RecoveryConsole OpenReal(ImageKind kind, Action<string> say, Func<bool> cancelled, string expectKey = null, string expectModel = null, Action<string, string, string> seen = null,
            bool resume = false, bool alsoPreparation = false)
        {
            var closed = Refusal(kind);
            if (closed != null) throw closed;   // before any USB device is listed or opened
            var img = RecoveryImages.Load(kind); var want = RecoveryImages.IdOf(kind).id;
            var devices = new LibUsbDeviceList();
            var running = AwaitEntry(kind, want, expectKey, expectModel, devices, () => new LibUsbFelUsb(),
                () => new RecoveryConsole(new ClovershellShell(new LibUsbBulkPipe()), RecoveryImages.ProfileOf(kind), false), say, seen, cancelled, EntryWaitMs,
                settleMs: resume ? ResumeSettleMs : ShellSettleMs, alsoWant: alsoPreparation ? RecoveryImages.IdOf(ImageKind.Prepare).id : null, resume: resume,
                handoff: kind == ImageKind.Prepare && expectKey != null ? (Func<(byte[], string, byte[])>)HandoffInputs : null);
            if (running != null) return running;
            SendImage(img, new RamBootLoader(devices, () => new LibUsbFelUsb()), say, cancelled);
            say?.Invoke(global::CcsBackup.L10n.Msg.T("workbench.sessions.waiting_for_the_console_program_to"));
            return Link(kind, want, cancelled, ClovershellWaitMs);
        }

        /// <summary>OpenReal's wait for a console it can send the image to: returns null once exactly one console shows recovery mode (FEL)
        /// or its USB update mode (the image is sent next, once). A console program's link on the USB is left alone for settleMs, then
        /// identified read only (attach: a link to it), once per appearance, and from then on represented by the profile of the image it
        /// reported (RecoveryImages.ProfileOfImage), never by the profile of the image the request was going to start: this request's own
        /// image (want, or alsoWant) is returned as the session; this PC's backup image on the console named by expectKey/expectModel is,
        /// for a request with a hand-over (handoff: the preparation image and loader), asked once to start the preparation image in RAM in
        /// its place (ccsbr hstage and handoff, which write nothing to the console's storage; mode "handoff" while the preparation program
        /// is awaited, at most HandoffWaitMs, then "handoff-failed", with the stage it stopped at in plain words and its reason as the
        /// technical detail: the manual start in recovery mode is the way on), otherwise, or when the hand-over is refused, asked once to
        /// restart into its own system (ccsbr finish, which writes nothing), and the wait goes on; anything else gets no command.
        /// That request to end is made once in the whole operation, whatever was answered and whatever the USB shows later. When the
        /// console refuses it or does not confirm it, that stands until this operation ends ("restart-held", with the engine's one safe
        /// instruction, RestartOutcome: keep the console on, leave the cable connected; the console's answer is the detail). The link
        /// leaving the USB, other endpoints (recovery mode and the update mode included), the link coming back, a new look, the time limit
        /// and a cancel do not show that the program ended: no other mode is said, nothing asks the person to do anything, nothing is asked
        /// again and no image is sent. Only this request's own program, found running and identified, is still used as the session.
        /// Throws OperationCanceledException when canceled (EntryHeldCanceledException while such a request stands), and
        /// ConsoleRefusedException after waitMs: "no-entry" with what was seen last, or "restart-held" with the instruction and the detail.
        /// Nothing is sent over FEL here.</summary>
        internal static RecoveryConsole AwaitEntry(ImageKind kind, string want, string expectKey, string expectModel, IUsbDeviceList devices, Func<IFelUsb> transport,
            Func<RecoveryConsole> attach, Action<string> say, Action<string, string, string> seen, Func<bool> cancelled, int waitMs, int pollMs = 500, int settleMs = ShellSettleMs,
            string alsoWant = null, Func<(byte[] image, string sha256, byte[] loader)> handoff = null, bool resume = false)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            string lastMode = null; long shellSince = -1; bool shellLooked = false, finished = false, finishAsked = false, ended = false; string shellMode = "shell";
            bool handoffTried = false, handedOver = false, handoffLate = false; long handoffAt = -1, lookedAt = -1, severalSince = -1; string handoffWhy = null, handoffStage = null;
            var backupImage = RecoveryImages.IdOf(ImageKind.Backup).id;
            string heldText = null, heldDetail = null;
            // this operation's one request to end the program it found (finishAsked: never made again). Until the console confirms it (ended:
            // it restarts, or it says that it turns itself off because its POWER switch is off), the request stands as not confirmed: the
            // one safe instruction, with the console's answer (or that none was read) as the detail
            void Held(global::CcsBackup.Engine.RestartOutcome o, string before) { heldText = o.Text; heldDetail = before == null ? o.Detail : o.Detail == null ? before : before + " " + o.Detail; }
            void AskFinish(RecoveryConsole c, string before)
            {
                finishAsked = true; Held(global::CcsBackup.Engine.RestartOutcome.Of(false, false, "no-answer", null, false), before);
                finished = c.Finish();
                var o = global::CcsBackup.Engine.RestartOutcome.After(c, finished); ended = o.Confirmed;
                if (!finished) Held(o, before);
            }
            bool Standing() => finishAsked && !ended;
            string HeldMessage() => heldDetail == null ? heldText : heldText + " " + heldDetail;
            void Tell(string mode, string text, string detail = null)
            {
                if (mode == lastMode) return;
                lastMode = mode; say?.Invoke(text); if (detail != null) say?.Invoke(detail); seen?.Invoke(mode, text, detail);
            }
            // a hand-over that did not start: the stage it stopped at (this PC before sending anything, the loader, the image, the start, or the
            // connection), then what the console does now (restarted into its own system by the backup program, or not known to have)
            string HandoffFailedText() => handoffWhy != null
                ? global::CcsBackup.L10n.Msg.T("workbench.sessions.handoff_stage", "stage", handoffStage) + " " + global::CcsBackup.L10n.Msg.T("workbench.sessions.handoff_then", "after", finished ? "restarted" : "off")
                : global::CcsBackup.L10n.Msg.T("workbench.sessions.entry_seen_handoff_failed", "seconds", HandoffWaitMs / 1000);
            string HandoffDetail() => handoffWhy != null ? global::CcsBackup.L10n.Msg.T("workbench.sessions.handoff_detail", "why", handoffWhy) : null;
            while (true)
            {
                if (cancelled != null && cancelled()) { if (Standing()) throw new EntryHeldCanceledException(HeldMessage()); throw new OperationCanceledException(); }
                if (handedOver && !handoffLate && sw.ElapsedMilliseconds - handoffAt >= HandoffWaitMs) handoffLate = true;
                // after the hand-over, a link still on the USB is looked at again now and then (the new program may have come up between two looks)
                if (handedOver && !handoffLate && shellLooked && lookedAt >= 0 && sw.ElapsedMilliseconds - lookedAt >= 15000) shellLooked = false;
                var s = UsbLook.Look(devices, transport, out _, out var why);
                // (while a request to end stands, recovery mode or the update mode on the USB is not taken as the way on: no image is sent)
                if (s == UsbSeen.Fel && !Standing()) { Tell("fel", global::CcsBackup.L10n.Msg.T("workbench.sessions.entry_seen_fel")); return null; }
                if (s == UsbSeen.Update && !Standing()) { Tell("update", global::CcsBackup.L10n.Msg.T("workbench.sessions.entry_seen_update")); return null; }
                if (s == UsbSeen.Shell)
                {
                    if (shellSince < 0) shellSince = sw.ElapsedMilliseconds;
                    if (!shellLooked && sw.ElapsedMilliseconds - shellSince >= (handedOver ? ResumeSettleMs : settleMs))
                    {
                        shellLooked = true; lookedAt = sw.ElapsedMilliseconds; shellMode = "shell-other";
                        RecoveryConsole con = null;
                        try
                        {
                            con = attach();
                            var id = con.Identify();
                            // the program found running is what it says it is: its own image's profile, whatever this request opens next
                            var runs = RecoveryImages.ProfileOfImage(id.Image);
                            if (runs != null) con = con.Running(runs.Value);
                            if (id.Image == want || alsoWant != null && id.Image == alsoWant) { Tell("running", global::CcsBackup.L10n.Msg.T("workbench.sessions.entry_seen_running")); return con; }
                            var key = ConsoleNameBook.KeyOf(id.Hwid);
                            if (!finishAsked && !handoffTried && id.Image == backupImage && expectKey != null && key == expectKey && (expectModel == null || id.Model?.Id == expectModel))
                            {
                                if (handoff != null)
                                {
                                    // first-time setup: the preparation program from the backup program, in RAM (asked once; never a second time)
                                    handoffTried = true;
                                    try { var (img, sha, loader) = handoff(); handoffWhy = con.Handoff(img, sha, loader); }
                                    catch (RamImageException ex) { handoffWhy = ex.Message; handoffStage = "pc"; }
                                    catch (Exception ex) when (ex is ShellException || ex is IOException) { handoffWhy = ex.Message; handoffStage = "link"; }
                                    if (handoffWhy != null && handoffStage == null)
                                        handoffStage = handoffWhy.StartsWith("loader:", StringComparison.Ordinal) ? "loader" : handoffWhy.StartsWith("image:", StringComparison.Ordinal) ? "image"
                                            : handoffWhy.StartsWith("start:", StringComparison.Ordinal) ? "start" : "pc";   // "profile", "input": refused on this PC, nothing sent
                                    if (handoffWhy == null) { handedOver = true; handoffAt = sw.ElapsedMilliseconds; shellMode = "handoff"; }
                                    else { AskFinish(con, HandoffDetail()); shellMode = finished ? "handoff-failed" : "restart-held"; }
                                }
                                else
                                {
                                    AskFinish(con, null);
                                    shellMode = finished ? "restarting" : "restart-held";
                                }
                            }
                            else if (handedOver) shellMode = "handoff";   // the hand-over's old link, or a program not yet this request's: still waiting
                        }
                        catch (Exception ex) when (ex is ShellException || ex is ConsoleRefusedException || ex is IOException) { shellMode = handedOver ? "handoff" : handoffTried ? "handoff-failed" : "shell-other"; }
                        finally { if (con != null && lastMode != "running") con.Disconnect(); }
                    }
                    if (Standing()) Tell("restart-held", heldText, heldDetail);
                    else if (handedOver && handoffLate) Tell("handoff-failed", HandoffFailedText(), HandoffDetail());
                    else if (handedOver) Tell("handoff", global::CcsBackup.L10n.Msg.T("workbench.sessions.entry_seen_handoff"));
                    else if (!shellLooked) Tell("shell", global::CcsBackup.L10n.Msg.T("workbench.sessions.entry_seen_shell_settling"));
                    else if (shellMode == "handoff-failed") Tell("handoff-failed", HandoffFailedText(), HandoffDetail());
                    else if (shellMode == "restarting") Tell("restarting", global::CcsBackup.L10n.Msg.T("workbench.sessions.entry_seen_restarting"));
                    else if (shellMode == "restart-held") Tell("restart-held", heldText, heldDetail);   // (the console said that it turns itself off)
                    else Tell("shell-other", global::CcsBackup.L10n.Msg.T("workbench.sessions.entry_seen_shell_other"));
                }
                else
                {
                    shellSince = -1; shellLooked = false;   // a console program that appears again later is a new one: looked at again (never asked twice to restart)
                    if (s == UsbSeen.Several) { if (severalSince < 0) severalSince = sw.ElapsedMilliseconds; } else severalSince = -1;
                    bool severalLasts = s == UsbSeen.Several && sw.ElapsedMilliseconds - severalSince >= SeveralSettleMs;
                    if (Standing()) Tell("restart-held", heldText, heldDetail);
                    else if (handoffTried && (handoffLate || handoffWhy != null) && (s == UsbSeen.None || handoffLate && s == UsbSeen.Other)) Tell("handoff-failed", HandoffFailedText(), HandoffDetail());
                    // the hand-over under way (within its time): the backup program's link goes, the preparation program's comes; nothing
                    // for the person to do, whatever Windows lists for a moment
                    else if (handedOver && !handoffLate && !severalLasts) Tell("handoff", global::CcsBackup.L10n.Msg.T("workbench.sessions.entry_seen_handoff"));
                    // a step that goes on with the program the previous step left running: its first seconds are the connection itself
                    else if (resume && !handoffTried && !finished && sw.ElapsedMilliseconds < ResumeGraceMs && !severalLasts) Tell("connecting", global::CcsBackup.L10n.Msg.T("workbench.sessions.entry_seen_connecting"));
                    else if (handedOver && s == UsbSeen.None) Tell("handoff", global::CcsBackup.L10n.Msg.T("workbench.sessions.entry_seen_handoff"));
                    else if (s == UsbSeen.None) Tell(finished ? "restarted" : "none", finished ? global::CcsBackup.L10n.Msg.T("workbench.sessions.entry_seen_restarted") : global::CcsBackup.L10n.Msg.T("workbench.sessions.entry_seen_none"));
                    else if (s == UsbSeen.Several && (severalLasts || !handedOver)) Tell("several", global::CcsBackup.L10n.Msg.T("workbench.sessions.entry_seen_several"));
                    else if (s == UsbSeen.Several) Tell("handoff", global::CcsBackup.L10n.Msg.T("workbench.sessions.entry_seen_handoff"));
                    else Tell("other", global::CcsBackup.L10n.Msg.T("workbench.sessions.entry_seen_other", "why", why ?? ""));
                }
                if (sw.ElapsedMilliseconds >= waitMs)   // (one reading of the clock decides both)
                    throw Standing() ? new ConsoleRefusedException("restart-held", HeldMessage())
                        : new ConsoleRefusedException("no-entry", global::CcsBackup.L10n.Msg.T("workbench.sessions.entry_not_seen", "minutes", Math.Max(1, waitMs / 60000)));
                for (int i = 0; i < pollMs / 50 && (cancelled == null || !cancelled()); i++) Thread.Sleep(50);
            }
        }

        /// <summary>OpenReal's FEL step: the image sent by this loader (OpenReal gives it this PC's USB; tests give it a simulated console),
        /// its progress said, the person's cancel honored. Throws OperationCanceledException when canceled before anything was sent, and
        /// ConsoleRefusedException with the reason otherwise ("update-mode" when the console was found in its USB update mode).</summary>
        internal static RamBootResult SendImage(RamImage img, RamBootLoader loader, Action<string> say, Func<bool> cancelled)
        {
            loader.Cancelled = cancelled;
            loader.Progress += p => { if (p.Message != null) say?.Invoke(p.Message); };
            var res = loader.Boot(img);
            if (res.Canceled) throw new OperationCanceledException();
            if (res.UpdateMode) foreach (var d in res.Details) say?.Invoke(d);   // what each step of the switch found, for Technical details
            if (res.Error == null) return res;
            if (res.UpdateModeFailed) throw new ConsoleRefusedException("update-mode", global::CcsBackup.L10n.Msg.T("workbench.updatemode.session_refused", "reason", res.Error));
            throw new ConsoleRefusedException("fel", global::CcsBackup.L10n.Msg.T("workbench.sessions.console_program_could_not_be_sent", "error", res.Error));
        }

        /// <summary>Back Up Console's automatic start: the backup image already on its way (hakchi's memory boot in the console's normal mode),
        /// so only the clovershell link it starts is awaited (at most waitMs) and its id checked; nothing is sent over FEL. Only the backup image</summary>
        public static RecoveryConsole OpenHandoff(ImageKind kind, Action<string> say, Func<bool> cancelled, int waitMs = HandoffWaitMs)
        {
            if (kind != ImageKind.Backup) throw new GateClosedException(CcsBackup.Gate.SessionsText, "an automatic start of " + RecoveryImages.Variant(kind));
            var closed = Refusal(kind);
            if (closed != null) throw closed;
            var want = RecoveryImages.IdOf(kind).id;
            say?.Invoke(global::CcsBackup.L10n.Msg.T("workbench.sessions.entry_waiting_for_restart"));
            return Link(kind, want, cancelled, waitMs);
        }

        static RecoveryConsole Link(ImageKind kind, string want, Func<bool> cancelled, int waitMs)
        {
            var until = DateTime.UtcNow.AddMilliseconds(waitMs); Exception last = null;
            while (DateTime.UtcNow < until)
            {
                if (cancelled != null && cancelled()) throw new OperationCanceledException();
                try
                {
                    var shell = new ClovershellShell(new LibUsbBulkPipe());
                    var con = new RecoveryConsole(shell, RecoveryImages.ProfileOf(kind), false);
                    var id = con.Identify();
                    if (id.Image != want) { con.Disconnect(); throw new ConsoleRefusedException("wrong-image", global::CcsBackup.L10n.Msg.T("workbench.sessions.console_is_running_a_different_program")); }
                    return con;
                }
                catch (ShellException ex) { last = ex; for (int i = 0; i < 20 && (cancelled == null || !cancelled()); i++) Thread.Sleep(100); }
            }
            throw new ConsoleRefusedException("no-link", global::CcsBackup.L10n.Msg.T("workbench.sessions.console_did_not_answer_after_its", "error", last?.Message ?? global::CcsBackup.L10n.Msg.T("workbench.sessions.no_connection")));
        }
    }
}
