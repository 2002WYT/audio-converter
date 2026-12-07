package local.ncmstudio.audio;

import android.media.AudioFormat;
import android.media.MediaCodec;
import android.media.MediaExtractor;
import android.media.MediaFormat;
import java.io.BufferedOutputStream;
import java.io.File;
import java.io.FileInputStream;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.OutputStream;
import java.nio.ByteBuffer;
import java.util.concurrent.TimeUnit;

final class PlatformAudio {
    private static final long WAIT_MICROSECONDS = 7000;

    private PlatformAudio() {}

    static void encode(File source, File target, AndroidConverter.Progress progress) throws IOException {
        MediaExtractor extractor = new MediaExtractor();
        MediaCodec decoder = null;
        boolean started = false;
        try (FileInputStream input = new FileInputStream(source)) {
            extractor.setDataSource(input.getFD(), 0, source.length());
            MediaFormat format = selectAudio(extractor);
            long duration = format.getLong(MediaFormat.KEY_DURATION, 0);
            format.setInteger(MediaFormat.KEY_PCM_ENCODING, AudioFormat.ENCODING_PCM_16BIT);
            decoder = MediaCodec.createDecoderByType(format.getString(MediaFormat.KEY_MIME));
            decoder.configure(format, null, null, 0);
            decoder.start();
            started = true;
            progress.update(23, "正在编码 320 kbps MP3");
            double seconds;
            try (OutputStream mp3 = new BufferedOutputStream(new FileOutputStream(target), 64 * 1024)) {
                seconds = writeAudio(extractor, decoder, mp3, duration, progress);
            }
            progress.update(96, "正在核对输出文件");
            Mp3Encoder.verify(target, seconds);
        } catch (IllegalArgumentException | IllegalStateException failure) {
            AudioFormats.FormatException message = new AudioFormats.FormatException("设备无法解码该音频，请检查源文件。");
            message.initCause(failure);
            throw message;
        } finally {
            try {
                if (decoder != null) {
                    try { if (started) decoder.stop(); } finally { decoder.release(); }
                }
            } finally {
                extractor.release();
            }
        }
    }

    private static MediaFormat selectAudio(MediaExtractor extractor) throws IOException {
        for (int i = 0; i < extractor.getTrackCount(); i++) {
            MediaFormat format = extractor.getTrackFormat(i);
            String type = format.getString(MediaFormat.KEY_MIME);
            if (type != null && type.startsWith("audio/")) {
                extractor.selectTrack(i);
                return format;
            }
        }
        throw new AudioFormats.FormatException("源文件没有可转换的音频。");
    }

    private static double writeAudio(MediaExtractor extractor, MediaCodec decoder, OutputStream output,
            long duration, AndroidConverter.Progress progress) throws IOException {
        boolean finishedInput = false;
        boolean finishedOutput = false;
        int sampleRate = 0, channels = 0, encoding = 0;
        int previousProgress = 23;
        long lastChange = System.nanoTime();
        long firstTimestamp = -1;
        MediaCodec.BufferInfo info = new MediaCodec.BufferInfo();
        Mp3Encoder encoder = null;
        try {
            while (!finishedOutput) {
                boolean changed = false;
                if (!finishedInput) {
                    int available = decoder.dequeueInputBuffer(WAIT_MICROSECONDS);
                    if (available >= 0) {
                        finishedInput = queuePacket(extractor, decoder, available);
                        changed = true;
                    }
                }
                int available = decoder.dequeueOutputBuffer(info, WAIT_MICROSECONDS);
                if (available >= 0) {
                    try {
                        finishedOutput = (info.flags & MediaCodec.BUFFER_FLAG_END_OF_STREAM) != 0;
                        if (info.size > 0 && (info.flags & MediaCodec.BUFFER_FLAG_CODEC_CONFIG) == 0) {
                            MediaFormat decoded = decoder.getOutputFormat(available);
                            int rate = decoded.getInteger(MediaFormat.KEY_SAMPLE_RATE);
                            int count = decoded.getInteger(MediaFormat.KEY_CHANNEL_COUNT);
                            int pcmEncoding = decoded.getInteger(MediaFormat.KEY_PCM_ENCODING,
                                    AudioFormat.ENCODING_PCM_16BIT);
                            if (encoder == null) {
                                encoder = new Mp3Encoder(rate, output);
                                sampleRate = rate;
                                channels = count;
                                encoding = pcmEncoding;
                            } else if (rate != sampleRate || count != channels || pcmEncoding != encoding) {
                                throw new AudioFormats.FormatException("音频在播放中切换了格式，无法完整转换。");
                            }
                            ByteBuffer samples = decoder.getOutputBuffer(available);
                            if (samples == null) throw new AudioFormats.FormatException("设备没有返回音频数据。");
                            samples.limit(info.offset + info.size);
                            samples.position(info.offset);
                            encoder.write(samples, channels, encoding);
                            if (firstTimestamp == -1) firstTimestamp = info.presentationTimeUs;
                            if (duration > 0) {
                                double fraction = (info.presentationTimeUs - firstTimestamp) / (double) duration;
                                int percent = 23 + (int) (Math.min(1, Math.max(0, fraction)) * 70);
                                if (percent > previousProgress) {
                                    progress.update(percent, "正在编码 320 kbps MP3");
                                    previousProgress = percent;
                                }
                            }
                        }
                    } finally {
                        decoder.releaseOutputBuffer(available, false);
                    }
                    changed = true;
                } else if (available == MediaCodec.INFO_OUTPUT_FORMAT_CHANGED) {
                    changed = true;
                }
                if (changed) lastChange = System.nanoTime();
                else if (System.nanoTime() - lastChange > TimeUnit.SECONDS.toNanos(30)) {
                    throw new AudioFormats.FormatException("读取音频超时，请检查文件后重试。");
                }
            }
            if (encoder == null) throw new AudioFormats.FormatException("源文件没有可转换的音频。");
            return encoder.finish() / (double) sampleRate;
        } finally {
            if (encoder != null) encoder.close();
        }
    }

    private static boolean queuePacket(MediaExtractor extractor, MediaCodec decoder, int index) throws IOException {
        ByteBuffer buffer = decoder.getInputBuffer(index);
        if (buffer == null) throw new AudioFormats.FormatException("无法读取音频数据。");
        buffer.clear();
        int length = extractor.readSampleData(buffer, 0);
        if (length < 0) {
            decoder.queueInputBuffer(index, 0, 0, 0, MediaCodec.BUFFER_FLAG_END_OF_STREAM);
            return true;
        }
        if ((extractor.getSampleFlags() & MediaExtractor.SAMPLE_FLAG_ENCRYPTED) != 0) {
            throw new AudioFormats.FormatException("无法读取这个受保护的音轨。");
        }
        decoder.queueInputBuffer(index, 0, length, Math.max(0L, extractor.getSampleTime()), 0);
        extractor.advance();
        return false;
    }
}
