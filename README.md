# KoeCue · 声刻

KoeCue 是一款 Windows x64 本地字幕工作台。它可以从日语视频音轨识别字幕，翻译为简体中文，并提供按时间码校对、保存项目和导出 SRT 的工作流。

现有版本的运行文件名为 `SubtitleForge.exe`。

## 使用

1. 从 [Releases](../../releases) 下载 Windows x64 发布包。首次安装按[部署说明](docs/setup.md)准备运行环境与需要的模型。
2. 打开视频，选择「识别并翻译」。也可以导入现有 SRT，再翻译缺少译文的行。
3. 在制作页校对字幕。作品库可按系列整理项目，任务页可查看处理进度和历史记录。
4. 保存项目或导出 SRT。项目记录视频路径，打开项目时仍需要原视频文件。

## 开发

使用 .NET 10 SDK 构建当前源码。

```powershell
dotnet build src/SubtitleForge-Revision/SubtitleForge-Desktop.csproj -c Release
```

应用使用 WPF、WPF UI、faster-whisper 和 LLamaSharp。[第三方许可](Licenses/)随仓库提供。

## 版本记录

查看[更新记录](CHANGELOG.md)。历史版本以各自的 Windows 发布附件为准，当前源码对应 v0.8。
