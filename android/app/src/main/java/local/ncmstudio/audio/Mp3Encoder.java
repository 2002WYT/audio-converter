package local.ncmstudio.audio;

import de.sciss.jump3r.mp3.BitStream;
import de.sciss.jump3r.mp3.GainAnalysis;
import de.sciss.jump3r.mp3.ID3Tag;
import de.sciss.jump3r.mp3.Lame;
import de.sciss.jump3r.mp3.LameGlobalFlags;
import de.sciss.jump3r.mp3.MPEGMode;
import de.sciss.jump3r.mp3.Presets;
import de.sciss.jump3r.mp3.Quantize;
import de.sciss.jump3r.mp3.QuantizePVT;
import de.sciss.jump3r.mp3.Reservoir;
import de.sciss.jump3r.mp3.Takehiro;
import de.sciss.jump3r.mp3.VBRTag;
import de.sciss.jump3r.mp3.VbrMode;
import de.sciss.jump3r.mp3.Version;
import de.sciss.jump3r.mpg.Common;
import de.sciss.jump3r.mpg.Interface;
import de.sciss.jump3r.mpg.MPGLib;
import java.io.File;
import java.io.IOException;
import java.io.OutputStream;
import java.io.RandomAccessFile;
import java.nio.ByteBuffer;
import java.nio.ByteOrder;

final class Mp3Encoder implements AutoCloseable {
    private static final int BLOCK = 2048;
    static final int SAMPLE_RATE = 44100;
    static final int BIT_RATE = 320;
    private final Lame lame = new Lame();
    private final LameGlobalFlags flags;
    private final OutputStream output;
    private final int[] left = new int[BLOCK];
    private final int[] right = new int[BLOCK];
    private final byte[] encoded = new byte[16384];
    private long inputFrames;
    private boolean finished;

    Mp3Encoder(int sourceRate, OutputStream output) throws IOException {
        if (sourceRate < 8000 || sourceRate > 384000) {
            throw new AudioFormats.FormatException("无法处理该音频的采样率。");
        }
        this.output = output;
        ID3Tag tag = connectModules();
        flags = lame.lame_init();
        flags.num_channels = 2;
        flags.in_samplerate = sourceRate;
        flags.out_samplerate = SAMPLE_RATE;
        flags.brate = BIT_RATE;
        flags.mode = MPEGMode.JOINT_STEREO;
        flags.VBR = VbrMode.vbr_off;
        flags.quality = 5;
        flags.bWriteVbrTag = false;
        tag.id3tag_init(flags);
        flags.write_id3tag_automatic = false;
        if (lame.lame_init_params(flags) != 0 || flags.brate != BIT_RATE || flags.out_samplerate != SAMPLE_RATE) {
            lame.lame_close(flags);
            throw new AudioFormats.FormatException("无法初始化 320 kbps MP3 编码器。");
        }
    }

    // Uses the Jump3r codec modules directly so the APK does not need Java Sound.
    private ID3Tag connectModules() {
        GainAnalysis gain = new GainAnalysis();
        BitStream bits = new BitStream();
        Presets presets = new Presets();
        QuantizePVT tables = new QuantizePVT();
        Quantize quantize = new Quantize();
        Reservoir reservoir = new Reservoir();
        VBRTag vbr = new VBRTag();
        Version version = new Version();
        ID3Tag id3 = new ID3Tag();
        Takehiro huffman = new Takehiro();
        MPGLib decoder = new MPGLib();
        Interface decoderInterface = new Interface();
        Common decoderCommon = new Common();
        lame.setModules(gain, bits, presets, tables, quantize, vbr, version, id3, decoder);
        bits.setModules(gain, decoder, version, vbr);
        id3.setModules(bits, version);
        presets.setModules(lame);
        quantize.setModules(bits, reservoir, tables, huffman);
        tables.setModules(huffman, reservoir, lame.enc.psy);
        reservoir.setModules(bits);
        huffman.setModules(tables);
        vbr.setModules(lame, bits, version);
        decoder.setModules(decoderInterface, decoderCommon);
        decoderInterface.setModules(vbr, decoderCommon);
        return id3;
    }

    void write(ByteBuffer pcm, int channels, int encoding) throws IOException {
        final int bytes = sampleBytes(encoding);
        if (channels < 1 || channels > 8 || pcm.remaining() % (channels * bytes) != 0) {
            throw new AudioFormats.FormatException("解码器返回了不完整的音频帧。");
        }
        pcm.order(ByteOrder.LITTLE_ENDIAN);
        int remaining = pcm.remaining() / (channels * bytes);
        while (remaining > 0) {
            int frames = Math.min(BLOCK, remaining);
            for (int i = 0; i < frames; i++) {
                int first = sample(pcm, encoding);
                int second = channels == 1 ? first : sample(pcm, encoding);
                if (channels > 2) {
                    double sumLeft = first;
                    double sumRight = second;
                    double weight = 1.0;
                    for (int channel = 2; channel < channels; channel++) {
                        double contribution = sample(pcm, encoding) * .5;
                        sumLeft += contribution;
                        sumRight += contribution;
                        weight += .5;
                    }
                    first = (int) (sumLeft / weight);
                    second = (int) (sumRight / weight);
                }
                left[i] = first;
                right[i] = second;
            }
            writeEncoded(lame.lame_encode_buffer_int(flags, left, right, frames, encoded, 0, encoded.length));
            inputFrames += frames;
            remaining -= frames;
        }
    }

    long finish() throws IOException {
        if (!finished) {
            if (inputFrames == 0) throw new AudioFormats.FormatException("源文件没有可转换的音频。");
            writeEncoded(lame.lame_encode_flush(flags, encoded, 0, encoded.length));
            finished = true;
        }
        return inputFrames;
    }

    @Override public void close() { lame.lame_close(flags); }

    private void writeEncoded(int size) throws IOException {
        if (size < 0) throw new AudioFormats.FormatException("MP3 编码失败。");
        output.write(encoded, 0, size);
    }

    private static int sampleBytes(int encoding) throws IOException {
        switch (encoding) {
            case 2: return 2;    // AudioFormat.ENCODING_PCM_16BIT
            case 21: return 3;   // AudioFormat.ENCODING_PCM_24BIT_PACKED
            case 4:             // AudioFormat.ENCODING_PCM_FLOAT
            case 22: return 4;   // AudioFormat.ENCODING_PCM_32BIT
            default: throw new AudioFormats.FormatException("设备返回了无法处理的 PCM 格式。");
        }
    }

    private static int sample(ByteBuffer pcm, int encoding) {
        switch (encoding) {
            case 2: return pcm.getShort() << 16;
            case 21: return (pcm.get() & 255) << 8 | (pcm.get() & 255) << 16 | pcm.get() << 24;
            case 22: return pcm.getInt();
            default: return (int) (Math.max(-1.0, Math.min(1.0, pcm.getFloat())) * Integer.MAX_VALUE);
        }
    }

    static void verify(File file, double seconds) throws IOException {
        long frames = 0;
        try (RandomAccessFile input = new RandomAccessFile(file, "r")) {
            long length = input.length();
            while (input.getFilePointer() < length) {
                if (length - input.getFilePointer() < 4) throw invalidOutput();
                int first = input.readUnsignedByte(), second = input.readUnsignedByte();
                int rate = input.readUnsignedByte();
                input.readUnsignedByte();
                if (first != 255 || (second & 254) != 250 || (rate >>> 4) != 14 || (rate & 12) != 0)
                    throw invalidOutput();
                int bytes = (144000 * BIT_RATE) / SAMPLE_RATE + ((rate & 2) == 0 ? 0 : 1);
                if (input.getFilePointer() - 4 + bytes > length) throw invalidOutput();
                input.seek(input.getFilePointer() - 4 + bytes);
                frames++;
            }
            if (frames == 0 || Math.abs((frames * 1152.0 / SAMPLE_RATE) - seconds) > .25)
                throw invalidOutput();
        }
    }

    private static IOException invalidOutput() {
        return new AudioFormats.FormatException("输出未通过 320 kbps 或时长校验。");
    }
}
