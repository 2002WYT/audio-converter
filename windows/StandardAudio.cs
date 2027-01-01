using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

// This path only handles ordinary, directly playable audio files.
internal static class StandardAudio
{
    internal const string Patterns = "*.flac;*.wav;*.mp3;*.m4a;*.aac";
    private static readonly string[] Extensions = Patterns.Split(';').Select(p => p.Substring(1)).ToArray();

    internal static bool Supported(string path)
    {
        return Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);
    }

    internal static string Describe(string path)
    {
        string format = Path.GetExtension(path).TrimStart('.').ToUpperInvariant();
        if (!Supported(path)) return format;
        // The local Windows property handler is optional and runs off the UI thread.
        dynamic shell = null;
        dynamic folder = null;
        dynamic item = null;
        try
        {
            var type = Type.GetTypeFromProgID("Shell.Application");
            if (type == null) return format;
            shell = Activator.CreateInstance(type);
            folder = shell.NameSpace(Path.GetDirectoryName(path));
            item = folder.ParseName(Path.GetFileName(path));
            if (item == null) return format;
            int rate = Number(item.ExtendedProperty("System.Audio.SampleRate"));
            if (format == "FLAC" || format == "WAV")
            {
                int bits = Number(item.ExtendedProperty("System.Audio.SampleSize"));
                if (bits > 0) format += "  ·  " + bits + " bit";
            }
            else
            {
                int bitrate = Number(item.ExtendedProperty("System.Audio.EncodingBitrate"));
                if (bitrate > 0) format += "  ·  " + Math.Round(bitrate / 1000.0) + " kbps";
            }
            if (rate > 0) format += "  ·  " + (rate / 1000.0).ToString("0.###", CultureInfo.InvariantCulture) + " kHz";
        }
        catch (Exception) { /* A missing property provider must not block an export. */ }
        finally
        {
            Release((object)item);
            Release((object)folder);
            Release((object)shell);
        }
        return format;
    }

    private static int Number(object value)
    {
        int number;
        return int.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), out number) ? number : 0;
    }

    private static void Release(object value)
    {
        if (value != null && Marshal.IsComObject(value)) Marshal.ReleaseComObject(value);
    }

    internal static string Export(string source, string folder, bool preserve, Action<int, string> progress)
    {
        if (!Supported(source)) throw new ConversionFailure("不支持此音频格式。");
        string extension = preserve ? Path.GetExtension(source) : ".mp3";
        string staged = Path.Combine(folder, ".audio-export-" + Guid.NewGuid().ToString("N")
            + (preserve ? ".part" : ".mp3"));
        bool created = false;
        try
        {
            if (preserve)
            {
                using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    CheckHeader(input, extension.ToLowerInvariant());
                    using (var copy = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        created = true;
                        var buffer = new byte[256 * 1024];
                        int read;
                        while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            copy.Write(buffer, 0, read);
                            progress((int)(input.Position * 99.0 / input.Length), "正在保留原格式和音质");
                        }
                        if (copy.Length != input.Length) throw new ConversionFailure("未能完整复制音频。");
                    }
                }
            }
            else
            {
                created = true;
                WindowsMedia.Encode(source, staged, fraction =>
                    progress((int)(fraction * 99), "正在编码 320 kbps MP3"));
                if (new FileInfo(staged).Length == 0) throw new ConversionFailure("编码器未生成音频。");
            }

            string stem = Path.GetFileNameWithoutExtension(source);
            for (int index = 0; ; index++)
            {
                string suffix = index == 0 ? "" : " (" + index + ")";
                string output = Path.Combine(folder, stem + suffix + extension);
                try { File.Move(staged, output); }
                catch (IOException) { if (File.Exists(output)) continue; throw; }
                created = false;
                progress(100, "已保存");
                return output;
            }
        }
        finally
        {
            if (created)
            {
                try { File.Delete(staged); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }

    private static void CheckHeader(FileStream input, string extension)
    {
        byte[] bytes = new byte[12];
        int read = input.Read(bytes, 0, bytes.Length);
        input.Position = 0;
        string tag = Encoding.ASCII.GetString(bytes);
        bool id3 = tag.StartsWith("ID3", StringComparison.Ordinal);
        bool frame = bytes[0] == 255 && (bytes[1] & 224) == 224;
        bool valid = false;
        switch (extension)
        {
            case ".flac": valid = tag.StartsWith("fLaC", StringComparison.Ordinal) || id3; break;
            case ".wav": valid = (tag.StartsWith("RIFF", StringComparison.Ordinal)
                || tag.StartsWith("RF64", StringComparison.Ordinal)) && tag.Substring(8) == "WAVE"; break;
            case ".m4a": valid = tag.Substring(4, 4) == "ftyp"; break;
            case ".mp3": valid = id3 || frame; break;
            case ".aac": valid = id3 || frame || tag.StartsWith("ADIF", StringComparison.Ordinal); break;
        }
        if (read != bytes.Length || !valid) throw new ConversionFailure("音频文件头与扩展名不匹配或文件过短。");
    }
}
