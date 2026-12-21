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
//   OpenHandoff  Back Up Console's automatic start: the backup image was already sent to the console in its normal mode by hakchi's own
//              memory boot (the console worker's backup-entry, WorkerHostEntry.cs); no FEL step. The clovershell link the image starts and the
//              image's own id checked, as OpenReal.
//   OpenSimulated   a SimulatedConsole folder "loaded" with the same image id and profile.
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
            : cmd == "files" || cmd == "compose" || cmd == "home-design" || cmd == "sega-pictures" ? ImageKind.Files : ImageKind.Restore;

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

        /// <summary>FEL RAM boot of the embedded image, then the clovershell link. say: progress text; cancelled: stop waiting.</summary>
        public static RecoveryConsole OpenReal(ImageKind kind, Action<string> say, Func<bool> cancelled)
        {
            var closed = Refusal(kind);
            if (closed != null) throw closed;   // before any USB device is listed or opened
            var img = RecoveryImages.Load(kind); var want = RecoveryImages.IdOf(kind).id;
            SendImage(img, new RamBootLoader(new LibUsbDeviceList(), () => new LibUsbFelUsb()), say, cancelled);
            say?.Invoke(global::CcsBackup.L10n.Msg.T("workbench.sessions.waiting_for_the_console_program_to"));
            return Link(kind, want, cancelled, ClovershellWaitMs);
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
