using System;
using System.IO;
using System.Linq;
using System.Threading;

internal static class WindowsLibraryTests
{
    private static void Assert(bool ok, string feature)
    {
        if (!ok) throw new Exception("Failed: " + feature);
        Console.WriteLine("OK  " + feature);
    }

    private static void Main()
    {
        const string digest = "abcdef0123456789abcdef0123456789";
        var high = new CacheFile(new FileInfo("123-320-" + digest + ".uc"), "夜航 (Live)", "微光乐队");
        var low = new CacheFile(new FileInfo("123-128-" + digest + ".uc"), "夜航 (Live)", "微光乐队");
        var download = new CacheFile(new FileInfo("星海 - 春天.ncm"));
        var tracks = new[] { low, download, high };
        Assert(download.Artist == "星海" && download.Title == "春天", "fallback from download name");
        Assert(download.Quality == "未知", "no quality guesses");
        Assert(new CacheFile(new FileInfo("123-3999-" + digest + ".UC")).Quality == "档位 3999", "special tier");
        Assert(CacheFile.DownloadQuality("320000", "mp3") == "320 kbps", "download bitrate");
        Assert(CacheFile.DownloadQuality("999000", "FLAC") == "无损", "format takes precedence");
        Assert(CacheFile.DownloadQuality("999000", null) != "999 kbps", "tiers are not bitrates");
        Assert(LibraryView.Filter(tracks, "微光  ｌｉｖｅ\t夜", null, -1, false).Length == 2, "mixed artist and title");
        Assert(LibraryView.Filter(tracks, "123-320-ABCD", null, -1, false).Single() == high, "file name");
        Assert(LibraryView.Filter(tracks, "夜航", "128 kbps", -1, false).Single() == low, "distinct source qualities");
        Assert(LibraryView.Filter(tracks, "星海", "320 kbps", -1, false).Length == 0, "empty filter");
        Assert(LibraryView.Filter(tracks, "  ", null, 2, true).First() == high, "numeric quality sort");
        Assert(LibraryView.Filter(tracks, "", null, -1, false).SequenceEqual(tracks), "original order intact");

        string temp = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "library-fixture");
        string first = Directory.CreateDirectory(Path.Combine(temp, "custom")).FullName;
        string second = Directory.CreateDirectory(Path.Combine(temp, "CloudMusic")).FullName;
        string empty = Directory.CreateDirectory(Path.Combine(temp, "empty")).FullName;
        string nested = Directory.CreateDirectory(Path.Combine(second, "Cache", "Cache")).FullName;
        // Empty placeholders under .build only. These tests never open the user's media library.
        using (File.Open(Path.Combine(first, "track.ncm"), FileMode.OpenOrCreate)) { }
        using (File.Open(Path.Combine(nested, low.Name), FileMode.OpenOrCreate)) { }
        var candidates = new[] { Path.Combine(temp, "missing"), empty, first, first + "\\", second };
        Assert(CacheLibrary.Locate(candidates, CancellationToken.None).SequenceEqual(new[] { first, second }),
            "prefer selected directory, reject stale paths, deduplicate and find nested cache");
        Assert(CacheLibrary.Locate(new[] { empty }, CancellationToken.None).Length == 0, "manual fallback");
        bool cancelled = false;
        try { CacheLibrary.Locate(candidates, new CancellationToken(true)); }
        catch (OperationCanceledException) { cancelled = true; }
        Assert(cancelled, "cancellable discovery");
    }
}
