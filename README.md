# 云音导出

Windows 桌面工具，可将本地网易云音乐 NCM 歌曲批量导出为 FLAC，并保留原文件名、内嵌封面、歌名、歌手和专辑标签。

## 下载与使用

从 [GitHub Releases](https://github.com/nickfox395/ncm-to-flac/releases/latest) 下载 Windows 便携包，完整解压后打开「云音导出.exe」。将歌曲拖进窗口，选择输出目录，点击「开始导出」。

| 导出选项 | 文件位置 |
| --- | --- |
| 不勾选「按专辑分文件夹」（默认） | 输出目录／原文件名.flac |
| 勾选「按专辑分文件夹」 | 输出目录／专辑名／原文件名.flac |

缺少专辑名的歌曲归入「未知专辑」。同一目录有同名文件时，新文件自动加上 (2)、(3) 等编号。

内嵌 FLAC 直接提取音频帧，PCM WAV 进行无损编码。MP3 或 AAC 可转存为 FLAC，音质取决于原音源。更多操作见[使用说明](使用说明.txt)。

## 从源码构建

在装有 .NET Framework 4.8 的 64 位 Windows 上，使用 PowerShell 在仓库根目录运行：

    .\build.ps1

将便携包中的整个 tools 目录复制到 build 目录，双击 build 下的 CloudAudio.exe。便携包包含 Xiph.Org FLAC 1.5.0 工具及 Gyan FFmpeg 8.1，组件说明、源代码地址和许可证随包提供。
