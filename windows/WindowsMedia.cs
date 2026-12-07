using System;
using System.Runtime.InteropServices;

internal static class WindowsMedia
{
    private static readonly Guid Major = new Guid("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
    private static readonly Guid Subtype = new Guid("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
    private static readonly Guid Audio = new Guid("73647561-0000-0010-8000-00aa00389b71");
    private static readonly Guid Pcm = new Guid("00000001-0000-0010-8000-00aa00389b71");
    private static readonly Guid Mp3 = new Guid("00000055-0000-0010-8000-00aa00389b71");
    private static readonly Guid Channels = new Guid("37e48bf5-645e-4c5b-89de-ada9e29b696a");
    private static readonly Guid SampleRate = new Guid("5faeeae7-0290-4c31-9e8a-c534f68d9dba");
    private static readonly Guid Bits = new Guid("f2deb57f-40fa-4764-aa33-ed4f2d1ff669");
    private static readonly Guid Block = new Guid("322de230-9eeb-43bd-ab7a-ff412251541d");
    private static readonly Guid BytesPerSecond = new Guid("1aab75c8-cfef-451c-ab95-ac034b8e1731");
    private static readonly Guid Duration = new Guid("6c990d33-bb8e-477a-8598-0d5d96fcd88a");
    private const uint FirstAudio = 0xfffffffd;
    private const uint AllStreams = 0xfffffffe;
    private const uint MediaSource = 0xffffffff;
    private const uint EndOfStream = 2;

    internal static void Encode(string source, string target, Action<double> progress)
    {
        int apartment = CoInitializeEx(IntPtr.Zero, 0);
        if (apartment < 0 && apartment != unchecked((int)0x80010106))
            Check(apartment, "无法启动音频组件");
        bool started = false;
        SourceReader reader = null;
        SinkWriter writer = null;
        MediaType pcm = null;
        MediaType mp3 = null;
        try
        {
            // MFSTARTUP_NOSOCKET gives the application only local media support.
            Check(MFStartup(0x00020070, 1), "Windows 媒体组件不可用");
            started = true;
            Check(MFCreateSourceReaderFromURL(source, IntPtr.Zero, out reader), "Windows 无法读取此音频");
            Check(reader.SetStreamSelection(AllStreams, false), "无法选择音轨");
            Check(reader.SetStreamSelection(FirstAudio, true), "找不到音轨");
            pcm = AudioType(Pcm, 176400, true);
            Check(reader.SetCurrentMediaType(FirstAudio, IntPtr.Zero, pcm), "无法解码源文件");
            long duration = ReadDuration(reader);

            Check(MFCreateSinkWriterFromURL(target, IntPtr.Zero, IntPtr.Zero, out writer), "无法创建 MP3");
            uint stream;
            mp3 = AudioType(Mp3, 40000, false);
            Check(writer.AddStream(mp3, out stream), "无法设置 320 kbps MP3");
            Check(writer.SetInputMediaType(stream, pcm, IntPtr.Zero), "Windows MP3 编码器不可用");
            Check(writer.BeginWriting(), "无法开始编码");

            long first = long.MaxValue;
            long last = 0;
            int samples = 0;
            while (true)
            {
                uint index, flags;
                long timestamp;
                Sample sample;
                Check(reader.ReadSample(FirstAudio, 0, out index, out flags, out timestamp, out sample),
                    "读取音轨时发生错误");
                try
                {
                    if ((flags & 1) != 0) throw new ConversionFailure("音轨读取中断。");
                    if (sample != null)
                    {
                        Check(writer.WriteSample(stream, sample), "无法写入 MP3 音轨");
                        samples++;
                        if (first == long.MaxValue) first = timestamp;
                        last = Math.Max(last, timestamp);
                        if (progress != null && duration > 0 && samples % 8 == 0)
                            progress(Math.Max(0, Math.Min(1, (last - first) / (double)duration)));
                    }
                }
                finally { Release(sample); }
                if ((flags & EndOfStream) != 0) break;
            }
            if (samples == 0) throw new ConversionFailure("源文件没有可转换的音频。");
            Check(writer.FinalizeStream(), "无法完成 MP3 文件");
        }
        catch (DllNotFoundException)
        {
            throw new ConversionFailure("找不到 Windows 媒体组件。Windows N 版需要安装媒体功能包。");
        }
        finally
        {
            Release(writer);
            Release(reader);
            Release(mp3);
            Release(pcm);
            if (started) MFShutdown();
            if (apartment >= 0) CoUninitialize();
        }
    }

    private static MediaType AudioType(Guid subtype, uint bytesPerSecond, bool pcm)
    {
        MediaType media;
        Check(MFCreateMediaType(out media), "无法创建音频格式");
        try
        {
            var attributes = (Attributes)media;
            Set(attributes, Major, Audio);
            Set(attributes, Subtype, subtype);
            Set(attributes, Channels, 2);
            Set(attributes, SampleRate, 44100);
            Set(attributes, BytesPerSecond, bytesPerSecond);
            if (pcm)
            {
                Set(attributes, Bits, 16);
                Set(attributes, Block, 4);
            }
            return media;
        }
        catch { Release(media); throw; }
    }

    private static long ReadDuration(SourceReader reader)
    {
        Guid key = Duration;
        PropertyValue value;
        if (reader.GetPresentationAttribute(MediaSource, ref key, out value) < 0) return 0;
        try { return value.Type == 21 || value.Type == 20 ? value.Long : 0; }
        finally { PropVariantClear(ref value); }
    }

    private static void Set(Attributes target, Guid key, Guid value)
    {
        Check(target.SetGuid(ref key, ref value), "无法设置音频格式");
    }

    private static void Set(Attributes target, Guid key, uint value)
    {
        Check(target.SetUInt32(ref key, value), "无法设置音频格式");
    }

    private static void Check(int code, string message)
    {
        if (code < 0) throw new ConversionFailure(message + "（0x" + code.ToString("X8") + "）。");
    }

    private static void Release(object value)
    {
        if (value != null) Marshal.ReleaseComObject(value);
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct PropertyValue
    {
        [FieldOffset(0)] internal ushort Type;
        [FieldOffset(8)] internal long Long;
    }

    [DllImport("ole32.dll")] private static extern int CoInitializeEx(IntPtr reserved, uint options);
    [DllImport("ole32.dll")] private static extern void CoUninitialize();
    [DllImport("ole32.dll")] private static extern int PropVariantClear(ref PropertyValue value);
    [DllImport("mfplat.dll")] private static extern int MFStartup(uint version, uint flags);
    [DllImport("mfplat.dll")] private static extern int MFShutdown();
    [DllImport("mfplat.dll")] private static extern int MFCreateMediaType(out MediaType media);
    [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int MFCreateSourceReaderFromURL(string url, IntPtr options, out SourceReader reader);
    [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int MFCreateSinkWriterFromURL(string url, IntPtr stream, IntPtr options, out SinkWriter writer);

    // These interfaces declare the vtable prefix through the last method the converter uses.
    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("44ae0fa8-ea31-4109-8d2e-4cae4997c555")]
    private interface MediaType { }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("c40a00f2-b93a-4d80-ae8c-5a1c634f58e4")]
    private interface Sample { }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("2cd2d921-c447-44a7-a13c-4adabfc247e3")]
    private interface Attributes
    {
        void GetItem();
        void GetItemType();
        void CompareItem();
        void Compare();
        void GetUInt32();
        void GetUInt64();
        void GetDouble();
        void GetGuid();
        void GetStringLength();
        void GetString();
        void GetAllocatedString();
        void GetBlobSize();
        void GetBlob();
        void GetAllocatedBlob();
        void GetUnknown();
        void SetItem();
        void DeleteItem();
        void DeleteAllItems();
        [PreserveSig] int SetUInt32(ref Guid key, uint value);
        void SetUInt64();
        void SetDouble();
        [PreserveSig] int SetGuid(ref Guid key, ref Guid value);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("70ae66f2-c809-4e4f-8915-bdcb406b7993")]
    private interface SourceReader
    {
        void GetStreamSelection();
        [PreserveSig] int SetStreamSelection(uint index, [MarshalAs(UnmanagedType.Bool)] bool selected);
        void GetNativeMediaType();
        void GetCurrentMediaType();
        [PreserveSig] int SetCurrentMediaType(uint index, IntPtr reserved, MediaType media);
        void SetCurrentPosition();
        [PreserveSig] int ReadSample(uint index, uint control, out uint actual, out uint flags,
            out long timestamp, out Sample sample);
        void Flush();
        void GetServiceForStream();
        [PreserveSig] int GetPresentationAttribute(uint index, ref Guid attribute, out PropertyValue value);
    }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("3137f1cd-fe5e-4805-a5d8-fb477448cb3d")]
    private interface SinkWriter
    {
        [PreserveSig] int AddStream(MediaType media, out uint index);
        [PreserveSig] int SetInputMediaType(uint index, MediaType media, IntPtr options);
        [PreserveSig] int BeginWriting();
        [PreserveSig] int WriteSample(uint index, Sample sample);
        void SendStreamTick();
        void PlaceMarker();
        void NotifyEndOfSegment();
        void Flush();
        [PreserveSig] int FinalizeStream();
    }
}
