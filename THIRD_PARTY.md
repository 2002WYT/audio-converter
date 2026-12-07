# 第三方组件与许可

| 组件 | 用途 | 许可与来源 |
| --- | --- | --- |
| Jump3r 1.0.6 | Android 的 MP3 编码器 | [LGPL 2.1 或更新版本](LICENSES/Jump3r-LGPL-2.1.txt) · [Maven Central](https://central.sonatype.com/artifact/io.github.raphimc/jump3r/1.0.6) · [对应源码](third_party/jump3r/jump3r-1.0.6-sources.jar) |
| ncmdump 1.5.1 | NCM 容器格式参考 | [MIT](LICENSES/ncmdump-MIT.txt) · [项目仓库](https://github.com/taurusxin/ncmdump) |
| Funnel Display | 界面字体 | [SIL OFL 1.1](LICENSES/funnel-display-OFL.txt) · [Google Fonts](https://github.com/google/fonts/tree/main/ofl/funneldisplay) |
| Funnel Sans | 界面字体 | [SIL OFL 1.1](LICENSES/funnel-sans-OFL.txt) · [Google Fonts](https://github.com/google/fonts/tree/main/ofl/funnelsans) |

Windows 版调用系统自带的 Media Foundation。Android 版用系统媒体组件解码，并在构建时从 Jump3r JAR 中打包所用的编码类。

接收者可以为个人使用修改 Android 应用、替换 Jump3r 并重新构建，也可以为调试此类修改而对链接部分进行反向工程。替换库和重建的步骤见 [构建说明](docs/BUILD.md)。
