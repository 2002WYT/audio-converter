# 音轨转换

Windows 版支持按原音质导出普通音频，或统一转换为 **320 kbps MP3**。Android 版沿用 MP3 输出。所有文件都在本机处理。

| 平台 | 下载 | 系统要求 |
| --- | --- | --- |
| Windows | [Windows x64 EXE](https://github.com/2002WYT/audio-converter/releases/latest/download/AudioConverter-Windows-x64.exe) | 64 位 Windows，具备 .NET Framework 和 Media Foundation |
| Android | [Android APK](https://github.com/2002WYT/audio-converter/releases/latest/download/AudioConverter-Android.apk) | Android 10 或更新版本 |

[查看所有版本](https://github.com/2002WYT/audio-converter/releases) · [从源码构建](docs/BUILD.md) · [更新日志](CHANGELOG.md) · [第三方组件与许可](THIRD_PARTY.md)

<img src="docs/images/windows-output.png" alt="Windows 版选择 24 位 96 kHz FLAC 后的输出选项" width="486">

## 使用

**Windows**　拖入音频文件或点击选取。单选时，窗口上方会显示 Windows 能读取到的格式、采样率、位深或码率。可在导出前选择保存目录。

| 输入 | 保留原音质（默认） | 统一转 MP3 |
| --- | --- | --- |
| 未加密的 FLAC、WAV、MP3、M4A、AAC | 逐字节复制，保留原格式、音质与标签 | 重新编码为 320 kbps MP3 |
| NCM、UC | 不适用，仍输出 MP3 | 320 kbps MP3 |

单独选择 NCM 或 UC 时，程序自动选中 MP3。混选时，界面会标明两类文件各有多少个。切换输出方式会在「原音质」和「MP3-320kbps」这两个默认目录间切换，手动指定的路径会保留。程序优先使用附近已有的同名文件夹，否则在系统「音乐」目录下创建。

转换成 MP3 会损失部分音频信息。若要保留高采样率、位深或原有的有损压缩文件，请选择「保留原音质」。

**Android**　安装 APK。首次打开时，系统会提示选择缓存文件夹。授权后，程序会记住目录。在缓存列表勾选多个项目，或从系统文件选择器多选；默认保存到 `Music/MP3-320kbps`，也可在「设置」里修改。

Android 11 及以上限制授权访问其他应用的 `Android/data` 和私有目录。可以在系统可访问的目录里放好文件，再授权给本程序读取。

## Windows 版网易云目录

![Windows 版网易云目录，支持搜索、源音质筛选和多选](docs/images/windows-cache.png)

1. 打开「网易云目录」。程序优先选用上次手动选择且仍有歌曲的文件夹，然后检查网易云默认缓存和常用下载位置。找不到时会提示选择目录。可从下拉列表切换目录，也可以粘贴路径后按回车。
2. 按 `Ctrl+F` 搜索歌名、歌手或原始文件名。用空格组合关键词，例如 `微光 live`。按 `Esc` 清空搜索。歌曲信息来自本地歌曲索引、历史记录和已缓存的歌曲详情。没有可用记录时，可按文件名或歌曲 ID 搜索。
3. 用「全部音质」筛选同一首歌的不同版本。点击歌曲、歌手、源音质或文件名列头可排序。鼠标停在源音质上可查看依据，停在文件名上可看完整路径。
4. 用 `Ctrl` 或 `Shift` 多选。点击「全选结果」或在列表中按 `Ctrl+A` 只选择当前结果。被筛掉的文件会取消选中。刷新保留筛选条件，切换目录会清空筛选。

**源音质** 取自缓存文件名、文件名里的码率标记，或文件名和大小都匹配的本地下载记录。档位编号（如 999、3999）不直接等同于 kbps。无法确认时显示「未知」。MP3 输出的 320 kbps 是目标码率，转码无法补回原音频缺失的细节。

## 文件状态与批量操作

- 文件名带 MD5 的 `.uc` 会逐个校验。其他文件即使文件头正常，仍会标记「完整性未知」。
- 批量转换会继续处理剩余文件，并列出失败项目。同名输出会自动加编号。

<img src="docs/images/android-settings.png" alt="Android 的保存目录设置与关于页面，显示版本 1.3.0" width="320">

## 项目结构

| 路径 | 内容 |
| --- | --- |
| [`windows/`](windows/) | WinForms 界面、缓存浏览和 Windows Media Foundation 转换 |
| [`android/`](android/) | Android 文件权限、系统解码、MP3 编码及 APK 构建 |
| [`assets/`](assets/) | Android 界面资源、字体和交互样式 |
| [`third_party/jump3r/`](third_party/jump3r/) | 构建使用的 Jump3r JAR 和对应源码 |

欢迎在 [Issues](https://github.com/2002WYT/audio-converter/issues) 中提交可以复现的问题。
