package local.ncmstudio.audio;

import java.io.BufferedInputStream;
import java.io.DataInputStream;
import java.io.EOFException;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.nio.charset.StandardCharsets;
import java.security.MessageDigest;
import java.util.Arrays;
import java.util.Locale;
import java.util.regex.Matcher;
import java.util.regex.Pattern;
import javax.crypto.Cipher;
import javax.crypto.spec.SecretKeySpec;

final class AudioFormats {
    static final long MAX_BYTES = 1024L * 1024 * 1024;
    private static final int MAX_HEADER_PART = 32 * 1024 * 1024;
    private static final byte[] NCM_HEADER = "CTENFDAM".getBytes(StandardCharsets.US_ASCII);
    private static final byte[] NCM_CONTAINER_KEY = "hzHRAmso5kInbaxW".getBytes(StandardCharsets.US_ASCII);
    private static final Pattern UC_DIGEST = Pattern.compile("([0-9]+)-[0-9]+-([0-9a-f]{32})\\.uc", Pattern.CASE_INSENSITIVE);

    private AudioFormats() {}

    static boolean supported(String name) {
        String lower = name.toLowerCase(Locale.ROOT);
        return lower.endsWith(".ncm") || lower.endsWith(".uc");
    }

    static String outputName(String name) {
        String stem = name.substring(0, name.lastIndexOf('.'))
                .replaceAll("[<>:\"/\\\\|?*\\p{Cntrl}]", " ").replaceAll("^[ .]+|[ .]+$", "");
        if (stem.codePointCount(0, stem.length()) > 110) {
            stem = stem.substring(0, stem.offsetByCodePoints(0, 110));
        }
        return (stem.isEmpty() ? "音频" : stem) + ".mp3";
    }

    static void unpack(InputStream input, OutputStream audio, String name) throws Exception {
        DataInputStream source = new DataInputStream(new BufferedInputStream(input));
        if (name.toLowerCase(Locale.ROOT).endsWith(".uc")) {
            unpackUc(source, audio, name);
        } else {
            copy(source, audio, ncmMask(source), null);
        }
    }

    private static void unpackUc(DataInputStream source, OutputStream audio, String name) throws Exception {
        byte[] streamMask = ucMask(source);
        Matcher expected = UC_DIGEST.matcher(name);
        MessageDigest digest = expected.matches() ? MessageDigest.getInstance("MD5") : null;
        copy(source, audio, streamMask, digest);
        if (digest != null && !expected.group(2).equalsIgnoreCase(hex(digest.digest()))) {
            throw new FormatException("这份 UC 缓存不完整，请在网易云播放完整首歌曲后再试。");
        }
    }

    static String displayTitle(String name) {
        Matcher cache = UC_DIGEST.matcher(name);
        return cache.matches() ? "歌曲 ID " + cache.group(1) : name.substring(0, name.lastIndexOf('.'));
    }

    static String inspect(InputStream input, long length, String name) {
        if (input == null) return "无法读取";
        if (length >= 0 && length < 16) return "文件不完整";
        if (length > MAX_BYTES) return "超过 1 GB";
        DataInputStream source = new DataInputStream(new BufferedInputStream(input));
        try {
            if (name.toLowerCase(Locale.ROOT).endsWith(".uc")) {
                byte[] mask = ucMask(source);
                Matcher expected = UC_DIGEST.matcher(name);
                if (expected.matches()) {
                    MessageDigest digest = MessageDigest.getInstance("MD5");
                    copy(source, null, mask, digest);
                    return expected.group(2).equalsIgnoreCase(hex(digest.digest()))
                            ? "完整 · MD5 通过" : "不完整或已损坏";
                }
            } else {
                byte[] mask = ncmMask(source);
                byte[] header = read(source, 16);
                for (int i = 0; i < header.length; i++) header[i] ^= mask[i];
                if (!audioHeader(header)) return "无法识别音频";
            }
            return "文件头正常 · 完整性未知";
        } catch (EOFException incomplete) {
            return "文件不完整";
        } catch (FormatException | java.security.GeneralSecurityException invalid) {
            return "文件头异常";
        } catch (IOException inaccessible) {
            return "无法读取";
        }
    }

    private static byte[] ucMask(DataInputStream source) throws IOException {
        source.mark(16);
        byte[] header = read(source, 16);
        source.reset();
        int mask = 0;
        if (!audioHeader(header)) {
            mask = 0xa3;
            for (int i = 0; i < header.length; i++) header[i] ^= (byte) mask;
            if (!audioHeader(header)) throw new FormatException("无法识别这份 UC 音频。请使用完整的播放缓存。");
        }
        byte[] streamMask = new byte[256];
        Arrays.fill(streamMask, (byte) mask);
        return streamMask;
    }

    private static boolean audioHeader(byte[] bytes) {
        String head = new String(bytes, StandardCharsets.US_ASCII);
        return head.startsWith("fLaC") || head.startsWith("OggS") || head.startsWith("ID3")
                || head.startsWith("RIFF") || head.startsWith("#!AMR") || head.startsWith("ftyp", 4)
                || ((bytes[0] & 255) == 0xff && (bytes[1] & 0xe0) == 0xe0);
    }

    // NetEase file container layout as documented by the MIT-licensed ncmdump project.
    private static byte[] ncmMask(DataInputStream source) throws IOException, java.security.GeneralSecurityException {
        if (!Arrays.equals(NCM_HEADER, read(source, NCM_HEADER.length))) {
            throw new FormatException("该文件内容不是有效的 NCM 音频。");
        }
        skip(source, 2);
        int keyLength = size(source, 4096);
        if (keyLength == 0 || keyLength % 16 != 0) throw new FormatException("NCM 文件头不完整。");
        byte[] encrypted = read(source, keyLength);
        for (int i = 0; i < encrypted.length; i++) encrypted[i] ^= 0x64;
        Cipher cipher = Cipher.getInstance("AES/ECB/PKCS5Padding");
        cipher.init(Cipher.DECRYPT_MODE, new SecretKeySpec(NCM_CONTAINER_KEY, "AES"));
        byte[] decoded = cipher.doFinal(encrypted);
        byte[] prefix = "neteasecloudmusic".getBytes(StandardCharsets.US_ASCII);
        if (decoded.length <= prefix.length
                || !Arrays.equals(prefix, Arrays.copyOf(decoded, prefix.length))) {
            throw new FormatException("无法读取此 NCM 文件。请从网易云音乐重新下载。");
        }
        byte[] key = Arrays.copyOfRange(decoded, prefix.length, decoded.length);
        skip(source, size(source, MAX_HEADER_PART));
        skip(source, 5);
        int coverFrame = size(source, MAX_HEADER_PART);
        size(source, coverFrame);
        skip(source, coverFrame);

        int[] box = new int[256];
        for (int i = 0; i < box.length; i++) box[i] = i;
        int last = 0;
        for (int i = 0; i < box.length; i++) {
            int value = box[i];
            last = (value + last + (key[i % key.length] & 255)) & 255;
            box[i] = box[last];
            box[last] = value;
        }
        byte[] streamMask = new byte[256];
        for (int i = 0; i < streamMask.length; i++) {
            int position = (i + 1) & 255;
            streamMask[i] = (byte) box[(box[position] + box[(box[position] + position) & 255]) & 255];
        }
        return streamMask;
    }

    private static void copy(DataInputStream input, OutputStream output, byte[] mask, MessageDigest digest)
            throws IOException {
        byte[] buffer = new byte[256 * 1024];
        long length = 0;
        int count;
        while ((count = input.read(buffer)) != -1) {
            if (length + count > MAX_BYTES) throw new FormatException("文件超过 1 GB，无法转换。");
            int index = (int) (length & 255);
            for (int i = 0; i < count; i++) buffer[i] ^= mask[(index + i) & 255];
            if (output != null) output.write(buffer, 0, count);
            if (digest != null) digest.update(buffer, 0, count);
            length += count;
        }
        if (length == 0) throw new FormatException("源文件没有可转换的音频。");
    }

    private static String hex(byte[] bytes) {
        StringBuilder result = new StringBuilder(bytes.length * 2);
        for (byte value : bytes) {
            result.append(Character.forDigit((value >>> 4) & 15, 16));
            result.append(Character.forDigit(value & 15, 16));
        }
        return result.toString();
    }

    private static int size(DataInputStream input, int max) throws IOException {
        int number = Integer.reverseBytes(input.readInt());
        if (number < 0 || number > max) throw new FormatException("音频文件头已损坏。");
        return number;
    }

    private static byte[] read(DataInputStream input, int size) throws IOException {
        byte[] bytes = new byte[size];
        input.readFully(bytes);
        return bytes;
    }

    private static void skip(DataInputStream input, int size) throws IOException {
        if (input.skipBytes(size) != size) throw new FormatException("音频文件不完整。");
    }

    static final class FormatException extends IOException {
        FormatException(String text) { super(text); }
    }
}
