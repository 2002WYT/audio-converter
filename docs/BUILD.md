# 从源码构建

在 Windows 上使用 PowerShell 7.4 或更新版本执行以下命令。命令从仓库根目录运行。

## Windows EXE

构建脚本使用 Windows 中的 .NET Framework x64 C# 编译器。运行程序还需要系统的 Media Foundation 组件。

```powershell
New-Item -ItemType Directory -Force .build | Out-Null
.\windows\build-exe.ps1 -Output "$PWD\.build\AudioConverter-Windows-x64.exe"
```

构建产物为单个 EXE。启动后可在「关于」里检查版本号。

在仓库根目录运行 `.\tests\windows-library.ps1`，可测试目录发现、搜索、筛选、音质标记和排序。测试只在 `.build` 中建立占位文件，无需安装网易云音乐。

如已安装 FFmpeg 和 ffprobe，可运行 `.\tests\windows-export.ps1`。脚本生成五种短静音文件，检查原格式导出是否逐字节一致、MP3 是否为 320 kbps，以及同名、失败和进度处理。正常使用 Windows 版无需安装 FFmpeg。

## Android APK

准备 JDK 21、可从 `py -3` 运行的 Python 3，以及 Android SDK。把 JDK 的 `bin` 加入 `PATH`，并设置 `ANDROID_HOME` 指向 SDK 目录。

```powershell
$sdk = $env:ANDROID_HOME
& "$sdk\cmdline-tools\latest\bin\sdkmanager.bat" --sdk_root="$sdk" `
  'platforms;android-36' 'build-tools;36.0.0'

New-Item -ItemType Directory -Force .build | Out-Null
.\android\build-apk.ps1 -Sdk $sdk -Libraries "$PWD\third_party\jump3r" `
  -BuildWorkspace "$PWD\.build" -Output "$PWD\.build\AudioConverter-Android.apk"
```

脚本会在当前 Windows 用户的本地应用数据中生成或复用签名密钥，并检查 APK 签名和对齐。想覆盖安装某个已有版本时，Android 要求新旧 APK 使用同一签名。

需要修改 MP3 编码器时，可用 [Jump3r 对应源码](../third_party/jump3r/jump3r-1.0.6-sources.jar) 构建替换 JAR，保留库 API，并将产物命名为 `jump3r-1.0.6.jar`。把替换 JAR 放在单独目录，将 `-Libraries` 指向该目录，即可重建用于自己测试的 APK。详见 [第三方组件与许可](../THIRD_PARTY.md)。

## 校验发布文件

Release 附带 `SHA256SUMS.txt`，可用以下命令对照核验下载文件。

```powershell
Get-FileHash -Algorithm SHA256 -LiteralPath .\AudioConverter-Windows-x64.exe
Get-FileHash -Algorithm SHA256 -LiteralPath .\AudioConverter-Android.apk
```
