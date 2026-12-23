// SolidWorks auto-save. Runs beside SolidWorks and saves changed files on a timer.
// Before each save, the previous version is copied to
//   Documents\SolidWorks AutoSave Backups
//
// Usage: SwAutoSave.exe [minutes between saves] [backups to keep per file]
//
// Written for the C# 5 compiler that ships with Windows, so nothing needs installing.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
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
            Console.WriteLine("Usage: SwAutoSave.exe [minutes, 1 to 1440] [backups to keep, 1 or more]");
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

            string root = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "SolidWorks AutoSave Backups");
            var saver = new AutoSaver(root, backups, Log);

            Log("Auto-save is on. Saving every " + minutes + " min, keeping " + backups + " backups per file.");
            Log("Backups: " + root);
            Log("Leave this window open (you can minimize it). Close it to stop auto-saving.");

            Run(saver, TimeSpan.FromMinutes(minutes));
            GC.KeepAlive(mutex);
        }
        return 0;
    }

    static void Run(AutoSaver saver, TimeSpan interval)
    {
        DateTime due = DateTime.UtcNow + interval;
        bool? connected = null;

        while (true)
        {
            Thread.Sleep(PollSeconds * 1000);

            DateTime now = DateTime.UtcNow;
            if (now < due) continue;
            if (IdleTime() < TimeSpan.FromSeconds(IdleSeconds) &&
                now < due.AddSeconds(MaxIdleWaitSeconds)) continue;

            bool found = false, finished = true;
            try
            {
                finished = SaveOnce(saver, out found);
            }
            catch (Exception e)
            {
                // Usually SolidWorks is busy or has a dialog open.
                found = true;
                finished = false;
                Log("SolidWorks is busy, will try again shortly. (" + e.Message + ")");
            }

            if (connected != found)
            {
                Log(found ? "Connected to SolidWorks." : "SolidWorks is not running. Waiting for it.");
                connected = found;
            }
            due = DateTime.UtcNow + (finished ? interval : TimeSpan.FromSeconds(RetrySeconds));

            // Let go of SolidWorks between saves so it can close normally.
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
    }

    static bool SaveOnce(AutoSaver saver, out bool found)
    {
        object app;
        try
        {
            app = Marshal.GetActiveObject("SldWorks.Application");
        }
        catch (COMException)
        {
            found = false;
            return true;
        }
        found = true;
        return saver.SaveAll(app);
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

public class AutoSaver
{
    const int SaveSilently = 1; // swSaveAsOptions_Silent

    readonly string backupRoot;
    readonly int keep;
    readonly Action<string> log;
    readonly Dictionary<string, string> lastNotice = new Dictionary<string, string>();

    public AutoSaver(string backupRoot, int keep, Action<string> log)
    {
        this.backupRoot = backupRoot;
        this.keep = keep;
        this.log = log;
    }

    class Doc
    {
        public dynamic Model;
        public string Path;
    }

    // Returns false if a changed file still needs saving and should be retried soon.
    public bool SaveAll(dynamic app)
    {
        object result = app.GetDocuments();
        var models = result as Array;
        if (models == null) return true;

        var changed = new List<Doc>();
        foreach (object item in models)
        {
            dynamic model = item;
            if (!(bool)model.GetSaveFlag()) continue;

            string path = (string)model.GetPathName();
            if (string.IsNullOrEmpty(path))
            {
                string title = (string)model.GetTitle();
                Notice("new:" + title, "\"" + title + "\" has never been saved. Press Ctrl+S once to name it, then auto-save takes over.");
                continue;
            }
            if ((bool)model.IsOpenedReadOnly())
            {
                Notice(path, Path.GetFileName(path) + " is read-only, skipping it.");
                continue;
            }
            changed.Add(new Doc { Model = model, Path = path });
        }

        // Saving an assembly or drawing can also save the parts it uses. Parts go first so
        // each one is backed up, and assemblies wait if a part could not be saved yet.
        bool allSaved = true;
        foreach (Doc doc in changed.OrderBy(d => Rank(d.Path)))
        {
            if (!allSaved && Rank(doc.Path) > 0) break;
            if (!SaveOne(doc)) allSaved = false;
        }
        return allSaved;
    }

    bool SaveOne(Doc doc)
    {
        string name = Path.GetFileName(doc.Path);
        string backup = null;
        try
        {
            // An assembly saved earlier in this round may have saved this file already.
            if (!(bool)doc.Model.GetSaveFlag()) return true;

            object sketch = doc.Model.GetActiveSketch2();
            if (sketch != null)
            {
                Notice(doc.Path, name + " has a sketch open. It will be saved when you exit the sketch.");
                return false;
            }

            backup = BackUp(doc.Path);

            int errors = 0, warnings = 0;
            bool ok = (bool)doc.Model.Save3(SaveSilently, ref errors, ref warnings);
            if (!ok)
            {
                Discard(backup);
                Notice(doc.Path, "Could not save " + name + " (SolidWorks error code " + errors + "). Will retry.");
                return false;
            }
        }
        catch (Exception e)
        {
            Discard(backup);
            Notice(doc.Path, "Could not save " + name + ". Will retry. (" + e.Message + ")");
            return false;
        }

        lastNotice.Remove(doc.Path);
        log("Saved " + name);
        try
        {
            if (backup != null) Prune(backup);
        }
        catch (Exception e)
        {
            log("Could not remove old backups of " + name + ". (" + e.Message + ")");
        }
        return true;
    }

    // Copies the version on disk, which is the one the save is about to replace.
    string BackUp(string path)
    {
        if (!File.Exists(path)) return null;

        string folder = Path.Combine(backupRoot, Path.GetFileName(path) + " " + ShortHash(Path.GetDirectoryName(path)));
        Directory.CreateDirectory(folder);
        string stamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss-fff", CultureInfo.InvariantCulture);
        string target = Path.Combine(folder,
            Path.GetFileNameWithoutExtension(path) + "_" + stamp + Path.GetExtension(path));

        try
        {
            // SolidWorks has the file open, so allow sharing.
            using (var from = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var to = new FileStream(target, FileMode.CreateNew, FileAccess.Write))
                from.CopyTo(to);
        }
        catch
        {
            Discard(target);
            throw;
        }
        return target;
    }

    void Prune(string newest)
    {
        string extension = Path.GetExtension(newest);
        string stamped = Path.GetFileNameWithoutExtension(newest);
        string prefix = stamped.Substring(0, stamped.Length - "yyyy-MM-dd_HH-mm-ss-fff".Length);

        var old = Directory.GetFiles(Path.GetDirectoryName(newest))
            .Where(f => Path.GetFileName(f).Length == Path.GetFileName(newest).Length
                && Path.GetFileName(f).StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                && f.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(f => f, StringComparer.OrdinalIgnoreCase)
            .Skip(keep);
        foreach (string file in old) File.Delete(file);
    }

    static void Discard(string backup)
    {
        try
        {
            if (backup != null) File.Delete(backup);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    // Logs a message once, not on every retry.
    void Notice(string key, string message)
    {
        string previous;
        if (lastNotice.TryGetValue(key, out previous) && previous == message) return;
        lastNotice[key] = message;
        log(message);
    }

    static int Rank(string path)
    {
        switch ((Path.GetExtension(path) ?? "").ToUpperInvariant())
        {
            case ".SLDASM": return 1;
            case ".SLDDRW": return 2;
            default: return 0;
        }
    }

    // Keeps same-named files from different folders apart.
    static string ShortHash(string text)
    {
        using (var sha = SHA256.Create())
        {
            byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes((text ?? "").ToUpperInvariant()));
            return BitConverter.ToString(hash, 0, 4).Replace("-", "").ToLowerInvariant();
        }
    }
}
