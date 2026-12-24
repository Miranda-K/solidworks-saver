// What the timer needs from each CAD program.

using System;
using System.Collections.Generic;

public abstract class CadSaver
{
    protected readonly BackupStore backups;
    protected readonly Action<string> log;
    readonly Dictionary<string, string> lastNotice = new Dictionary<string, string>();

    protected CadSaver(BackupStore backups, Action<string> log)
    {
        this.backups = backups;
        this.log = log;
    }

    public abstract string Name { get; }

    // Saves everything that changed. "running" says whether the program is open.
    // Returns false if a changed file still needs saving and should be retried soon.
    public abstract bool SaveAll(out bool running);

    // Logs a message once, not on every retry.
    protected void Notice(string key, string message)
    {
        string previous;
        if (lastNotice.TryGetValue(key, out previous) && previous == message) return;
        lastNotice[key] = message;
        log(message);
    }

    protected void ClearNotice(string key)
    {
        lastNotice.Remove(key);
    }
}
