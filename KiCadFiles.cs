// Works out which files on disk belong to an open KiCad editor.
//
// The window title only has the file name. KiCad keeps a lock file named like
// "~name.kicad_pcb.lck" beside each open board or main schematic, which gives the folder.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

public class KiCadFiles
{
    const int MaxDepth = 8;

    readonly string searchFolder;
    readonly HashSet<string> projectFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    public KiCadFiles(string searchFolder)
    {
        this.searchFolder = searchFolder;
    }

    // Returns the files a save may replace, or an empty list if the project was not found.
    // If several open projects have a file with this name, all of them are included.
    public List<string> Find(KiCadWindow window)
    {
        List<string> files = FindIn(projectFolders, window);
        if (files.Count > 0) return files;

        projectFolders.UnionWith(RecentFolders());
        files = FindIn(projectFolders, window);
        if (files.Count > 0) return files;

        projectFolders.UnionWith(Folders(searchFolder, 0).Where(f => IsLocked(f, "*")));
        return FindIn(projectFolders, window);
    }

    static List<string> FindIn(IEnumerable<string> folders, KiCadWindow window)
    {
        var files = new List<string>();
        foreach (string folder in folders)
        {
            if (!Directory.Exists(folder)) continue;
            if (window.IsBoard)
            {
                string board = Path.Combine(folder, window.Document + ".kicad_pcb");
                if (!File.Exists(board) || !File.Exists(LockFor(board))) continue;
                files.Add(board);
            }
            else
            {
                // One save writes every sheet in the project, and sheets can be in subfolders.
                if (!IsLocked(folder, "*.kicad_sch")) continue;
                List<string> sheets = Folders(folder, 0).SelectMany(f => List(f, "*.kicad_sch")).ToList();
                if (!sheets.Any(s => Shows(window.Document, Path.GetFileNameWithoutExtension(s)))) continue;
                files.AddRange(sheets);
            }
            files.AddRange(List(folder, "*.kicad_pro"));
        }
        return files.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    // A schematic title is the file name, sometimes followed by the sheet path in brackets.
    static bool Shows(string document, string name)
    {
        return document.Equals(name, StringComparison.OrdinalIgnoreCase)
            || document.StartsWith(name + " [", StringComparison.OrdinalIgnoreCase);
    }

    static string LockFor(string path)
    {
        return Path.Combine(Path.GetDirectoryName(path), "~" + Path.GetFileName(path) + ".lck");
    }

    static bool IsLocked(string folder, string file)
    {
        return List(folder, "~" + file + ".lck").Any(f => f.IndexOf(".kicad_", StringComparison.OrdinalIgnoreCase) >= 0);
    }

    // Folders of recently opened files, from KiCad's own settings.
    static IEnumerable<string> RecentFolders()
    {
        string settings = Environment.GetEnvironmentVariable("KICAD_CONFIG_HOME");
        if (string.IsNullOrEmpty(settings))
            settings = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "kicad");

        var folders = new List<string>();
        foreach (string version in Folders(settings, MaxDepth - 1))
            foreach (string name in new[] { "kicad.json", "eeschema.json", "pcbnew.json" })
            {
                try
                {
                    string file = Path.Combine(version, name);
                    if (!File.Exists(file)) continue;
                    foreach (Match match in Regex.Matches(File.ReadAllText(file),
                        @"""((?:[^""\\]|\\.)*\.kicad_(?:pro|sch|pcb))"""))
                        folders.Add(Path.GetDirectoryName(Path.GetFullPath(Regex.Unescape(match.Groups[1].Value))));
                }
                catch (Exception e)
                {
                    // An unreadable entry only means falling back to the folder search.
                    if (!(e is IOException || e is UnauthorizedAccessException ||
                        e is ArgumentException || e is NotSupportedException)) throw;
                }
            }
        return folders.Where(f => f != null);
    }

    // The folder and everything under it, without hidden folders. OneDrive folders
    // can look like links, so links are followed and the depth limit stops any loops.
    static IEnumerable<string> Folders(string folder, int depth)
    {
        yield return folder;
        if (depth >= MaxDepth) yield break;

        DirectoryInfo[] children;
        try
        {
            children = new DirectoryInfo(folder).GetDirectories();
        }
        catch (IOException) { yield break; }
        catch (UnauthorizedAccessException) { yield break; }

        foreach (DirectoryInfo child in children)
        {
            if (child.Name.StartsWith(".", StringComparison.Ordinal) || child.Name == "node_modules") continue;
            if ((child.Attributes & FileAttributes.Hidden) != 0) continue;
            foreach (string found in Folders(child.FullName, depth + 1)) yield return found;
        }
    }

    static string[] List(string folder, string pattern)
    {
        try
        {
            return Directory.GetFiles(folder, pattern);
        }
        catch (IOException) { return new string[0]; }
        catch (UnauthorizedAccessException) { return new string[0]; }
    }
}
