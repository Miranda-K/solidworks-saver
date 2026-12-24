// Saves changed SolidWorks documents through the SolidWorks COM interface.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

public class SolidWorksSaver : CadSaver
{
    const int SaveSilently = 1; // swSaveAsOptions_Silent

    public SolidWorksSaver(BackupStore backups, Action<string> log) : base(backups, log) { }

    public override string Name { get { return "SolidWorks"; } }

    class Doc
    {
        public dynamic Model;
        public string Path;
    }

    public override bool SaveAll(out bool running)
    {
        object app;
        try
        {
            app = Marshal.GetActiveObject("SldWorks.Application");
        }
        catch (COMException)
        {
            running = false;
            return true;
        }
        running = true;
        return SaveDocuments(app);
    }

    bool SaveDocuments(dynamic app)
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

            backup = backups.BackUp(doc.Path);

            int errors = 0, warnings = 0;
            bool ok = (bool)doc.Model.Save3(SaveSilently, ref errors, ref warnings);
            if (!ok)
            {
                BackupStore.Discard(backup);
                Notice(doc.Path, "Could not save " + name + " (SolidWorks error code " + errors + "). Will retry.");
                return false;
            }
        }
        catch (Exception e)
        {
            BackupStore.Discard(backup);
            Notice(doc.Path, "Could not save " + name + ". Will retry. (" + e.Message + ")");
            return false;
        }

        ClearNotice(doc.Path);
        log("Saved " + name);
        try
        {
            if (backup != null) backups.Prune(backup);
        }
        catch (Exception e)
        {
            log("Could not remove old backups of " + name + ". (" + e.Message + ")");
        }
        return true;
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
}
