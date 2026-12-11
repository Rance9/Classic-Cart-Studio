// Classic Cart Studio console backup and restore engine. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// Every word the USB driver setup, the close question and the startup check show. The dialog texts are fixed, changed only
// where the measured state or the elevation state requires; the reasons and outcomes say what was actually read back, never what an
// installer's exit code claimed.
using System.Collections.Generic;
using System.Linq;

namespace CcsBackup.Driver
{
    public static class DriverText
    {
        // ---- the setup dialog (shown only when no compatible association exists)
        public static string SetupTitle => global::CcsBackup.L10n.Msg.T("workbench.driver_text.usb_driver_setup_required");
        public static string SetupBody => global::CcsBackup.L10n.Msg.T("workbench.driver_text.workbench_needs_a_windows_usb_driver");
        public static string SetupKeepOrRemove => global::CcsBackup.L10n.Msg.T("workbench.driver_text.keep_the_driver_for_next_time");
        public static string SetupButton => global::CcsBackup.L10n.Msg.T("workbench.driver_text.set_up_driver");
        public static string SetupCancelButton => global::CcsBackup.L10n.Msg.T("workbench.driver_text.cancel");
        public static string SetupDetailsHeading => global::CcsBackup.L10n.Msg.T("workbench.driver_text.what_this_changes_on_this_pc");
        public static string SetupNeedsHeading => global::CcsBackup.L10n.Msg.T("workbench.driver_text.what_this_pc_needs");
        public static string SetupNotPossibleTitle => global::CcsBackup.L10n.Msg.T("workbench.driver_text.usb_driver_cannot_be_set_up");
        /// <summary>after a setup Windows refused because a requirement of this PC was not met (DriverExit.Requirement)</summary>
        public const string RequirementFormat = " {0}";

        // ---- the close dialog (only when removal is eligible)
        public static string CloseTitle => global::CcsBackup.L10n.Msg.T("workbench.driver_text.remove_the_usb_driver");
        public static string CloseBody => global::CcsBackup.L10n.Msg.T("workbench.driver_text.workbench_installed_this_driver_on_this");
        public static string KeepButton => global::CcsBackup.L10n.Msg.T("workbench.driver_text.no_keep_driver");      // the default
        public static string RemoveButton => global::CcsBackup.L10n.Msg.T("workbench.driver_text.yes_remove_driver");
        public static string CloseCancelButton => global::CcsBackup.L10n.Msg.T("workbench.driver_text.cancel");             // stays open
        public static readonly string[] CloseButtons = { KeepButton, RemoveButton, CloseCancelButton };
        public const int CloseDefaultButton = 0;

        // ---- reuse and retention
        public static string PreExisting => global::CcsBackup.L10n.Msg.T("workbench.driver_text.workbench_used_a_usb_driver_already");
        public static string KeptFormat => global::CcsBackup.L10n.Msg.T("workbench.driver_text.usb_driver_was_kept_because_0", "open_brace", "{", "close_brace", "}");
        public static string Kept(string because) => string.Format(KeptFormat, because);

        // ---- the one sentence that depends on elevation (an elevated person is never told Windows will ask again)
        public static string AdminRequired => global::CcsBackup.L10n.Msg.T("workbench.driver_text.administrator_permission_is_required");
        public static string AdminSentence(ElevationState e) =>
            e == ElevationState.Elevated ? global::CcsBackup.L10n.Msg.T("workbench.driver_text.workbench_already_has_administrator_permission")
            : e == ElevationState.StandardUser ? global::CcsBackup.L10n.Msg.T("workbench.driver_text.administrator_permission_is_required_windows_will")
            : AdminRequired;
        public static string SetupBodyFor(ElevationState e) => SetupBody.Replace(AdminRequired, AdminSentence(e));
        public static string CloseBodyFor(ElevationState e) => CloseBody.Replace(AdminRequired, AdminSentence(e));

        /// <summary>the PC changes Hakchi2 CE 3.9.3's driver setup makes, shown before consent</summary>
        public static readonly string[] PinnedHelperChanges =
        {
            global::CcsBackup.L10n.Msg.T("workbench.driver_text.adds_a_windows_driver_package_nintendo"),
            global::CcsBackup.L10n.Msg.T("workbench.driver_text.creates_a_new_certificate_named_usb"),
            global::CcsBackup.L10n.Msg.T("workbench.driver_text.copies_two_microsoft_driver_setup_files"),
            global::CcsBackup.L10n.Msg.T("workbench.driver_text.changes_the_name_windows_shows_for"),
            global::CcsBackup.L10n.Msg.T("workbench.driver_text.turns_off_restore_point_creation_for"),
            global::CcsBackup.L10n.Msg.T("workbench.driver_text.writes_temporary_setup_files_to_a"),
        };
        /// <summary>the PC changes Workbench's own driver setup makes (CcsDriverPackage.cs, DriverActionHost.cs), shown before consent</summary>
        public static readonly string[] CcsPackageChanges =
        {
            global::CcsBackup.L10n.Msg.T("workbench.driver_text.adds_a_windows_driver_package_named"),
            global::CcsBackup.L10n.Msg.T("workbench.driver_text.creates_a_new_certificate_named_ccs"),
            global::CcsBackup.L10n.Msg.T("workbench.driver_text.writes_the_package_s_two_files"),
            global::CcsBackup.L10n.Msg.T("workbench.driver_text.nothing_else_is_installed_and_no"),
        };
        public static List<string> SetupDetails(DriverSetupPlan plan) => (plan?.Changes ?? new List<string>()).ToList();

        // ---- setup outcomes (always from the state read back afterward)
        public static string SetupDone => global::CcsBackup.L10n.Msg.T("workbench.driver_text.usb_driver_is_set_up_on");
        public static string SetupDoneConnected => global::CcsBackup.L10n.Msg.T("workbench.driver_text.usb_driver_is_set_up_on_this_pc");
        public static string SetupDoneNotOwned => global::CcsBackup.L10n.Msg.T("workbench.driver_text.usb_driver_is_set_up_on_this_pc_but_another");
        public static string SetupRestart => global::CcsBackup.L10n.Msg.T("workbench.driver_text.usb_driver_is_set_up_but");
        public static string SetupRefused => global::CcsBackup.L10n.Msg.T("workbench.driver_text.windows_did_not_give_administrator_permission");
        public static string SetupCanceled => global::CcsBackup.L10n.Msg.T("workbench.driver_text.usb_driver_setup_was_canceled");
        public static string SetupFailedFormat => global::CcsBackup.L10n.Msg.T("workbench.driver_text.usb_driver_could_not_be_set", "open_brace", "{", "close_brace", "}");
        public static string SetupReportedButMissing => global::CcsBackup.L10n.Msg.T("workbench.driver_text.windows_reported_that_the_usb_driver");
        public static string SetupPartialFormat => global::CcsBackup.L10n.Msg.T("workbench.driver_text.usb_driver_setup_did_not_finish", "open_brace", "{", "close_brace", "}");
        public static string SetupUnconfirmed => global::CcsBackup.L10n.Msg.T("workbench.driver_text.workbench_could_not_check_this_pc");
        public static string NothingChanged => global::CcsBackup.L10n.Msg.T("workbench.driver_text.nothing_on_this_pc_was_changed");
        public static string UnreadableFormat => global::CcsBackup.L10n.Msg.T("workbench.driver_text.workbench_could_not_read_this_pc", "open_brace", "{", "close_brace", "}");
        public static string CertificateConflict => global::CcsBackup.L10n.Msg.T("workbench.driver_text.workbench_did_not_set_up_the");
        public static string IncompatibleFormat => global::CcsBackup.L10n.Msg.T("workbench.driver_text.different_usb_driver_0_is_in", "open_brace", "{", "close_brace", "}");
        public static string WinUsbWithoutInterface => global::CcsBackup.L10n.Msg.T("workbench.driver_text.windows_own_winusb_driver_is_in");
        public static string SetupStateChanged => global::CcsBackup.L10n.Msg.T("workbench.driver_text.this_pc_s_usb_drivers_changed");
        public static string SetupStateChangedReusable => global::CcsBackup.L10n.Msg.T("workbench.driver_text.driver_workbench_can_use_is_there");
        public static string SetupUnavailableNote => Gate.DriverText + " " + NothingChanged;

        // ---- removal outcomes
        public static string Removed => global::CcsBackup.L10n.Msg.T("workbench.driver_text.usb_driver_workbench_set_up_was");
        public static string RemovedLogsRemain => global::CcsBackup.L10n.Msg.T("workbench.driver_text.removing_the_driver_does_not_undo");
        public static string RemovedLogsRemainCcs => global::CcsBackup.L10n.Msg.T("workbench.driver_text.removing_the_driver_does_not_undo_everything_windows");
        public static string RemovedLogsRemainFor(DriverSetupPlan plan) => plan != null && plan.IsCcs ? RemovedLogsRemainCcs : RemovedLogsRemain;
        public static string CertificateKeptFormat => global::CcsBackup.L10n.Msg.T("workbench.driver_text.certificate_added_with_it_was_kept", "open_brace", "{", "close_brace", "}");
        public static string CertificateNotRemoved => global::CcsBackup.L10n.Msg.T("workbench.driver_text.certificate_added_with_it_was_not");
        public static string CertificateRemoved => global::CcsBackup.L10n.Msg.T("workbench.driver_text.certificate_added_with_it_was_removed");
        public static string RemovalRestart => global::CcsBackup.L10n.Msg.T("workbench.driver_text.windows_needs_to_restart_this_pc");
        public static string RemovalGone => global::CcsBackup.L10n.Msg.T("workbench.driver_text.usb_driver_workbench_set_up_is");
        public static string CertificateKeptUntilFinished => global::CcsBackup.L10n.Msg.T("workbench.driver_text.certificate_added_with_it_was_kept_until_the");
        public static string RemovalNotFinished => global::CcsBackup.L10n.Msg.T("workbench.driver_text.windows_reported_that_it_removed_the");
        public static string RemovalUnconfirmed => global::CcsBackup.L10n.Msg.T("workbench.driver_text.workbench_could_not_check_this_pc_after_removing");
        public static string CleanupLater => global::CcsBackup.L10n.Msg.T("workbench.driver_text.workbench_will_check_again_when_it");

        // ---- the certificate kept after a removal (offered when Workbench next starts, only when removing it is shown safe). Engineering
        //      wording in the style of the close dialog.
        public static string CleanupTitle => global::CcsBackup.L10n.Msg.T("workbench.driver_text.remove_the_usb_driver_s_certificate");
        public static string CleanupBody => global::CcsBackup.L10n.Msg.T("workbench.driver_text.workbench_removed_its_usb_driver_from");
        public static string CleanupBodyFor(ElevationState e) => CleanupBody.Replace(AdminRequired, AdminSentence(e));
        public static string KeepCertificateButton => global::CcsBackup.L10n.Msg.T("workbench.driver_text.no_keep_certificate");   // the default: recorded, never offered again
        public static string RemoveCertificateButton => global::CcsBackup.L10n.Msg.T("workbench.driver_text.yes_remove_certificate");
        public static string LaterButton => global::CcsBackup.L10n.Msg.T("workbench.driver_text.ask_me_later");                        // nothing recorded: asked again at the next start
        public static readonly string[] CleanupButtons = { KeepCertificateButton, RemoveCertificateButton, LaterButton };
        public const int CleanupDefaultButton = 0, CleanupLaterButton = 2;
        public static string CleanupRemoved => global::CcsBackup.L10n.Msg.T("workbench.driver_text.certificate_workbench_s_usb_driver_setup");
        public static string CleanupKeptFormat => global::CcsBackup.L10n.Msg.T("workbench.driver_text.certificate_workbench_s_usb_driver_setup_added_was", "open_brace", "{", "close_brace", "}");
        public static string CleanupPartialFormat => global::CcsBackup.L10n.Msg.T("workbench.driver_text.certificate_workbench_s_usb_driver_setup_added_was_removed_from", "open_brace", "{", "close_brace", "}");
        public static string CleanupUnconfirmed => global::CcsBackup.L10n.Msg.T("workbench.driver_text.workbench_could_not_check_this_pc_after_removing_the_certificate");
        public static string CleanupAtAppClose => global::CcsBackup.L10n.Msg.T("workbench.driver_text.classic_cart_studio_will_offer_to");

        // ---- the startup check (reads only)
        public static string ReconcileIncompleteSetup => global::CcsBackup.L10n.Msg.T("workbench.driver_text.workbench_closed_before_it_finished_setting");
        public static string ReconcileDriverPresent => global::CcsBackup.L10n.Msg.T("workbench.driver_text.driver_is_on_this_pc_now");
        public static string ReconcileDriverAbsent => global::CcsBackup.L10n.Msg.T("workbench.driver_text.driver_is_not_on_this_pc");
        public static string ReconcileCertificateRemains => global::CcsBackup.L10n.Msg.T("workbench.driver_text.certificate_the_setup_added_is_still");
        public static string ReconcileIncompleteRemoval => global::CcsBackup.L10n.Msg.T("workbench.driver_text.workbench_closed_while_it_was_removing");
        public static string ReconcileRemovalFinished => global::CcsBackup.L10n.Msg.T("workbench.driver_text.driver_is_no_longer_on_this");
        public static string ReconcileMayNeedRestart => global::CcsBackup.L10n.Msg.T("workbench.driver_text.windows_may_still_need_a_restart");
        public static string ReconcileWaitingForRestart => global::CcsBackup.L10n.Msg.T("workbench.driver_text.windows_still_needs_to_restart_this");
        public static string ReconcileInstalledFormat => global::CcsBackup.L10n.Msg.T("workbench.driver_text.workbench_set_up_the_usb_driver", "open_brace", "{", "close_brace", "}");
        public static string ReconcileOtherPc => global::CcsBackup.L10n.Msg.T("workbench.driver_text.this_usb_driver_record_was_made");
        public static string ReconcileUnreadableFormat => global::CcsBackup.L10n.Msg.T("workbench.driver_text.usb_driver_record_could_not_be", "open_brace", "{", "close_brace", "}");
        public static string ReconcilePartialFormat => global::CcsBackup.L10n.Msg.T("workbench.driver_text.earlier_usb_driver_setup_did_not", "open_brace", "{", "close_brace", "}");
        public static string ReconcileCertificateUntilRestart => global::CcsBackup.L10n.Msg.T("workbench.driver_text.certificate_added_with_it_was_kept_until_then");
        public static string ReconcileRemovalNotFinished => global::CcsBackup.L10n.Msg.T("workbench.driver_text.earlier_removal_of_the_usb_driver");
        public static string ReconcileOfferAfterRestart => global::CcsBackup.L10n.Msg.T("workbench.driver_text.workbench_will_offer_to_remove_the");
        public static string ReconcileCleanupAfterRestart => global::CcsBackup.L10n.Msg.T("workbench.driver_text.workbench_removed_its_usb_driver_from_this_pc", "reconcile_offer_after_restart", ReconcileOfferAfterRestart);
        public static string ReconcileNothingUsesIt => global::CcsBackup.L10n.Msg.T("workbench.driver_text.windows_has_finished_and_nothing_on");
        public static string ReconcileCleanupReady => global::CcsBackup.L10n.Msg.T("workbench.driver_text.workbench_removed_its_usb_driver_from_this_pc_earlier_and", "reconcile_nothing_uses_it", ReconcileNothingUsesIt);
        public static string ReconcileCleanupKeptFormat => global::CcsBackup.L10n.Msg.T("workbench.driver_text.workbench_removed_its_usb_driver_from_this_pc_earlier_the", "open_brace", "{", "close_brace", "}");

        /// <summary>the plain reason a driver or certificate was kept (completes "...was kept because ...")</summary>
        public static string Because(RetainReason r)
        {
            switch (r)
            {
                case RetainReason.RecordIncomplete: return global::CcsBackup.L10n.Msg.T("workbench.driver_text.workbench_s_record_of_the_setup");
                case RetainReason.RemovalIncomplete: return global::CcsBackup.L10n.Msg.T("workbench.driver_text.earlier_removal_did_not_finish");
                case RetainReason.SetupNotConfirmed: return global::CcsBackup.L10n.Msg.T("workbench.driver_text.workbench_could_not_confirm_that_its");
                case RetainReason.OwnershipUncertain: return global::CcsBackup.L10n.Msg.T("workbench.driver_text.workbench_cannot_show_for_certain_that");
                case RetainReason.PreExisting: return global::CcsBackup.L10n.Msg.T("workbench.driver_text.it_was_already_on_this_pc");
                case RetainReason.InboxDriver: return global::CcsBackup.L10n.Msg.T("workbench.driver_text.it_is_part_of_windows");
                case RetainReason.OtherToolPackage: return global::CcsBackup.L10n.Msg.T("workbench.driver_text.it_belongs_to_another_program");
                case RetainReason.PackageMissing: return global::CcsBackup.L10n.Msg.T("workbench.driver_text.it_is_no_longer_on_this");
                case RetainReason.PackageChanged: return global::CcsBackup.L10n.Msg.T("workbench.driver_text.it_has_changed_since_workbench_set");
                case RetainReason.SharedWithOtherDevice: return global::CcsBackup.L10n.Msg.T("workbench.driver_text.another_usb_device_on_this_pc");
                case RetainReason.RestartPending: return global::CcsBackup.L10n.Msg.T("workbench.driver_text.windows_is_waiting_for_a_restart");
                case RetainReason.ConsoleOperationActive: return global::CcsBackup.L10n.Msg.T("workbench.driver_text.console_operation_is_still_running");
                case RetainReason.ConsoleWriteInProgress: return global::CcsBackup.L10n.Msg.T("workbench.driver_text.console_is_being_written_to");
                case RetainReason.UnresolvedConsoleResult: return global::CcsBackup.L10n.Msg.T("workbench.driver_text.result_of_the_last_console_operation");
                case RetainReason.ParentAppNeedsIt: return global::CcsBackup.L10n.Msg.T("workbench.driver_text.classic_cart_studio_is_still_using");
                case RetainReason.AnotherWorkbenchOperation: return global::CcsBackup.L10n.Msg.T("workbench.driver_text.another_workbench_operation_still_needs_it");
                case RetainReason.OtherProgramMayUseIt: return global::CcsBackup.L10n.Msg.T("workbench.driver_text.another_program_that_uses_the_console");
                case RetainReason.StateUnreadable: return global::CcsBackup.L10n.Msg.T("workbench.driver_text.workbench_could_not_read_this_pc_s_driver");
                case RetainReason.OtherPc: return global::CcsBackup.L10n.Msg.T("workbench.driver_text.record_was_made_on_another_pc");
                case RetainReason.ElevationRefused: return global::CcsBackup.L10n.Msg.T("workbench.driver_text.windows_did_not_give_administrator_permission_2");
                case RetainReason.RemovalFailed: return global::CcsBackup.L10n.Msg.T("workbench.driver_text.windows_could_not_remove_it");
                case RetainReason.ActionUnavailable: return global::CcsBackup.L10n.Msg.T("workbench.driver_text.this_workbench_window_cannot_make_driver");
                case RetainReason.RefusedAtLastCheck: return global::CcsBackup.L10n.Msg.T("workbench.driver_text.last_check_found_it_is_no");
                case RetainReason.CertificatePreExisting: return global::CcsBackup.L10n.Msg.T("workbench.driver_text.it_was_already_on_this_pc_before_the");
                case RetainReason.CertificateShared: return global::CcsBackup.L10n.Msg.T("workbench.driver_text.another_driver_package_on_this_pc");
                case RetainReason.CertificateChanged: return global::CcsBackup.L10n.Msg.T("workbench.driver_text.it_has_changed_since_the_setup");
                case RetainReason.CertificateSharingUnknown: return global::CcsBackup.L10n.Msg.T("workbench.driver_text.workbench_could_not_check_every_driver");
                case RetainReason.CertificateWithKeptDriver: return global::CcsBackup.L10n.Msg.T("workbench.driver_text.driver_it_signed_was_kept");
                case RetainReason.PackageStillPresent: return global::CcsBackup.L10n.Msg.T("workbench.driver_text.driver_it_signed_is_still_on");
                case RetainReason.RestartNotSeen: return global::CcsBackup.L10n.Msg.T("workbench.driver_text.windows_has_not_restarted_since_the");
                case RetainReason.StepInterrupted: return global::CcsBackup.L10n.Msg.T("workbench.driver_text.workbench_s_administrator_step_stopped_before");
                default: return global::CcsBackup.L10n.Msg.T("workbench.driver_text.workbench_could_not_show_that_removing");
            }
        }
    }
}
