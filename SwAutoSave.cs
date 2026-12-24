// SolidWorks and KiCad auto-save. Runs beside them and saves changed files on a timer.
// Before each save, the previous version is copied to
//   Documents\SolidWorks AutoSave Backups
//   Documents\KiCad AutoSave Backups
//
// Usage: SwAutoSave.exe [minutes between saves] [backups to keep per file] [KiCad projects folder]
//
// Written for the C# 5 compiler that ships with Windows, so nothing needs installing.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

public static class Program
{
    const int DefaultMinutes = 5;
    const int DefaultBackups = 30;
    const int PollSeconds = 5;
    const int RetrySeconds = 15;     // after a file could not be saved yet
    const int IdleSeconds = 3;       // wait for a short pause in mouse and keyboard use
    const int MaxIdleWaitSeconds = 60;

    [StructLayout(LayoutKind.Sequential)]
    struct LastInputInfo { public uint Size; public uint Time; }

    [DllImport("user32.dll")]
    static extern bool GetLastInputInfo(ref LastInputInfo info);

    [STAThread]
    static int Main(string[] args)
    {
        int minutes = DefaultMinutes, backups = DefaultBackups;
        if ((args.Length > 0 && (!int.TryParse(args[0], out minutes) || minutes < 1 || minutes > 1440)) ||
            (args.Length > 1 && (!int.TryParse(args[1], out backups) || backups < 1)))
        {
            Console.WriteLine("Usage: SwAutoSave.exe [minutes, 1 to 1440] [backups to keep, 1 or more] [KiCad projects folder]");
            return 1;
        }

        bool first;
        using (var mutex = new Mutex(true, "SwAutoSave_SingleInstance", out first))
        {
            if (!first)
            {
                Console.WriteLine("Auto-save is already running in another window.");
                return 1;
            }

            string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            string solidWorksRoot = Path.Combine(documents, "SolidWorks AutoSave Backups");
            string kiCadRoot = Path.Combine(documents, "KiCad AutoSave Backups");
            string kiCadFolder = args.Length > 2 && args[2].Trim() != "" ? args[2] : documents;
            if (!Directory.Exists(kiCadFolder))
            {
                Console.WriteLine("The KiCad projects folder does not exist: " + kiCadFolder);
                return 1;
            }

            var savers = new CadSaver[]
            {
                new SolidWorksSaver(new BackupStore(solidWorksRoot, backups), Log),
                new KiCadSaver(new BackupStore(kiCadRoot, backups), kiCadFolder, Log)
            };

            Log("Auto-save is on. Saving every " + minutes + " min, keeping " + backups + " backups per file.");
            Log("Backups: " + solidWorksRoot);
            Log("         " + kiCadRoot);
            Log("Leave this window open (you can minimize it). Close it to stop auto-saving.");

            Run(savers, TimeSpan.FromMinutes(minutes));
            GC.KeepAlive(mutex);
        }
        return 0;
    }

    // Each program has its own schedule, so one being busy does not affect the other.
    class Job
    {
        public CadSaver Saver;
        public DateTime Due;
        public bool? Running;
    }

    static void Run(IEnumerable<CadSaver> savers, TimeSpan interval)
    {
        var jobs = savers.Select(s => new Job { Saver = s, Due = DateTime.UtcNow + interval }).ToList();

        while (true)
        {
            Thread.Sleep(PollSeconds * 1000);

            bool ran = false;
            foreach (Job job in jobs)
            {
                DateTime now = DateTime.UtcNow;
                if (now < job.Due) continue;
                if (IdleTime() < TimeSpan.FromSeconds(IdleSeconds) &&
                    now < job.Due.AddSeconds(MaxIdleWaitSeconds)) continue;

                RunJob(job, interval);
                ran = true;
            }

            if (ran)
            {
                // Let go of SolidWorks between saves so it can close normally.
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
        }
    }

    static void RunJob(Job job, TimeSpan interval)
    {
        string name = job.Saver.Name;
        bool running = false, finished = true;
        try
        {
            finished = job.Saver.SaveAll(out running);
        }
        catch (Exception e)
        {
            // Usually the program is busy or has a dialog open.
            running = true;
            finished = false;
            Log(name + " is busy, will try again shortly. (" + e.Message + ")");
        }

        if (job.Running != running)
        {
            Log(running ? "Connected to " + name + "." : name + " is not running. Waiting for it.");
            job.Running = running;
        }
        job.Due = DateTime.UtcNow + (finished ? interval : TimeSpan.FromSeconds(RetrySeconds));
    }

    static TimeSpan IdleTime()
    {
        var info = new LastInputInfo();
        info.Size = (uint)Marshal.SizeOf(typeof(LastInputInfo));
        if (!GetLastInputInfo(ref info)) return TimeSpan.MaxValue;
        return TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - info.Time));
    }

    static void Log(string message)
    {
        Console.WriteLine(DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + "  " + message);
    }
}
