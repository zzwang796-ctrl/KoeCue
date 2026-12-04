# KoeCue · 声刻

**面向日语视频的 Windows 本地字幕工作台。** 从音轨生成带时间码的日语字幕，翻译成简体中文，在画面旁逐行校对，再保存项目或导出双语 SRT。配置好运行库和模型后，日常识别与翻译可离线完成。

[下载 v0.9](https://github.com/zzwang796-ctrl/KoeCue/releases/tag/v0.9) · [安装说明](docs/setup.md) · [使用说明](docs/user-guide.md) · [更新记录](CHANGELOG.md)

## 界面展示

**制作 · 对照视频校对双语字幕**

![KoeCue 制作页。左侧是带中日双语字幕的视频预览和时间轴，右侧是可编辑的日语原文、中文译文和时间码。](docs/screenshots/editor.png)

**作品库首页 · 最近编辑、系列与收藏标记**

![KoeCue 作品库首页，顶部显示最近编辑的项目，下方按系列和未归类项目展示作品。](docs/screenshots/library-overview.png)

**系列详情 · 封面背景与集内项目**

![KoeCue 系列详情页，使用系列封面作背景，并提供项目卡片、搜索和管理操作。](docs/screenshots/library-series-detail.png)

<details>
<summary>查看更多界面 · 集数与收藏示例、模型设置</summary>

**作品库 · 按系列收纳、标记收藏**

![KoeCue 作品库系列详情，展示视频封面、集数和黄色收藏星标。](docs/screenshots/series.png)

**设置 · 分别选择识别模型和运行设备**

![KoeCue 本地模型设置，展示 Qwen3-ASR 选择，以及语音识别与字幕翻译各自的设备选项。](docs/screenshots/settings.png)

</details>

## 快速上手

1. 安装 .NET 10 Desktop Runtime（x64），解压发布页的 `KoeCue-v0.9-win-x64-base.zip`。需要识别视频时，把语音运行环境解压到同一位置，并准备识别模型。[安装及目录布局](docs/setup.md)
2. 在「制作」打开视频，点「识别并翻译」。手头已有日语 SRT 时，可直接导入，再点「翻译字幕」。翻译使用本地混元 Hy-MT3 1.8B 量化模型。
3. 选中字幕即可跳转对应画面。双击编辑原文或译文，右键可回听、重识别原文、重新翻译或调整时间。
4. 用「保存」保留可编辑的项目，用「导出 SRT」交付字幕。项目引用原视频，归档时同时保留项目和媒体文件。[完整操作流程](docs/user-guide.md)

## 四个工作区

| 页面 | 可以完成的工作 |
| --- | --- |
| **作品库** | 查看最近编辑、按系列收纳、按状态搜索、筛选收藏。系列按集数排序，默认使用排序首个项目的封面。 |
| **制作** | 预览画面对照字幕，回听与重识别，调整时间，单行重译、选段合译、补译及全部重译。 |
| **任务** | 查看当前处理阶段和历史。可停止任务或删除处理记录。 |
| **设置** | 分别设置识别模型、语音识别设备、翻译设备和翻译模式，包括按一人独白处理上下文和人称的 ASMR 模式。 |

## 技术架构

```mermaid
flowchart LR
    Video[本地视频] --> Speech[本地语音识别]
    Speech --> Whisper[Whisper Small<br/>faster-whisper + CTranslate2]
    Speech --> Qwen[Qwen3-ASR 1.7B<br/>PyTorch + Transformers]
    Qwen --> Align[ForcedAligner<br/>日语词级时间戳]
    Whisper --> Cues[字幕行<br/>原文 + 毫秒时间码]
    Align --> Cues
    SRT[导入 SRT] --> Cues
    Cues --> Translate[Hy-MT3 1.8B<br/>LLamaSharp + llama.cpp]
    Cues --> Editor[WPF 字幕编辑器]
    Translate --> Editor
    Editor --> Project[项目 JSON]
    Editor --> Export[双语 SRT]
```

- **识别与时间码**。WPF 通过独立 Python 进程调度识别，从标准输出读取逐行 JSON。PyAV 解码选段后，识别脚本将片段时间加回视频时间轴。Qwen 转写出的词级时间戳按标点、停顿和行长组织为字幕。对齐异常时保留原文并标记待回听。[识别入口](src/SubtitleForge-Revision/LocalSpeechRecognizer.cs) · [Qwen 处理流程](src/SubtitleForge-Revision/SpeechRuntime/recognize_qwen.py)
- **设备调度**。语音识别和翻译可以独立选择自动、CPU 或 NVIDIA CUDA，可用性按各自后端判断。Qwen 用 GPU 转写时，ForcedAligner 在 CPU 生成时间戳，降低同一块显卡的显存压力。自动模式在识别后端报告 CUDA 不可用时重试 CPU。[识别 GPU 记录](docs/development/2026-12-02-speech-recognition-gpu.md) · [翻译 GPU 记录](docs/development/2026-12-02-subtitle-translation-gpu.md)
- **上下文翻译与写回校验**。翻译按相邻对白分组，ASMR 模式提供附近字幕和角色人称。选段合译提供候选预览，应用后可整次撤销。批量写回会核对字幕编号、原文和当前译文，保护推理期间的手工编辑。[本地翻译器](src/SubtitleForge-Revision/LocalSubtitleTranslator.cs) · [全部重译记录](docs/development/2026-12-03-bulk-retranslation.md)
- **项目与导出**。项目 JSON 保存字幕、播放位置和视频引用，写入经临时文件替换，覆盖保存时生成上一版 `.bak`。SRT 导出前校验字幕时间，并提示缺译行。[项目文件](src/SubtitleForge-Revision/ProjectFiles.cs) · [SRT 读写](src/SubtitleForge-Revision/SubtitleFile.cs)

## 模型与实测

| 功能 | 默认或可选 | 权重大小 | 本机运行方式 |
| --- | --- | --- | --- |
| 日语识别 | **Whisper Small** · 默认 | 约 486 MB | CTranslate2，CPU INT8 或 NVIDIA CUDA |
| 日语识别 | **Qwen3-ASR 1.7B** · 可选 | 约 6.54 GB，含 ForcedAligner | PyTorch，CPU 或 CUDA 转写，CPU 对齐 |
| 简体中文翻译 | **Hy-MT3 1.8B Q4_K_M** | 约 1.35 GB | LLamaSharp，CPU 或 CUDA |

在 RTX 4060 Laptop 的约 5.84 秒日语样本上，Whisper Small CUDA 用时 4.23 秒，Qwen CUDA 用时 23.55 秒，Qwen CPU 用时 28.58 秒。计时包含启动、加载、识别与时间戳处理。Qwen 适合拿实际素材做第二路对照，特别是存在耳语、音效或长停顿时，建议以回听结果为准。[环境、样本和结果](docs/development/2026-12-04-qwen-speech-recognition.md)

## 源码构建与验证

需要 Windows x64 和 .NET 10 SDK。在仓库根目录执行以下命令。

```powershell
dotnet build src/SubtitleForge-Revision/SubtitleForge-Desktop.csproj -c Release
dotnet publish src/SubtitleForge-Revision/SubtitleForge-Desktop.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:IncludeSourceRevisionInInformationalVersion=false -o publish
```

从构建目录运行时，按[安装说明](docs/setup.md)配置 `Models` 与 `SpeechRuntime`。以下命令运行工作区和时间戳回归检查。SRT 推理检查需要混元模型。

```powershell
dotnet run --project src/SubtitleForge-Workspace-QA/SubtitleForge-Workspace-QA.csproj -- "$env:TEMP\koecue-workspace-qa"
py -3.12 -B src/SubtitleForge-Workspace-QA/test_qwen_speech.py
$model = 'Models/Hy-MT3-1.8B-Q4_K_M.gguf'
dotnet run --project src/SubtitleForge-Revision-SRT-QA/SubtitleForge-Revision-SRT-QA.csproj -- $model "$env:TEMP\koecue-srt-qa"
```

按模块记录的实现、问题和验证命令见[开发记录](docs/development/)。[第三方许可与声明](Licenses/)随仓库提供。
