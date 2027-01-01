using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

internal sealed class ConversionFailure : Exception
{
    internal ConversionFailure(string message) : base(message) { }
}

internal sealed class ConversionBatch
{
    internal string LastOutput;
    internal int Converted;
    internal readonly List<string> Errors = new List<string>();

    internal static ConversionBatch Run(string[] paths, string folder, Action<int, string> progress,
        bool preserveStandardAudio = true)
    {
        var result = new ConversionBatch();
        for (int index = 0; index < paths.Length; index++)
        {
            string path = paths[index];
            int completed = index;
            string prefix = paths.Length == 1 ? "" : (index + 1) + "/" + paths.Length + " · ";
            Action<int, string> update = (percent, status) => {
                if (progress != null) progress((int)((completed * 100L + percent) / paths.Length), prefix + status);
            };
            update(0, "正在读取音频");
            try
            {
                result.LastOutput = StandardAudio.Supported(path)
                    ? StandardAudio.Export(path, folder, preserveStandardAudio, update)
                    : AudioConverter.ConvertFile(path, folder, update);
                result.Converted++;
            }
            catch (Exception error)
            {
                string message;
                if (error is ConversionFailure) message = error.Message;
                else if (error is UnauthorizedAccessException) message = "无法访问文件或保存目录。";
                else if (error is IOException) message = "无法读写音频，请检查文件和保存目录。";
                else message = "转换失败，请重新选择音频后再试。";
                result.Errors.Add(paths.Length == 1 ? message : Path.GetFileName(path) + " · " + message);
                update(100, "此文件转换失败");
            }
        }
        return result;
    }
}

internal static class AudioConverter
{
    private const long MaxSize = 1024L * 1024 * 1024;
    private const int HeaderLimit = 32 * 1024 * 1024;
    private static readonly Regex CacheName = new Regex(@"^(?<id>[0-9]+)-[0-9]+-(?<digest>[0-9a-f]{32})\.uc$", RegexOptions.IgnoreCase);
    private static readonly byte[] ContainerKey = Encoding.ASCII.GetBytes("hzHRAmso5kInbaxW");

    internal static bool Supported(string path)
    {
        string extension = Path.GetExtension(path);
        return string.Equals(extension, ".ncm", StringComparison.OrdinalIgnoreCase)
            || string.Equals(extension, ".uc", StringComparison.OrdinalIgnoreCase);
    }

    internal static string ConvertFile(string source, string folder, Action<int, string> progress)
    {
        if (!Supported(source)) throw new ConversionFailure("请选择 .ncm 或 .uc 文件。");
        if (!Path.IsPathRooted(folder) || !Directory.Exists(folder))
            throw new ConversionFailure("请选择一个已有的保存目录。");

        string tag = Guid.NewGuid().ToString("N");
        string unpacked = null;
        string staged = Path.Combine(folder, ".audio-converter-" + tag + ".mp3");
        try
        {
            Report(progress, 8, "正在读取音频");
            using (var file = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var input = new BinaryReader(new BufferedStream(file, 256 * 1024)))
            {
                if (file.Length < 16 || file.Length > MaxSize)
                    throw new ConversionFailure("文件为空、过短或超过 1 GB。");

                bool uc = string.Equals(Path.GetExtension(source), ".uc", StringComparison.OrdinalIgnoreCase);
                byte[] mask = uc ? CacheMask(input) : ContainerMask(input);
                byte[] prefix = input.ReadBytes(16);
                ApplyMask(prefix, prefix.Length, mask, 0);
                string extension = MediaExtension(prefix);
                if (extension == null) throw new ConversionFailure("无法识别源文件中的音频。");
                unpacked = Path.Combine(Path.GetTempPath(), "audio-converter-" + tag + extension);
                string hash = uc ? CacheName.Match(Path.GetFileName(source)).Groups["digest"].Value : "";
                using (var output = new FileStream(unpacked, FileMode.CreateNew, FileAccess.Write))
                    if (!CopyPayload(input, output, prefix, mask, hash))
                        throw new ConversionFailure("UC 缓存不完整，请播放完整首歌曲后再试。");
            }

            Report(progress, 23, "正在编码 320 kbps MP3");
            WindowsMedia.Encode(unpacked, staged, fraction =>
                Report(progress, 23 + (int)(fraction * 71), "正在编码 320 kbps MP3"));
            Report(progress, 96, "正在检查输出文件");
            CheckBitrate(staged);
            string final = Publish(staged, folder, Path.GetFileNameWithoutExtension(source));
            Report(progress, 100, "转换完成");
            return final;
        }
        catch (EndOfStreamException)
        {
            throw new ConversionFailure("源文件不完整，请重新获取音频。");
        }
        catch (CryptographicException)
        {
            throw new ConversionFailure("无法读取 NCM 音频，请重新下载后再试。");
        }
        finally
        {
            DeleteTemporary(unpacked);
            DeleteTemporary(staged);
        }
    }

    internal static string CacheTrackId(string name)
    {
        return CacheName.Match(name).Groups["id"].Value;
    }

    internal static string InspectCache(string path)
    {
        try
        {
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new BinaryReader(new BufferedStream(file, 256 * 1024)))
            {
                long length = file.Length;
                if (length < 16) return "文件不完整";
                if (length > MaxSize) return "超过 1 GB";
                var changed = File.GetLastWriteTimeUtc(path);
                bool uc = Path.GetExtension(path).Equals(".uc", StringComparison.OrdinalIgnoreCase);
                byte[] mask = uc ? CacheMask(reader) : ContainerMask(reader);
                byte[] prefix = reader.ReadBytes(16);
                ApplyMask(prefix, prefix.Length, mask, 0);
                if (MediaExtension(prefix) == null) return "无法识别音频";
                string hash = uc ? CacheName.Match(Path.GetFileName(path)).Groups["digest"].Value : "";
                if (hash.Length == 0) return "文件头正常 · 完整性未知";
                bool matches = CopyPayload(reader, Stream.Null, prefix, mask, hash);
                if (file.Length != length || File.GetLastWriteTimeUtc(path) != changed) return "文件仍在变化";
                return matches ? "完整 · MD5 通过" : "不完整或已损坏";
            }
        }
        catch (EndOfStreamException) { return "文件不完整"; }
        catch (ConversionFailure) { return "文件头异常"; }
        catch (CryptographicException) { return "文件头异常"; }
        catch (IOException) { return "无法读取"; }
        catch (UnauthorizedAccessException) { return "无法读取"; }
    }

    private static void Report(Action<int, string> progress, int percent, string status)
    {
        if (progress != null) progress(percent, status);
    }

    private static void DeleteTemporary(string path)
    {
        if (path == null) return;
        try { File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static byte[] CacheMask(BinaryReader reader)
    {
        byte[] mask = new byte[256];
        byte[] head = reader.ReadBytes(16);
        reader.BaseStream.Position = 0;
        if (MediaExtension(head) == null)
            for (int index = 0; index < mask.Length; index++) mask[index] = 0xa3;
        return mask;
    }

    // NetEase's NCM container layout, also supported by the MIT-licensed ncmdump project.
    private static byte[] ContainerMask(BinaryReader reader)
    {
        if (!StartsWith(reader.ReadBytes(8), "CTENFDAM", 0))
            throw new ConversionFailure("文件内容不是有效的 NCM 音频。");
        Skip(reader, 2);
        int size = ReadSize(reader, 4096);
        if (size == 0 || size % 16 != 0) throw new ConversionFailure("NCM 文件头不完整。");
        byte[] encrypted = reader.ReadBytes(size);
        if (encrypted.Length != size) throw new EndOfStreamException();
        for (int index = 0; index < encrypted.Length; index++) encrypted[index] ^= 0x64;
        byte[] key;
        using (var aes = Aes.Create())
        {
            aes.Mode = CipherMode.ECB;
            aes.Padding = PaddingMode.PKCS7;
            aes.Key = ContainerKey;
            using (var decrypt = aes.CreateDecryptor())
            {
                key = decrypt.TransformFinalBlock(encrypted, 0, size);
            }
        }
        const string Prefix = "neteasecloudmusic";
        if (key.Length <= Prefix.Length || !StartsWith(key, Prefix, 0))
            throw new ConversionFailure("无法读取 NCM 文件头。");

        Skip(reader, ReadSize(reader, HeaderLimit));
        Skip(reader, 5);
        int cover = ReadSize(reader, HeaderLimit);
        ReadSize(reader, cover);
        Skip(reader, cover);

        int[] box = Enumerable.Range(0, 256).ToArray();
        int previous = 0;
        int keyLength = key.Length - Prefix.Length;
        for (int index = 0; index < box.Length; index++)
        {
            int value = box[index];
            previous = (value + previous + key[Prefix.Length + index % keyLength]) & 255;
            box[index] = box[previous];
            box[previous] = value;
        }
        byte[] mask = new byte[256];
        for (int index = 0; index < mask.Length; index++)
        {
            int position = (index + 1) & 255;
            mask[index] = (byte)box[(box[position] + box[(box[position] + position) & 255]) & 255];
        }
        return mask;
    }

    private static int ReadSize(BinaryReader reader, int max)
    {
        int length = reader.ReadInt32();
        if (length < 0 || length > max) throw new ConversionFailure("音频文件头已损坏。");
        return length;
    }

    private static void Skip(BinaryReader reader, int length)
    {
        Stream stream = reader.BaseStream;
        if (stream.Position + length > stream.Length) throw new EndOfStreamException();
        stream.Seek(length, SeekOrigin.Current);
    }

    private static bool StartsWith(byte[] buffer, string text, int offset)
    {
        if (buffer.Length < text.Length + offset) return false;
        for (int index = 0; index < text.Length; index++)
            if (buffer[offset + index] != text[index]) return false;
        return true;
    }

    private static string MediaExtension(byte[] head)
    {
        if (StartsWith(head, "ftyp", 4)) return ".m4a";
        if (StartsWith(head, "fLaC", 0)) return ".flac";
        if (StartsWith(head, "OggS", 0)) return ".ogg";
        if (StartsWith(head, "RIFF", 0) && StartsWith(head, "WAVE", 8)) return ".wav";
        if (StartsWith(head, "ID3", 0)) return ".mp3";
        if (head.Length >= 2 && head[0] == 255 && (head[1] & 224) == 224)
            return (head[1] & 6) == 0 ? ".aac" : ".mp3";
        return null;
    }

    private static void ApplyMask(byte[] bytes, int size, byte[] mask, long offset)
    {
        int start = (int)(offset & 255);
        for (int index = 0; index < size; index++) bytes[index] ^= mask[(start + index) & 255];
    }

    private static bool CopyPayload(BinaryReader input, Stream output, byte[] prefix, byte[] mask, string hash)
    {
        using (MD5 digest = hash.Length == 0 ? null : MD5.Create())
        {
            output.Write(prefix, 0, prefix.Length);
            if (digest != null) digest.TransformBlock(prefix, 0, prefix.Length, null, 0);
            byte[] buffer = new byte[256 * 1024];
            long offset = prefix.Length;
            int count;
            while ((count = input.Read(buffer, 0, buffer.Length)) > 0)
            {
                if (offset + count > MaxSize) throw new ConversionFailure("文件超过 1 GB，无法转换。");
                ApplyMask(buffer, count, mask, offset);
                output.Write(buffer, 0, count);
                if (digest != null) digest.TransformBlock(buffer, 0, count, null, 0);
                offset += count;
            }
            if (digest == null) return true;
            digest.TransformFinalBlock(new byte[0], 0, 0);
            var actual = BitConverter.ToString(digest.Hash).Replace("-", "");
            return string.Equals(hash, actual, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static void CheckBitrate(string file)
    {
        using (var stream = File.OpenRead(file))
        using (var reader = new BinaryReader(stream))
        {
            byte[] header = reader.ReadBytes(10);
            int start = 0;
            if (StartsWith(header, "ID3", 0) && header.Length == 10)
            {
                int size = ((header[6] & 127) << 21) | ((header[7] & 127) << 14)
                    | ((header[8] & 127) << 7) | (header[9] & 127);
                start = 10 + size + ((header[3] == 4 && (header[5] & 16) != 0) ? 10 : 0);
            }
            stream.Position = start;
            byte[] frame = reader.ReadBytes(4);
            if (frame.Length != 4 || frame[0] != 255 || (frame[1] & 254) != 250 || (frame[2] >> 4) != 14)
                throw new ConversionFailure("输出未通过 320 kbps 校验。");
        }
    }

    private static string Publish(string staged, string folder, string name)
    {
        if (name.Length > 110)
        {
            int end = char.IsHighSurrogate(name[109]) ? 109 : 110;
            name = name.Substring(0, end);
        }
        for (int number = 1; number < 10000; number++)
        {
            string suffix = number == 1 ? "" : " (" + number + ")";
            string output = Path.Combine(folder, name + suffix + ".mp3");
            try { File.Move(staged, output); return output; }
            catch (IOException) { if (!File.Exists(output)) throw; }
        }
        throw new ConversionFailure("同名文件过多，请换一个保存目录。");
    }
}
