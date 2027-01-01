using System;
using System.IO;
using System.Linq;

internal static class WindowsExportTests
{
    private static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception("Failed: " + name);
        Console.WriteLine("OK  " + name);
    }

    private static void Main(string[] args)
    {
        string[] files = Directory.GetFiles(args[0]);
        string target = args[1];
        Check(files.Length == 5 && files.All(StandardAudio.Supported), "five ordinary source formats");
        Check(!StandardAudio.Supported("example.ncm") && !StandardAudio.Supported("example.uc"),
            "scope of original-quality mode");
        int last = -1;
        var copy = ConversionBatch.Run(files, target, (percent, text) => {
            if (percent < last || percent > 100) throw new Exception("Invalid progress");
            last = percent;
        });
        Check(last == 100 && copy.Converted == files.Length && copy.Errors.Count == 0, "batch and progress");
        foreach (string file in files)
        {
            byte[] before = File.ReadAllBytes(file);
            byte[] after = File.ReadAllBytes(Path.Combine(target, Path.GetFileName(file)));
            Check(before.SequenceEqual(after), "byte-identical " + Path.GetExtension(file));
        }

        var mp3 = ConversionBatch.Run(files, target, null, false);
        Check(mp3.Converted == files.Length && mp3.Errors.Count == 0, "MP3 encoding");
        Check(Directory.GetFiles(target, "*.mp3").Length == files.Length + 1, "MP3 name collision");
        string bad = Path.Combine(target, "bad.wav");
        File.WriteAllText(bad, "not a wave file");
        var partial = ConversionBatch.Run(new[] { bad, Path.Combine(args[0], "radio.mp3") }, target, null);
        Check(partial.Converted == 1 && partial.Errors.Count == 1 && Path.GetFileName(partial.LastOutput) == "radio (2).mp3",
            "continue after a bad header and avoid overwriting a previous export");
        Check(Directory.GetFiles(target, ".audio-export-*").Length == 0, "no staging residue");
    }
}
