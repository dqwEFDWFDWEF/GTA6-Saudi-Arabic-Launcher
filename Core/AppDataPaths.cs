using System;
using System.IO;

namespace DaleelHub.Core;

/// <summary>Resolves the local data root and carries settings/playlists over from the old launcher folder once.</summary>
public static class AppDataPaths
{
    public const string FolderName = "DaleelHub";
    private const string LegacyFolderName = "Gta6SaudiLauncher";
    private static readonly object Gate = new();
    private static bool _checked;

    public static string Root
    {
        get
        {
            EnsureMigrated();
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), FolderName);
        }
    }

    public static void EnsureMigrated()
    {
        lock (Gate)
        {
            if (_checked) return;
            _checked = true;

            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string legacy = Path.Combine(local, LegacyFolderName);
            if (!Directory.Exists(legacy)) return;
            string current = Path.Combine(local, FolderName);
            try { Directory.CreateDirectory(current); } catch { return; }
            CopyMissing(legacy, current);
        }
    }

    private static void CopyMissing(string from, string to)
    {
        try
        {
            foreach (string file in Directory.EnumerateFiles(from))
            {
                string dst = Path.Combine(to, Path.GetFileName(file));
                if (File.Exists(dst)) continue;
                try { File.Copy(file, dst, overwrite: false); } catch { }
            }
            foreach (string dir in Directory.EnumerateDirectories(from))
            {
                string dst = Path.Combine(to, Path.GetFileName(dir));
                try { Directory.CreateDirectory(dst); } catch { continue; }
                CopyMissing(dir, dst);
            }
        }
        catch { }
    }
}
