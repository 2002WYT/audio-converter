using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

internal sealed class CacheFile
{
    internal readonly string Path;
    internal readonly string Name;
    internal readonly string Title;
    internal readonly string Artist;
    internal readonly string Quality;
    internal readonly string QualitySource;
    internal readonly int QualityRank;
    internal readonly DateTime Modified;
    internal volatile string Status = "待检查";
    private readonly string searchText;

    private static readonly Regex CacheTier = new Regex(@"^\d+-(\d{2,5})-[0-9a-f]{32}\.uc$", RegexOptions.IgnoreCase);
    private static readonly Regex NamedRate = new Regex(@"(?<!\d)(\d{2,4})\s*kbps\b", RegexOptions.IgnoreCase);

    internal CacheFile(FileInfo file, string title = null, string artist = null, string quality = null)
    {
        Path = file.FullName;
        Name = file.Name;
        Modified = file.LastWriteTimeUtc;
        string stem = System.IO.Path.GetFileNameWithoutExtension(Name);
        if (string.IsNullOrWhiteSpace(title))
        {
            int split = stem.IndexOf(" - ", StringComparison.Ordinal);
            if (split > 0 && split + 3 < stem.Length)
            {
                artist = artist ?? stem.Substring(0, split).Trim();
                title = stem.Substring(split + 3).Trim();
            }
        }
        Title = string.IsNullOrWhiteSpace(title) ? stem : title;
        Artist = artist ?? "";
        searchText = Normalize(Title + "\n" + Artist + "\n" + Name);

        int rate;
        if (!string.IsNullOrEmpty(quality))
        {
            Quality = quality;
            QualitySource = "网易云下载记录（文件名和大小匹配）";
        }
        else if (int.TryParse(CacheTier.Match(Name).Groups[1].Value, out rate) && rate > 0)
        {
            // Higher tier codes are identifiers, not measured bitrates.
            Quality = rate <= 320 ? rate + " kbps" : "档位 " + rate;
            QualitySource = rate <= 320 ? "缓存文件名标注的码率" : "网易云缓存档位编号，实际码率未知";
        }
        else if (int.TryParse(NamedRate.Match(stem).Groups[1].Value, out rate) && rate > 0)
        {
            Quality = rate + " kbps";
            QualitySource = "文件名标注的码率";
        }
        else
        {
            Quality = "未知";
            QualitySource = "文件名和本地下载记录中没有可靠的音质信息";
        }
        QualityRank = int.TryParse(Quality.Split(' ')[0], out rate) ? rate : Quality == "无损" ? 10000 : 0;
    }

    internal static string DownloadQuality(string rateText, string format)
    {
        if (string.Equals(format, "flac", StringComparison.OrdinalIgnoreCase)
            || string.Equals(format, "alac", StringComparison.OrdinalIgnoreCase)) return "无损";
        int bits;
        if (!int.TryParse(rateText, out bits) || bits < 8000 || bits > 10000000) return null;
        int kbps = (bits + 500) / 1000;
        if (kbps >= 999 && kbps % 1000 == 999) return "档位 " + kbps;
        return kbps.ToString(CultureInfo.InvariantCulture) + " kbps";
    }

    internal bool Matches(string[] terms)
    {
        foreach (string term in terms)
            if (searchText.IndexOf(term, StringComparison.OrdinalIgnoreCase) < 0) return false;
        return true;
    }

    internal static string Normalize(string value)
    {
        try { return value.Normalize(System.Text.NormalizationForm.FormKC); }
        catch (ArgumentException) { return value; }
    }
}

internal static class LibraryView
{
    internal static CacheFile[] Filter(CacheFile[] entries, string query, string quality, int column, bool descending)
    {
        var terms = CacheFile.Normalize(query).Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
        IEnumerable<CacheFile> matches = entries;
        if (quality != null) matches = matches.Where(f => f.Quality == quality);
        if (terms.Length != 0) matches = matches.Where(f => f.Matches(terms));
        switch (column)
        {
            case 0: matches = Order(matches, f => f.Title, descending); break;
            case 1: matches = Order(matches, f => f.Artist, descending); break;
            case 2: matches = Order(matches, f => f.QualityRank, descending).ThenBy(f => f.Quality); break;
            case 4: matches = Order(matches, f => f.Name, descending); break;
        }
        return matches as CacheFile[] ?? matches.ToArray();
    }

    private static IOrderedEnumerable<CacheFile> Order<T>(IEnumerable<CacheFile> entries, Func<CacheFile, T> key, bool descending)
    {
        return descending ? entries.OrderByDescending(key) : entries.OrderBy(key);
    }
}
