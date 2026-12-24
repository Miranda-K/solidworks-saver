// Saves changed KiCad schematics and boards. Needs KiCad's menus to be in English.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

public class KiCadSaver : CadSaver
{
    const int SaveTimeoutSeconds = 20;

    readonly KiCadFiles files;

    public KiCadSaver(BackupStore backups, string searchFolder, Action<string> log) : base(backups, log)
    {
        files = new KiCadFiles(searchFolder);
    }

    public override string Name { get { return "KiCad"; } }

    public override bool SaveAll(out bool running)
    {
        bool allSaved = true;
        foreach (KiCadWindow window in KiCadWindow.FindEditors(out running))
            if (window.Modified && !SaveOne(window)) allSaved = false;
        return allSaved;
    }

    // Returns false if the file should be retried soon.
    bool SaveOne(KiCadWindow window)
    {
        string name = window.Document + (window.IsBoard ? " (board)" : " (schematic)");
        if (window.NeverSaved)
        {
            Notice(name, name + " has never been saved. Press Ctrl+S once, then auto-save takes over.");
            return true;
        }
        if (window.ReadOnly)
        {
            Notice(name, name + " is read-only, skipping it.");
            return true;
        }
        if (window.HasDialog || window.IsBusy)
        {
            Notice(name, name + " is busy or has a dialog open. It will be saved afterwards.");
            return false;
        }

        try
        {
            List<string> targets = files.Find(window);
            if (targets.Count == 0)
            {
                Notice(name, "Could not find the folder for " + name + ", so it was not saved. " +
                    "Set KICAD_FOLDER in Start AutoSave.bat to the folder with your KiCad projects.");
                return true;
            }

            // KiCad shows an error dialog if any file it needs to write is read-only.
            string locked = targets.FirstOrDefault(f => (File.GetAttributes(f) & FileAttributes.ReadOnly) != 0);
            if (locked != null)
            {
                Notice(name, Path.GetFileName(locked) + " is read-only, so " + name + " was not saved.");
                return true;
            }

            // These backups are kept even if the save fails, because KiCad may still finish it later.
            foreach (string target in targets)
            {
                string backup = backups.BackUpIfChanged(target);
                if (backup != null) backups.Prune(backup);
            }

            if (!window.RequestSave())
            {
                Notice(name, "Could not use Save in KiCad for " + name + ". Check that Save is set to Ctrl+S " +
                    "and that KiCad is not running as administrator.");
                return true;
            }
        }
        catch (Exception e)
        {
            Notice(name, "Could not save " + name + ". Will retry. (" + e.Message + ")");
            return false;
        }

        // KiCad removes the "*" from the title once everything is written.
        DateTime deadline = DateTime.UtcNow.AddSeconds(SaveTimeoutSeconds);
        while (DateTime.UtcNow < deadline)
        {
            Thread.Sleep(200);
            if (!window.IsOpen) return true;
            if (window.ReadTitle() && !window.Modified)
            {
                ClearNotice(name);
                log("Saved " + name);
                return true;
            }
            if (window.HasDialog) break;
        }
        Notice(name, "KiCad did not finish saving " + name + ". Check KiCad for a message. Will retry.");
        return false;
    }
}
