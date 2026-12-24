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

        string folder = Path.Combine(root, Path.GetFileName(path) + " " + ShortHash(Path.GetDirectoryName(path)));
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
