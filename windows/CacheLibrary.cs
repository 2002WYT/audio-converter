using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

internal static class CacheLibrary
{
    private const string Settings = @"Software\AudioConverter";
    private static readonly string[] CloudFolders = {
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"NetEase\CloudMusic"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"NetEase\CloudMusic")
    };

    // Probe known library locations only. Walking entire drives on every refresh also
    // visits unrelated applications and can keep slow/removable disks busy for minutes.
    private static IEnumerable<string> Candidates()
    {
        string saved = null;
        try
        {
            using (var key = Registry.CurrentUser.OpenSubKey(Settings))
                if (key != null) saved = key.GetValue("CacheDirectory") as string;
        }
        catch (IOException) { }
        catch (System.Security.SecurityException) { }
        catch (UnauthorizedAccessException) { }
        if (!string.IsNullOrWhiteSpace(saved)) yield return saved;
        foreach (string home in CloudFolders) yield return Path.Combine(home, "Cache");

        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var roots = new List<string> {
            Environment.GetFolderPath(Environment.SpecialFolder.MyMusic),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Path.Combine(profile, "Downloads"), profile
        };
        foreach (DriveInfo drive in DriveInfo.GetDrives())
        {
            if (drive.DriveType == DriveType.Fixed && drive.IsReady)
                roots.Add(drive.RootDirectory.FullName);
        }
        foreach (string root in roots.Where(Path.IsPathRooted))
            foreach (string name in new[] { "CloudMusic", @"NetEase\CloudMusic", "网易云音乐", "网易云", @"Music\CloudMusic" })
                yield return Path.Combine(root, name);
    }

    internal static string[] Locations(CancellationToken cancellation)
    {
        try { return Locate(Candidates(), cancellation); }
        catch (IOException) { return new string[0]; }
        catch (UnauthorizedAccessException) { return new string[0]; }
        catch (System.Security.SecurityException) { return new string[0]; }
    }

    internal static string[] Locate(IEnumerable<string> candidates, CancellationToken cancellation)
    {
        var found = new List<string>();
        var tried = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string folder in candidates)
        {
            cancellation.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) continue;
            string path = new DirectoryInfo(folder).FullName;
            if (!tried.Add(path.TrimEnd('\\'))) continue;
            if (Enumerate(path, false, cancellation).Any()) found.Add(path);
        }
        return found.ToArray();
    }

    private static IEnumerable<FileInfo> Enumerate(string folder, bool reportErrors, CancellationToken cancellation)
    {
        var pending = new Stack<DirectoryInfo>();
        var root = new DirectoryInfo(folder);
        pending.Push(root);
        while (pending.Count != 0)
        {
            cancellation.ThrowIfCancellationRequested();
            var current = pending.Pop();
            FileSystemInfo[] children;
            try { children = current.GetFileSystemInfos(); }
            catch (IOException) { if (reportErrors && current == root) throw; continue; }
            catch (UnauthorizedAccessException) { if (reportErrors && current == root) throw; continue; }
            foreach (var child in children)
            {
                cancellation.ThrowIfCancellationRequested();
                if ((child.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                var subfolder = child as DirectoryInfo;
                if (subfolder != null) pending.Push(subfolder);
                else if (AudioConverter.Supported(child.Name)) yield return (FileInfo)child;
            }
        }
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
        var found = Enumerate(folder, true, cancellation).OrderByDescending(f => f.LastWriteTimeUtc).ToArray();
        if (found.Length == 0) return new CacheFile[0];
        string database = CloudFolders.Select(home => Path.Combine(home, @"Library\webdb.dat"))
            .FirstOrDefault(File.Exists);
        var tracks = new Dictionary<string, TrackInfo>();
        using (var titles = TrackTitles.Open(database))
        {
            if (titles != null)
            {
                foreach (var file in found)
                {
                    cancellation.ThrowIfCancellationRequested();
                    string trackId = AudioConverter.CacheTrackId(file.Name);
                    if (trackId.Length != 0 && !tracks.ContainsKey(trackId)) tracks.Add(trackId, titles.Find(trackId));
                }
                if (tracks.Values.Any(t => t.Title == null || t.Artist == null))
                    titles.FillMissing(tracks, cancellation);
            }
            var downloads = titles == null || !found.Any(f => f.Extension.Equals(".ncm", StringComparison.OrdinalIgnoreCase))
                ? null : titles.Downloads(cancellation);
            return found.Select(file => {
                cancellation.ThrowIfCancellationRequested();
                string id = AudioConverter.CacheTrackId(file.Name);
                if (id.Length == 0)
                {
                    TrackInfo download;
                    if (downloads != null && downloads.TryGetValue(DownloadKey(file.Name, file.Length), out download)
                        && download != null)
                        return new CacheFile(file, download.Title, download.Artist, download.Quality);
                    return new CacheFile(file);
                }
                TrackInfo track;
                if (!tracks.TryGetValue(id, out track)) track = new TrackInfo();
                return new CacheFile(file, track.Title ?? "歌曲 ID " + id, track.Artist);
            }).ToArray();
        }
    }

    private static string DownloadKey(string name, long bytes)
    {
        return Path.GetFileName(name) + "|" + bytes;
    }

    private sealed class TrackInfo
    {
        internal string Title;
        internal string Artist;
        internal string Quality;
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

        // The main library and recent-history tables only cover a subset of
        // the user's files. Read the local song-detail responses once per scan.
        internal void FillMissing(Dictionary<string, TrackInfo> tracks, CancellationToken cancellation)
        {
            const string sql = "SELECT json_extract(s.value, '$.id'), json_extract(s.value, '$.name'), "
                + "(SELECT group_concat(json_extract(a.value,'$.name'), ' / ') FROM json_each("
                + "COALESCE(json_extract(s.value,'$.ar'),json_extract(s.value,'$.artists'),'[]')) a WHERE a.type='object') "
                + "FROM requestCache r, json_each(CASE WHEN json_valid(json_extract(r.jsonStr,'$.cache')) "
                + "THEN json_extract(r.jsonStr,'$.cache') END, '$.songs') s "
                + "WHERE r.id LIKE '%song/detail%' AND json_valid(r.jsonStr) AND s.type='object'";
            IntPtr statement;
            if (sqlite3_prepare_v2(database, Utf8(sql), -1, out statement, IntPtr.Zero) != 0) return;
            try
            {
                while (sqlite3_step(statement) == 100)
                {
                    cancellation.ThrowIfCancellationRequested();
                    string id = ReadText(statement, 0);
                    TrackInfo track;
                    if (id == null || !tracks.TryGetValue(id, out track)) continue;
                    if (track.Title == null) track.Title = ReadText(statement, 1);
                    if (track.Artist == null) track.Artist = ReadText(statement, 2);
                }
            }
            finally { sqlite3_finalize(statement); }
        }

        // A song ID can have several encodings. Only trust an unambiguous
        // download record with the same file name AND byte size.
        internal Dictionary<string, TrackInfo> Downloads(CancellationToken cancellation)
        {
            var rows = new Dictionary<string, TrackInfo>(StringComparer.OrdinalIgnoreCase);
            const string query = "SELECT newRelativePath, size, trackName, artistName, "
                + "json_extract(jsonStr,'$.bitrate'), json_extract(jsonStr,'$.realSuffix') "
                + "FROM offlineTrack WHERE json_valid(jsonStr) AND size > 0";
            IntPtr statement;
            if (sqlite3_prepare_v2(database, Utf8(query), -1, out statement, IntPtr.Zero) != 0) return rows;
            try
            {
                while (sqlite3_step(statement) == 100)
                {
                    cancellation.ThrowIfCancellationRequested();
                    string path = ReadText(statement, 0);
                    long size;
                    if (path == null || path.IndexOfAny(Path.GetInvalidPathChars()) >= 0
                        || !long.TryParse(ReadText(statement, 1), out size)) continue;
                    string key = DownloadKey(path, size);
                    rows[key] = rows.ContainsKey(key) ? null : new TrackInfo {
                        Title = ReadText(statement, 2), Artist = ReadText(statement, 3),
                        Quality = CacheFile.DownloadQuality(ReadText(statement, 4), ReadText(statement, 5))
                    };
                }
            }
            finally { sqlite3_finalize(statement); }
            return rows;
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
