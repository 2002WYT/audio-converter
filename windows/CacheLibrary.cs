using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

internal sealed class CacheFile
{
    internal readonly string Path;
    internal readonly string Title;
    internal readonly string Artist;
    internal readonly DateTime Modified;
    internal string Status = "待检查";

    internal CacheFile(FileInfo file, string title, string artist = null)
    {
        Path = file.FullName;
        Title = title;
        Artist = artist;
        Modified = file.LastWriteTimeUtc;
    }
}

internal static class CacheLibrary
{
    private const string Settings = @"Software\AudioConverter";
    private static readonly string[] CloudFolders = {
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"NetEase\CloudMusic"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"NetEase\CloudMusic")
    };

    private static readonly HashSet<string> SkippedDirectories = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
        "$Recycle.Bin", "System Volume Information", ".git", "node_modules"
    };

    internal static string[] Locations()
    {
        var found = new List<string>();
        try
        {
            using (var key = Registry.CurrentUser.OpenSubKey(Settings))
                if (key != null) found.Add(key.GetValue("CacheDirectory") as string);
        }
        catch (System.Security.SecurityException) { }
        catch (UnauthorizedAccessException) { }
        foreach (string home in CloudFolders)
        {
            string cache = Path.Combine(home, "Cache");
            if (ContainsCache(cache) || ContainsCache(Path.Combine(cache, "Cache"))) found.Add(cache);
        }
        return found.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    internal static IEnumerable<string> SearchRoots()
    {
        yield return Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        yield return Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        yield return Environment.GetFolderPath(Environment.SpecialFolder.MyMusic);
        yield return Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        yield return Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(profile))
        {
            yield return Path.Combine(profile, "Downloads");
            yield return profile;
        }
        foreach (DriveInfo drive in DriveInfo.GetDrives())
        {
            if ((drive.DriveType == DriveType.Fixed || drive.DriveType == DriveType.Removable) && drive.IsReady)
                yield return drive.RootDirectory.FullName;
        }
    }

    internal static void Discover(IEnumerable<string> roots, IEnumerable<string> known, Action<string> found,
        CancellationToken cancellation)
    {
        var directories = new HashSet<string>(known.Select(DirectoryKey), StringComparer.OrdinalIgnoreCase);
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pending = new Queue<string>();
        foreach (string root in roots.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase)) pending.Enqueue(root);
        string windows = DirectoryKey(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string profiles = string.IsNullOrEmpty(profile) ? null : Path.GetDirectoryName(profile);
        while (pending.Count != 0)
        {
            cancellation.ThrowIfCancellationRequested();
            string folder = pending.Dequeue();
            string key = DirectoryKey(folder);
            if (!visited.Add(key) || directories.Contains(key) || key.Equals(windows, StringComparison.OrdinalIgnoreCase)
                    || key.Equals(profiles, StringComparison.OrdinalIgnoreCase)) continue;

            bool hasCache = false;
            try
            {
                foreach (var item in new DirectoryInfo(folder).EnumerateFileSystemInfos())
                {
                    cancellation.ThrowIfCancellationRequested();
                    var child = item as DirectoryInfo;
                    if (child != null)
                    {
                        // Search only real directories here; redirected standard folders are already included as roots.
                        if (!SkippedDirectories.Contains(child.Name) && (child.Attributes & FileAttributes.ReparsePoint) == 0)
                            pending.Enqueue(child.FullName);
                    }
                    else if (!hasCache && LooksLikeCache(item.FullName)) hasCache = true;
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            if (hasCache && directories.Add(key)) found(folder);
        }
    }

    private static bool ContainsCache(string folder)
    {
        if (!Directory.Exists(folder)) return false;
        try { return Directory.EnumerateFiles(folder).Any(LooksLikeCache); }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    private static bool LooksLikeCache(string path)
    {
        if (!AudioConverter.Supported(path)) return false;
        if (AudioConverter.CacheTrackId(Path.GetFileName(path)).Length != 0) return true;
        if (!Path.GetExtension(path).Equals(".ncm", StringComparison.OrdinalIgnoreCase)) return false;
        try
        {
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                var header = new byte[8];
                return file.Read(header, 0, header.Length) == header.Length && Encoding.ASCII.GetString(header) == "CTENFDAM";
            }
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    private static string DirectoryKey(string path)
    {
        return path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }

    internal static void Remember(string folder)
    {
        try
        {
            using (var key = Registry.CurrentUser.CreateSubKey(Settings))
                if (key != null) key.SetValue("CacheDirectory", folder);
        }
        catch (System.Security.SecurityException) { }
        catch (UnauthorizedAccessException) { }
    }

    internal static CacheFile[] Read(string folder, CancellationToken cancellation)
    {
        var pending = new Stack<string>();
        var found = new List<FileInfo>();
        pending.Push(folder);
        while (pending.Count != 0)
        {
            cancellation.ThrowIfCancellationRequested();
            var current = new DirectoryInfo(pending.Pop());
            try
            {
                found.AddRange(current.EnumerateFiles().Where(file => AudioConverter.Supported(file.Name)));
                foreach (var child in current.EnumerateDirectories())
                    if ((child.Attributes & FileAttributes.ReparsePoint) == 0) pending.Push(child.FullName);
            }
            catch (IOException) { if (current.FullName == folder) throw; }
            catch (UnauthorizedAccessException) { if (current.FullName == folder) throw; }
        }

        string database = CloudFolders.Select(home => Path.Combine(home, @"Library\webdb.dat"))
            .FirstOrDefault(File.Exists);
        var tracks = new Dictionary<string, TrackInfo>();
        using (var titles = TrackTitles.Open(database))
        {
            return found.OrderByDescending(file => file.LastWriteTimeUtc).Select(file => {
                cancellation.ThrowIfCancellationRequested();
                string id = AudioConverter.CacheTrackId(file.Name);
                if (id.Length == 0) return new CacheFile(file, Path.GetFileNameWithoutExtension(file.Name));
                TrackInfo track;
                if (!tracks.TryGetValue(id, out track))
                {
                    track = titles == null ? new TrackInfo() : titles.Find(id);
                    tracks.Add(id, track);
                }
                return new CacheFile(file, track.Title ?? "歌曲 ID " + id, track.Artist);
            }).ToArray();
        }
    }

    private sealed class TrackInfo
    {
        internal string Title;
        internal string Artist;
    }

    private sealed class TrackTitles : IDisposable
    {
        private IntPtr database;
        private readonly IntPtr[] statements = new IntPtr[2];

        private TrackTitles(IntPtr database)
        {
            this.database = database;
            sqlite3_busy_timeout(database, 120);
            string[] tables = { "dbTrack", "historyTracks" };
            for (int index = 0; index < tables.Length; index++)
            {
                string query = "SELECT json_extract(jsonStr, '$.name'), "
                    + "(SELECT group_concat(CASE type WHEN 'object' THEN json_extract(value, '$.name') "
                    + "WHEN 'text' THEN value END, ' / ') FROM json_each("
                    + "COALESCE(json_extract(jsonStr, '$.artists'), json_extract(jsonStr, '$.ar'), '[]'))) "
                    + "FROM " + tables[index] + " WHERE id = ?1 AND json_valid(jsonStr)";
                sqlite3_prepare_v2(database, Utf8(query), -1, out statements[index], IntPtr.Zero);
            }
        }

        internal static TrackTitles Open(string path)
        {
            if (path == null) return null;
            IntPtr database = IntPtr.Zero;
            try
            {
                if (sqlite3_open_v2(Utf8(path), out database, 1, IntPtr.Zero) == 0)
                    return new TrackTitles(database);
            }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
            if (database != IntPtr.Zero) sqlite3_close(database);
            return null;
        }

        internal TrackInfo Find(string id)
        {
            var track = new TrackInfo();
            foreach (IntPtr statement in statements)
            {
                if (statement == IntPtr.Zero) continue;
                sqlite3_bind_text(statement, 1, Utf8(id), -1, new IntPtr(-1));
                if (sqlite3_step(statement) == 100)
                {
                    if (track.Title == null) track.Title = ReadText(statement, 0);
                    if (track.Artist == null) track.Artist = ReadText(statement, 1);
                }
                sqlite3_reset(statement);
                if (track.Title != null && track.Artist != null) break;
            }
            return track;
        }

        private static string ReadText(IntPtr statement, int column)
        {
            string value = Marshal.PtrToStringUni(sqlite3_column_text16(statement, column));
            return string.IsNullOrWhiteSpace(value) ? null : value;
        }

        public void Dispose()
        {
            foreach (IntPtr statement in statements)
                if (statement != IntPtr.Zero) sqlite3_finalize(statement);
            sqlite3_close(database);
            database = IntPtr.Zero;
        }

        private static byte[] Utf8(string value) { return Encoding.UTF8.GetBytes(value + '\0'); }

        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_open_v2(byte[] file, out IntPtr db, int flags, IntPtr vfs);
        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_close(IntPtr db);
        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_busy_timeout(IntPtr db, int milliseconds);
        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_prepare_v2(IntPtr db, byte[] sql, int length, out IntPtr statement, IntPtr tail);
        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_bind_text(IntPtr statement, int index, byte[] value, int length, IntPtr destructor);
        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_step(IntPtr statement);
        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr sqlite3_column_text16(IntPtr statement, int column);
        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_reset(IntPtr statement);
        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_finalize(IntPtr statement);
    }
}
