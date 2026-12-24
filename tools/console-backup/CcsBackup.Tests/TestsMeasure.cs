// Classic Cart Studio console backup engine: PC-side timing on synthetic data. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
//
//   CcsBackup.Tests --measure --fixtures DIR --work DIR [--runs N]
//
// One backup of a simulated console of full size (the synthetic fixtures; two copies), timed by the engine's own progress phases, then
// the backup file verified N times and hashed N times. What it measures is this PC's work on the bytes (hashing, packing, checking,
// copying). It measures nothing about a console or its USB link: a simulated console is a folder, read at the drive's speed.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using CcsBackup.Archive;
using CcsBackup.Engine;
using CcsBackup.Library;

namespace CcsBackup.Tests
{
    static partial class Program
    {
        internal static int MeasureCli(string[] args)
        {
            int runs = int.TryParse(Arg(args, "--runs"), out var n) && n > 0 ? n : 3;
            if (Fx == null || Work == null) { Console.Error.WriteLine("usage: --measure --fixtures DIR --work DIR [--runs N]"); return 2; }
            Directory.CreateDirectory(Work);
            string F(double s) => s.ToString("0.00", CultureInfo.InvariantCulture);
            string Mb(long b) => (b / 1e6).ToString("0.0", CultureInfo.InvariantCulture);
            string Rate(long b, double s) => s > 0 ? (b / 1e6 / s).ToString("0", CultureInfo.InvariantCulture) : "-";

            var console = Console_("modified-noorig");
            var s = SettingsIn(NewDir("measure"));
            var sw = Stopwatch.StartNew(); var spent = new Dictionary<string, double>(); var order = new List<string>();
            string phase = null; double since = 0; long read = 0; var gate = new object();
            var o = Backup(console, s, ctx => ctx.Progress = p =>
            {
                lock (gate)
                {
                    double now = sw.Elapsed.TotalSeconds;
                    if (phase != null) spent[phase] = (spent.TryGetValue(phase, out var had) ? had : 0) + now - since;
                    if (p.Phase != null && !order.Contains(p.Phase)) order.Add(p.Phase);
                    phase = p.Phase; since = now;
                    if (p.Phase == "read" && p.Total > read) read = p.Total;
                }
            });
            double whole = sw.Elapsed.TotalSeconds;
            lock (gate) if (phase != null) spent[phase] = (spent.TryGetValue(phase, out var had) ? had : 0) + whole - since;
            if (o.State != "complete") { Console.Error.WriteLine("the backup did not complete: " + o.State + " " + o.Problem); return 1; }
            long size = new FileInfo(o.PrimaryPath).Length;

            Console.WriteLine("simulated console (synthetic, full size), two copies; work folder on " + Path.GetPathRoot(Path.GetFullPath(Work)));
            Console.WriteLine("bytes read from the console: " + read.ToString("N0", CultureInfo.InvariantCulture) + " (" + Mb(read) + " MB); backup file: " + size.ToString("N0", CultureInfo.InvariantCulture) + " (" + Mb(size) + " MB)");
            Console.WriteLine("backup, by the engine's phases (seconds):");
            foreach (var k in order) Console.WriteLine("  " + k.PadRight(10) + F(spent[k]).PadLeft(8));
            Console.WriteLine("  " + "total".PadRight(10) + F(whole).PadLeft(8));

            var verify = new List<double>(); Verification v = null;
            for (int i = 0; i < runs; i++) { var t = Stopwatch.StartNew(); v = Verifier.VerifyFile(o.PrimaryPath); verify.Add(t.Elapsed.TotalSeconds); if (!v.Ok) { Console.Error.WriteLine("the backup file did not verify"); return 1; } }
            Console.WriteLine("one complete verification of the backup file (its members, then the whole file: " + Mb(v.Members.Values.Sum(m => m.size) + size) + " MB hashed): "
                + string.Join(", ", verify.Select(F)) + " s; best " + F(verify.Min()) + " s = " + Rate(v.Members.Values.Sum(m => m.size) + size, verify.Min()) + " MB/s");
            var hash = new List<double>(); string sha = null;
            for (int i = 0; i < runs; i++) { var t = Stopwatch.StartNew(); sha = Durable.HashFile(o.PrimaryPath).sha256; hash.Add(t.Elapsed.TotalSeconds); }
            Console.WriteLine("the whole file hashed once (" + Mb(size) + " MB): " + string.Join(", ", hash.Select(F)) + " s; best " + F(hash.Min()) + " s = " + Rate(size, hash.Min()) + " MB/s");
            Console.WriteLine("whole-file SHA-256 equal to the verification's: " + (sha == v.ArchiveSha256 ? "yes" : "NO"));
            MeasureMore(o.PrimaryPath, runs, F);
            return sha == v.ArchiveSha256 ? 0 : 1;
        }

        /// <summary>the complete check asked for several times while the file is kept open, as a plan's confirmation asks (Evidence.Hold)</summary>
        static void MeasureMore(string backup, int runs, Func<double, string> f)
        {
            var t = Stopwatch.StartNew(); int passes, reused;
            using (var hold = new Evidence.Hold()) { for (int i = 0; i < 4; i++) hold.Verify(backup); passes = hold.Passes; reused = hold.Reused; }
            Console.WriteLine("the complete check asked for four times while the file is held (as at a confirmation): " + f(t.Elapsed.TotalSeconds) + " s; read completely " + passes + " time(s), " + reused + " answered from that reading");
        }
    }
}
