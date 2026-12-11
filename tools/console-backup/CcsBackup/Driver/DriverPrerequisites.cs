// Classic Cart Studio console backup and restore engine. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// What this PC needs before Workbench's own USB driver package can be set up, read before the setup page is shown (reads only: this
// process's own permission and processor, and Windows' policy settings in the registry; nothing is changed). Each need says plainly whether
// it is met, will be asked for, may stop the setup, or is not met; a need that is not met is a real requirement of this PC, named exactly,
// and the page offers no setup that could only fail. Workbench never changes a policy, a trust setting or driver signature enforcement.
//   Administrator permission  this person's account: already elevated, asked to confirm, or an administrator's name and password needed
//   This PC's processor       Windows sets up drivers only from a program made for the PC's own processor (a 32-bit or emulated copy cannot)
//   Device installation       Windows' Device Installation Restrictions policy (HKLM\SOFTWARE\Policies\Microsoft\Windows\DeviceInstall\
//                             Restrictions): a rule that names the console's USB identity, its device class (USBDevice), removable devices,
//                             every device, or every device no other rule describes, stops the setup unless administrators may override it
//   Trust in the package      the package is signed by a certificate the setup makes for this PC and adds to its Trusted Root Certification
//                             Authorities and Trusted Publishers lists. When this PC lets only its organization's administrators decide which
//                             publishers are trusted (Trusted Publisher management, AuthenticodeFlags 2, under HKLM\SOFTWARE\Policies\Microsoft\
//                             SystemCertificates\TrustedPublisher\Safer), Windows does not accept that certificate: not met. When this PC
//                             trusts only root certificates from its organization's policy (ProtectedRoots Flags 0x8), Windows may refuse it.
//   Signature enforcement     not changed and not needed: the package holds no driver program; Windows' own WinUSB driver does the work
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CcsBackup.Driver
{
    public enum NeedState { Met, Asked, MayStop, NotMet }

    public sealed class Need
    {
        public string Title, Text; public NeedState State;
        public override string ToString() => Title + ": " + State + ": " + Text;
    }

    public sealed class Needs
    {
        public readonly List<Need> Items = new List<Need>();
        /// <summary>the first need that is not met: the setup is not offered, and this says why</summary>
        public Need Blocker => Items.FirstOrDefault(i => i.State == NeedState.NotMet);
    }

    /// <summary>Windows' policy settings, read only (the tests give their own)</summary>
    public interface IPolicyReader
    {
        bool KeyExists(string key);
        /// <summary>a DWORD value under HKLM\key, or null when it is not there</summary>
        int? Dword(string key, string name);
        /// <summary>every string value under HKLM\key (the lists of device IDs and classes are kept that way), or an empty list</summary>
        List<string> Strings(string key);
    }

    public sealed class RegistryPolicyReader : IPolicyReader
    {
        public static readonly RegistryPolicyReader Instance = new RegistryPolicyReader();
        public bool KeyExists(string key) { try { using (var k = Registry.LocalMachine.OpenSubKey(key, false)) return k != null; } catch (Exception) { return false; } }
        public int? Dword(string key, string name)
        {
            try { using (var k = Registry.LocalMachine.OpenSubKey(key, false)) { var v = k?.GetValue(name); return v is int i ? i : (int?)null; } }
            catch (Exception) { return null; }
        }
        public List<string> Strings(string key)
        {
            try { using (var k = Registry.LocalMachine.OpenSubKey(key, false)) return k == null ? new List<string>() : k.GetValueNames().Select(n => k.GetValue(n) as string).Where(x => x != null).ToList(); }
            catch (Exception) { return new List<string>(); }
        }
    }

    public static class DriverPrerequisites
    {
        public const string RestrictionsKey = @"SOFTWARE\Policies\Microsoft\Windows\DeviceInstall\Restrictions";
        public const string PublisherKey = @"SOFTWARE\Policies\Microsoft\SystemCertificates\TrustedPublisher\Safer";
        public const string RootsKey = @"SOFTWARE\Policies\Microsoft\SystemCertificates\Root\ProtectedRoots";
        /// <summary>the device setup class of Workbench's package (USBDevice)</summary>
        public const string PackageClass = "{88BAE032-5A81-49f0-BC3D-A4FF138216D6}";

        /// <summary>every need of this PC, read now (this process's permission and processor, Windows' policy settings)</summary>
        public static Needs ForThisPc(ElevationState e) => Check(e, WindowsSystemDriverApi.NativeProblem(), RegistryPolicyReader.Instance);

        /// <summary>the plain words for a need's state, as the setup page shows them</summary>
        public static string StateWords(NeedState s) => s == NeedState.Met ? global::CcsBackup.L10n.Msg.T("workbench.driver_prerequisites.met") : s == NeedState.Asked ? global::CcsBackup.L10n.Msg.T("workbench.driver_prerequisites.asked_for_during_setup") : s == NeedState.MayStop ? global::CcsBackup.L10n.Msg.T("workbench.driver_prerequisites.may_stop_the_setup") : global::CcsBackup.L10n.Msg.T("workbench.driver_prerequisites.not_met");

        /// <summary>every need, read now; notNative: why this process cannot set up drivers (null when it can)</summary>
        public static Needs Check(ElevationState e, string notNative, IPolicyReader pol)
        {
            var n = new Needs();
            void Add(string title, NeedState st, string text) => n.Items.Add(new Need { Title = title, State = st, Text = text });
            switch (e)
            {
                case ElevationState.Elevated: Add(global::CcsBackup.L10n.Msg.T("workbench.driver_prerequisites.administrator_permission"), NeedState.Met, global::CcsBackup.L10n.Msg.T("workbench.driver_prerequisites.workbench_already_has_administrator_permission_so")); break;
                case ElevationState.StandardUser: Add(global::CcsBackup.L10n.Msg.T("workbench.driver_prerequisites.administrator_permission"), NeedState.Asked, global::CcsBackup.L10n.Msg.T("workbench.driver_prerequisites.your_windows_account_is_not_an")); break;
                case ElevationState.CanElevate: Add(global::CcsBackup.L10n.Msg.T("workbench.driver_prerequisites.administrator_permission"), NeedState.Asked, global::CcsBackup.L10n.Msg.T("workbench.driver_prerequisites.windows_asks_you_to_confirm_once")); break;
                default: Add(global::CcsBackup.L10n.Msg.T("workbench.driver_prerequisites.administrator_permission"), NeedState.Asked, global::CcsBackup.L10n.Msg.T("workbench.driver_prerequisites.windows_asks_for_administrator_permission_once")); break;
            }
            if (notNative == null) Add(global::CcsBackup.L10n.Msg.T("workbench.driver_prerequisites.copy_of_workbench_made_for_this"), NeedState.Met, global::CcsBackup.L10n.Msg.T("workbench.driver_prerequisites.this_copy_of_workbench_is_made"));
            else Add(global::CcsBackup.L10n.Msg.T("workbench.driver_prerequisites.copy_of_workbench_made_for_this"), NeedState.NotMet, global::CcsBackup.L10n.Msg.T("workbench.driver_prerequisites.windows_sets_up_drivers_only_from", "not_native", notNative));
            Add(global::CcsBackup.L10n.Msg.T("workbench.driver_prerequisites.device_installation_allowed"), Devices(pol, out var dt), dt);
            Add(global::CcsBackup.L10n.Msg.T("workbench.driver_prerequisites.windows_accepts_the_setup_s_certificate"), Trust(pol, out var tt), tt);
            Add(global::CcsBackup.L10n.Msg.T("workbench.driver_prerequisites.driver_signature_enforcement_and_secure_boot"), NeedState.Met, global::CcsBackup.L10n.Msg.T("workbench.driver_prerequisites.not_changed_and_not_needed_the"));
            return n;
        }

        static bool Listed(IEnumerable<string> list, string id) => list.Any(x =>
        {
            var v = (x ?? "").Trim();
            return string.Equals(v, id, StringComparison.OrdinalIgnoreCase) || v.StartsWith(id + "&REV_", StringComparison.OrdinalIgnoreCase);
        });

        static NeedState Devices(IPolicyReader p, out string text)
        {
            const string K = RestrictionsKey;
            if (!p.KeyExists(K)) { text = global::CcsBackup.L10n.Msg.T("workbench.driver_prerequisites.no_windows_policy_on_this_pc"); return NeedState.Met; }
            bool admins = p.Dword(K, "AllowAdminInstall") == 1;
            var why = new List<string>();
            if (p.Dword(K, "DenyAll") == 1) why.Add(global::CcsBackup.L10n.Msg.T("workbench.driver_prerequisites.it_does_not_allow_setting_up"));
            if (p.Dword(K, "DenyDeviceIDs") == 1 && Listed(p.Strings(K + @"\DenyDeviceIDs"), PinnedDriver.HardwareId)) why.Add(global::CcsBackup.L10n.Msg.T("workbench.driver_prerequisites.it_names_the_console_s_usb", "hardware_id", PinnedDriver.HardwareId));
            if (p.Dword(K, "DenyDeviceClasses") == 1 && p.Strings(K + @"\DenyDeviceClasses").Any(x => string.Equals((x ?? "").Trim(), PackageClass, StringComparison.OrdinalIgnoreCase)))
                why.Add(global::CcsBackup.L10n.Msg.T("workbench.driver_prerequisites.it_names_the_class_of_usb"));
            if (p.Dword(K, "DenyRemovableDevices") == 1) why.Add(global::CcsBackup.L10n.Msg.T("workbench.driver_prerequisites.it_does_not_allow_setting_up_removable_devices"));
            if (p.Dword(K, "DenyUnspecified") == 1 && !(p.Dword(K, "AllowDeviceIDs") == 1 && Listed(p.Strings(K + @"\AllowDeviceIDs"), PinnedDriver.HardwareId)))
                why.Add(global::CcsBackup.L10n.Msg.T("workbench.driver_prerequisites.it_allows_only_devices_it_names"));
            if (why.Count > 0 && !admins)
            {
                text = global::CcsBackup.L10n.Msg.T("workbench.driver_prerequisites.device_installation_policy_set_by_whoever", "list", string.Join("; ", why), "hardware_id", PinnedDriver.HardwareId);
                return NeedState.NotMet;
            }
            if (why.Count > 0) { text = global::CcsBackup.L10n.Msg.T("workbench.driver_prerequisites.device_installation_policy_on_this_pc", "list", string.Join("; ", why)); return NeedState.MayStop; }
            text = global::CcsBackup.L10n.Msg.T("workbench.driver_prerequisites.this_pc_has_device_installation_rules");
            return NeedState.MayStop;
        }

        static NeedState Trust(IPolicyReader p, out string text)
        {
            if ((p.Dword(PublisherKey, "AuthenticodeFlags") ?? 0) == 2)
            {
                text = global::CcsBackup.L10n.Msg.T("workbench.driver_prerequisites.not_met_this_pc_lets_only");
                return NeedState.NotMet;
            }
            if (((p.Dword(RootsKey, "Flags") ?? 0) & 0x8) != 0)
            {
                text = global::CcsBackup.L10n.Msg.T("workbench.driver_prerequisites.this_pc_may_trust_only_root");
                return NeedState.MayStop;
            }
            text = global::CcsBackup.L10n.Msg.T("workbench.driver_prerequisites.setup_adds_a_certificate_it_makes");
            return NeedState.Asked;
        }
    }
}
