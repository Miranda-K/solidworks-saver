// Keeps dated copies of files, one folder per original file.

using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

public class BackupStore
{
    readonly string root;
    readonly int keep;

    public BackupStore(string root, int keep)
    {
        this.root = root;
        this.keep = keep;
    }

    // Copies the version on disk, which is the one the save is about to replace.
    public string BackUp(string path)
    {
        if (!File.Exists(path)) return null;

        string folder = FolderFor(path);
        Directory.CreateDirectory(folder);
        string stamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss-fff", CultureInfo.InvariantCulture);
        string target = Path.Combine(folder,
            Path.GetFileNameWithoutExtension(path) + "_" + stamp + Path.GetExtension(path));

        try
        {
            // The CAD program may have the file open, so allow sharing.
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

    // Like BackUp, but makes no copy if the newest backup already matches the file.
    // Returns null when no copy was made.
    public string BackUpIfChanged(string path)
    {
        string newest = NewestBackup(path);
        return newest != null && SameContent(path, newest) ? null : BackUp(path);
    }

    string NewestBackup(string path)
    {
        string folder = FolderFor(path);
        if (!Directory.Exists(folder)) return null;
        return Directory.GetFiles(folder).OrderByDescending(f => f, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
    }

    static bool SameContent(string a, string b)
    {
        if (new FileInfo(a).Length != new FileInfo(b).Length) return false;
        using (var sha = SHA256.Create())
        using (var first = new FileStream(a, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var second = new FileStream(b, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            return sha.ComputeHash(first).SequenceEqual(sha.ComputeHash(second));
    }

    string FolderFor(string path)
    {
        return Path.Combine(root, Path.GetFileName(path) + " " + ShortHash(Path.GetDirectoryName(path)));
    }

    public void Prune(string newest)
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

    public static void Discard(string backup)
    {
        try
        {
            if (backup != null) File.Delete(backup);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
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
