# Qwen3-ASR 日语识别

## 实现

- 「设置 → 本地模型」提供 Whisper Small 和 Qwen3-ASR 1.7B 两个选项，使用 `SpeechRecognizer` 保存选择。已有工作区默认使用 Whisper。整段识别和单行重识别都把模型设置传给 `LocalSpeechRecognizer.RecognizeAsync`。[设置与入口](../../src/SubtitleForge-Revision/MainWindow.Translation.cs)
- `LocalSpeechRecognizer` 检查本地权重和运行库，调用对应脚本，读取每行的 `startMs`、`endMs`、`text` 和 `needsReview`，生成现有的 `SubtitleData`。自动设备模式沿用 CUDA 不可用时重试 CPU 的机制。[识别进程](../../src/SubtitleForge-Revision/LocalSpeechRecognizer.cs)
- `recognize_qwen.py` 复用 PyAV 解码，按低能量边界切成约 25 秒的音频块。Qwen3-ASR 的源语种设为日语，ForcedAligner 在 CPU 上输出词时间戳，避免与识别模型争用显存。脚本根据标点、停顿和长度组织字幕行，保留原有标点，并把每行时间换算成视频绝对时间。无法可靠对齐时保留原文并标记回听。[Qwen 脚本](../../src/SubtitleForge-Revision/SpeechRuntime/recognize_qwen.py)
- 权重和 Python 依赖单独存放在 `Models` 和 `SpeechRuntime/QwenPackages`。整段和选段产生的日语原文可继续进入现有翻译流程。[安装布局](../setup.md#可选-qwen3-asr-17b)

## 问题与验证

- Hugging Face 域名无法解析后，从 Qwen 官方 ModelScope 仓库下载权重。三个 Safetensors 文件均已读到有效的张量头，文件尺寸与张量数据跨度一致，总计 6,534,066,056 字节。
- Windows 内嵌 Python 的隔离安装无法构建 SoX。经核对 Qwen 推理入口和日语对齐的导入关系，安装 PyTorch 2.8 CUDA 12.8、Transformers 4.57.6、Nagisa 等推理依赖，与网页演示和其他语种的可选依赖分开。本机运行库安装后约 8.13 GB。
- 工作区 QA 在新增设置之前因找不到模型选择框而失败。接入后通过默认值、模型切换提示、重开工作区保留设置及原工作区回归检查。
- Python 测试覆盖日语标点、全角字符与对齐词的匹配、停顿分行、选段时间偏移和边界、无对齐时保留原文、空转写。[Python 测试](../../src/SubtitleForge-Workspace-QA/test_qwen_speech.py)
- RTX 4060 Laptop GPU 整段转写约 5.84 秒的日语示例，含加载耗时约 23.55 秒，得到两行 `80–1040 ms` 和 `1840–5120 ms`。同素材上的 Whisper Small 在 4.23 秒内输出一个整段字幕。单次测试用于确认流程和输出，耗时包括不同运行库的冷启动。
- 在 2500–5600 ms 选段上重识别，返回 `3060–5140 ms`，时间码位于原视频选段内。从对白中途开始的片段把「駅」识别成了「兵器」。将选段提前至 1450 ms 以保留完整句子后，成功识别「明日の朝、駅の前で待ち合わせしましょう。」，返回 `1850–5130 ms`。
- 将示例降低约 18 dB，重复两遍并分隔 26 秒静音。Qwen CUDA 在约 52.10 秒内输出 4 行，两次对白均被识别，后半段时间码从 31920 ms 开始。此样本用于验证低音量和分块偏移。
- 手动指定 CPU 后同一段视频得到相同的两行及时间码，含加载耗时约 28.58 秒。Windows x64 单文件发布后，烟测窗口标题为 `KoeCue`，工作区可执行文件与发布产物的 SHA-256 一致。
- 隐藏 CUDA 设备并选择「自动」后，应用报告 GPU 不可用并转到 CPU，同样返回两行及对应时间码，耗时约 35.90 秒。

```powershell
$env:DOTNET_CLI_HOME = Join-Path $PWD 'work/dotnet'
$env:NUGET_PACKAGES = Join-Path $PWD 'work/translation-packages'
$dotnet = 'work/dotnet10/dotnet.exe'
$feeds = @('--source', "$PWD/work/wpfui-packages", '--source', "$PWD/work/TranslationCuda-Feed")
$qa = 'work/SubtitleForge-Workspace-QA'

& SpeechRuntime/python.exe -B "$qa/test_qwen_speech.py"
& $dotnet build "$qa/SubtitleForge-Workspace-QA.csproj" @feeds -p:NuGetAudit=false
& $dotnet "$qa/bin/Debug/net10.0-windows/SubtitleForge-Workspace-QA.dll" "$qa/results"
$speech = 'work/SubtitleForge-SpeechDevice-Check/bin/Debug/net10.0-windows/Check.dll'
& $dotnet $speech "$PWD" 'work/日语验证 车站.mp4' cuda full whisper
& $dotnet $speech "$PWD" 'work/日语验证 车站.mp4' cuda full qwen
& $dotnet $speech "$PWD" 'work/日语验证 车站.mp4' cuda clip-offset qwen
& $dotnet $speech "$PWD" 'work/日语验证 车站.mp4' cpu full qwen
$env:CUDA_VISIBLE_DEVICES = '-1'
& $dotnet $speech "$PWD" 'work/日语验证 车站.mp4' auto fallback qwen
Remove-Item Env:CUDA_VISIBLE_DEVICES
$env:HF_HUB_OFFLINE = '1'
$env:KOECUE_SPEECH_DEVICE = 'cuda'
& SpeechRuntime/python.exe -B SpeechRuntime/recognize_qwen.py work/qwen-quiet-long.wav Models/Qwen3-ASR-1.7B
& $dotnet publish work/SubtitleForge-Revision/SubtitleForge-Desktop.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:EnableSingleFileAnalyzer=false -p:DebugType=None -p:NuGetAudit=false @feeds -o work/KoeCue-Qwen-Release
```
