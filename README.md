# 音轨转换

在 Windows 或 Android 设备上将网易云音乐的 `.ncm` 下载文件和 `.uc` 播放缓存批量转成 **320 kbps MP3**。转换在本机完成。

| 平台 | 下载 | 系统要求 |
| --- | --- | --- |
| Windows | [Windows x64 EXE](https://github.com/2002WYT/audio-converter/releases/latest/download/AudioConverter-Windows-x64.exe) | 64 位 Windows，具备 .NET Framework 和 Media Foundation |
| Android | [Android APK](https://github.com/2002WYT/audio-converter/releases/latest/download/AudioConverter-Android.apk) | Android 10 或更新版本 |

[查看所有版本](https://github.com/2002WYT/audio-converter/releases) · [从源码构建](docs/BUILD.md) · [更新日志](CHANGELOG.md) · [第三方组件与许可](THIRD_PARTY.md)

![Windows 版网易云目录，支持搜索、源音质筛选和多选](docs/images/windows-cache.png)

## 使用

**Windows**　打开 EXE，拖入文件或点击选取。也可以从主窗口的「网易云目录」进入歌曲列表。若程序附近已有 `MP3-320kbps` 文件夹，会优先使用，否则默认保存到系统的「音乐」目录下。

**Android**　安装 APK。首次打开时，系统会提示选择缓存文件夹。授权后，程序会记住目录。在缓存列表勾选多个项目，或从系统文件选择器多选；默认保存到 `Music/MP3-320kbps`，也可在「设置」里修改。

Android 11 及以上限制授权访问其他应用的 `Android/data` 和私有目录。可以在系统可访问的目录里放好文件，再授权给本程序读取。

## Windows 版网易云目录

1. 打开「网易云目录」。程序优先选用上次手动选择且仍有歌曲的文件夹，然后检查网易云默认缓存和常用下载位置。找不到时会提示选择目录。可从下拉列表切换目录，也可以粘贴路径后按回车。
2. 按 `Ctrl+F` 搜索歌名、歌手或原始文件名。用空格组合关键词，例如 `微光 live`。按 `Esc` 清空搜索。歌曲信息来自本地歌曲索引、历史记录和已缓存的歌曲详情。没有可用记录时，可按文件名或歌曲 ID 搜索。
3. 用「全部音质」筛选同一首歌的不同版本。点击歌曲、歌手、源音质或文件名列头可排序。鼠标停在源音质上可查看依据，停在文件名上可看完整路径。
4. 用 `Ctrl` 或 `Shift` 多选。点击「全选结果」或在列表中按 `Ctrl+A` 只选择当前结果。被筛掉的文件会取消选中。刷新保留筛选条件，切换目录会清空筛选。

**源音质** 取自缓存文件名、文件名里的码率标记，或文件名和大小都匹配的本地下载记录。档位编号（如 999、3999）不直接等同于 kbps。无法确认时显示「未知」。主窗口的 320 kbps 是输出设置，转码无法补回原音频缺失的细节。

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
