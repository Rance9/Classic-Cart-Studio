// Classic Cart Studio console transport worker. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
//   ccs-console-worker [--package FOLDER]      the protocol on stdin/stdout (CcsWorker.Protocol.WorkerServer); FOLDER: the console
//                                              package the backend staged (put and module-install read sources only inside it)
//   ccs-console-worker --admit-backup ...      the backup prerequisite for one maintenance operation (AdmitBackup below)
//   ccs-console-worker --connection-check | --connection-repair | --connection-action ...
//                                              the console's USB connection on this PC (CcsBackup/Driver/ConnectionCli.cs)
// No other option exists: never a transport, host, port or device. Diagnostics go to stderr.
using CcsWorker.Protocol;
using System;
using System.Collections.Generic;
using System.IO;

namespace CcsWorker.App
{
    static class Program
    {
        static int Main(string[] args)
        {
            if (args.Length > 0 && args[0] == "--admit-backup") return AdmitBackup(args);
            if (CcsBackup.Driver.ConnectionCli.Handles(args)) return CcsBackup.Driver.ConnectionCli.Run(args);
            string package = null;
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--package" && i + 1 < args.Length && package == null) { package = args[++i]; continue; }
                Console.Error.WriteLine(global::CcsBackup.L10n.Msg.T("workbench.ccs_console_worker_program.usage_ccs_console_worker_package_folder"));
                return 2;
            }
            if (package != null && !Directory.Exists(package)) { Console.Error.WriteLine(global::CcsBackup.L10n.Msg.T("workbench.ccs_console_worker_program.ccs_console_worker_the_package_folder")); return 2; }
            return new WorkerServer(Console.OpenStandardInput(), Console.OpenStandardOutput(), package).Run();
        }

        // --admit-backup --hwid H --operation OP --subject S [--settings FILE] [--preview] [--saves FILE] (preview: the answer without a
        //   ticket, for a review; saves: the reviewed set of saves to send, {"saves": [...]}, CcsBackup.Engine.SaveSet: for save-sync, or an
        //   installation or update that also sends them)
        //   the backend's backup prerequisite before it starts a maintenance
        // run (console_home.Dispatcher). Prints one JSON object (CcsBackup.Engine.Admission.Admit: this console's backups verified from
        // scratch); exit 0 admitted, 1 refused, 2 usage. The run's own worker checks the admission again before its first write ("admit").
        static int AdmitBackup(string[] a)
        {
            string Arg(string k) { int i = Array.IndexOf(a, k); return i >= 0 && i + 1 < a.Length ? a[i + 1] : null; }
            var hwid = Arg("--hwid"); var op = Arg("--operation");
            if (string.IsNullOrEmpty(hwid) || string.IsNullOrEmpty(op)) { Console.Error.WriteLine("usage: ccs-console-worker --admit-backup --hwid H --operation OP --subject S [--settings FILE]"); return 2; }
            System.Collections.Generic.List<CcsBackup.Engine.SaveSet.Item> saves = null;
            var sf = Arg("--saves");
            if (sf != null)
            {
                Dictionary<string, object> sd = null;
                try { sd = CcsBackup.Json.Parse(File.ReadAllText(sf)); } catch (Exception) { }
                saves = CcsBackup.Engine.SaveSet.Parse(sd?.TryGetValue("saves", out var so) == true ? so as System.Collections.Generic.List<object> : null);
                if (saves == null) { Console.Error.WriteLine("--saves: not a reviewed set of saves"); return 2; }
            }
            var r = CcsBackup.Engine.Admission.Admit(CcsBackup.Library.Settings.Load(Arg("--settings")), hwid, op, Arg("--subject") ?? "", preview: Array.IndexOf(a, "--preview") >= 0, saves: saves);
            Console.Out.Write(CcsBackup.Json.Write(r.ToJson())); Console.Out.Flush();
            return r.Ok ? 0 : 1;
        }
    }
}
