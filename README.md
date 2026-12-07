# 音轨转换

在 Windows 或 Android 设备上将网易云音乐的 `.ncm` 下载文件和 `.uc` 播放缓存批量转成 **320 kbps MP3**。转换在本机完成。

| 平台 | 下载 | 系统要求 |
| --- | --- | --- |
| Windows | [Windows x64 EXE](https://github.com/2002WYT/audio-converter/releases/latest/download/AudioConverter-Windows-x64.exe) | 64 位 Windows，具备 .NET Framework 和 Media Foundation |
| Android | [Android APK](https://github.com/2002WYT/audio-converter/releases/latest/download/AudioConverter-Android.apk) | Android 10 或更新版本 |

[查看所有版本](https://github.com/2002WYT/audio-converter/releases) · [从源码构建](docs/BUILD.md) · [更新日志](CHANGELOG.md) · [第三方组件与许可](THIRD_PARTY.md)

![Windows 的缓存列表、歌手和完整性状态](docs/images/windows-cache.png)

## 使用

**Windows**　打开 EXE，拖入文件或点击选取。打开「网易云缓存」也可以自动发现缓存目录，或手动输入路径。用 `Ctrl`、`Shift` 或 `Ctrl+A` 选择多份文件，再点击转换。若程序附近已有 `MP3-320kbps` 文件夹，会优先使用，否则默认保存到系统的「音乐」目录下。

**Android**　安装 APK。首次打开时，系统会提示选择缓存文件夹。授权后，程序会记住目录。在缓存列表勾选多个项目，或从系统文件选择器多选；默认保存到 `Music/MP3-320kbps`，也可在「设置」里修改。

Android 11 及以上限制授权访问其他应用的 `Android/data` 和私有目录。可以在系统可访问的目录里放好文件，再授权给本程序读取。

## 缓存列表

- Windows 会从本地网易云歌曲索引读取已知的歌名和歌手。没有匹配记录时显示文件名或歌曲 ID。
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
