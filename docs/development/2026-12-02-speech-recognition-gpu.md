# 语音识别的 NVIDIA GPU 加速

## 实现

- 「设置 → 本地模型 → 语音识别设备」提供自动、CPU 和 NVIDIA GPU。选项保存到工作区的 `workspace.json`，字段为 `SpeechDevice`。旧工作区缺少字段时使用自动。整段识别和单行重识别读取同一项设置。[设置界面](../../src/SubtitleForge-Revision/MainWindow.xaml) · [工作区数据](../../src/SubtitleForge-Revision/MainWindow.Workspace.cs)
- `LocalSpeechRecognizer.RecognizeAsync` 接收视频路径、总时长、可选片段范围、设备和取消标记，通过独立 Python 进程输出带时间码的 `SubtitleData[]`。识别沿用 Whisper Small 和日语参数，CPU 使用 `int8`，CUDA 使用 `int8_float16`。字幕翻译继续由 CPU 执行。[识别入口](../../src/SubtitleForge-Revision/LocalSpeechRecognizer.cs) · [推理脚本](../../src/SubtitleForge-Revision/SpeechRuntime/recognize.py)
- 自动模式先尝试 CUDA。Python 在检测到 CUDA 设备、运行库或 CUDA 精度支持问题时返回退出码 3。自动模式丢弃这次尝试的临时结果，启动独立的 CPU 进程重试一次。强制 GPU 模式显示错误和切换 CPU 的方法。取消、无效视频和其他识别错误沿用原有处理。任务进行时和处理记录中显示识别设备，回退时附上原因。[整段识别](../../src/SubtitleForge-Revision/MainWindow.Translation.cs) · [单行重识别](../../src/SubtitleForge-Revision/MainWindow.SpeechReview.cs)

## 遇到的问题

- 本机 RTX 4060 可以加载 CUDA 模型，首次实际推理时因找不到 `cublas64_12.dll` 失败。从 NVIDIA 发布的 Windows cuBLAS 12.8.4.1 wheel 提取 `cublas64_12.dll`、`cublasLt64_12.dll` 和许可文件，放进本地发行目录的 `SpeechRuntime/CudaRuntime`。校验了下载包的 SHA-256，保留现有 CTranslate2 自带的 cuDNN 9。程序只把该目录加到 GPU 子进程的 `PATH`。两份 DLL 合计约 752 MiB，保存在本地运行目录。[NVIDIA cuBLAS 12.8.4.1](https://pypi.org/project/nvidia-cublas-cu12/12.8.4.1/)
- 测试目录创建 junction 时被 Windows 拒绝，改为复制运行组件和模型到隔离的 QA 目录。另建一份省略 `CudaRuntime` 的测试副本，复现缺库回退。

## 验证结果

| 验证项 | 本机结果 |
| --- | --- |
| 工作区 QA | 新增检查先因缺少 `SettingsSpeechDevice` 失败，修改后通过默认值和重启恢复检查。原有编辑器、系列、收藏、删除和处理记录检查通过。 |
| 真实语音识别 | 在 RTX 4060 Laptop GPU、驱动 616.56 上使用同一段约 5.8 秒的日语样片。整段识别 CPU 耗时 3.47 秒，强制 GPU 耗时 2.69 秒，均输出相同原文。自动模式单行识别走 CUDA，耗时 1.84 秒。耗时包含子进程启动和加载模型。 |
| 兼容性 | 用 `CUDA_VISIBLE_DEVICES=-1` 模拟无可用 CUDA 设备，再用缺少 cuBLAS 的副本验证缺库场景。两种场景下自动模式完成 CPU 重试，强制 GPU 模式报告具体错误。无效视频直接返回原始读取错误。 |
| 取消与部分输出 | 模拟 CUDA 已输出一条字幕后失败，结果只包含 CPU 输出。模拟识别中途取消，GPU 进程停止，未启动 CPU 重试。 |
| 桌面流程 | 视频 QA 在 GPU 和自动回退到 CPU 的场景中均通过整段识别、字幕翻译、导出和单行重识别。两种识别入口都保存了设备，CPU 回退记录包含具体原因。停止识别后，原任务结束并可重新启动。 |
| 本地交付 | 生成 `SubtitleForge-v0.8-GPU.exe`，确认 EXE 包含本次构建的程序集，并完成启动检查。工作区、运行目录与仓库源码中的识别脚本 SHA-256 一致。 |

## 验证命令

从本机工作区根目录运行。进程级检查使用本次验证的 `work/SubtitleForge-SpeechDevice-Check`，其 `video-qa` 子目录包含测试用运行组件及模型副本。

```powershell
$env:DOTNET_CLI_HOME = Join-Path $PWD 'work/dotnet'
$env:NUGET_PACKAGES = Join-Path $PWD 'work/translation-packages'
$dotnet = 'work/dotnet10/dotnet.exe'
$qa = 'work/SubtitleForge-Workspace-QA'
$check = 'work/SubtitleForge-SpeechDevice-Check'
$probe = "$check/bin/Debug/net10.0-windows/Check.dll"
$video = (Resolve-Path 'work/日语验证 车站.mp4').Path

& $dotnet build "$qa/SubtitleForge-Workspace-QA.csproj" --source work/wpfui-packages -p:NuGetAudit=false
& $dotnet "$qa/bin/Debug/net10.0-windows/SubtitleForge-Workspace-QA.dll" "$qa/results"
& $dotnet build "$check/Check.csproj" --source work/wpfui-packages -p:NuGetAudit=false
& $dotnet $probe . $video cpu whole
& $dotnet $probe . $video cuda whole
& $dotnet $probe . $video auto clip
& $dotnet $probe "$check/no-cuda-runtime" $video auto fallback
& $dotnet $probe "$check/no-cuda-runtime" $video cuda explicit
& $dotnet $probe "$check/fixture" buffer auto buffer
& $dotnet $probe "$check/fixture" cancel auto cancel
& $dotnet "$check/video-qa/SubtitleForge-Revision-Video-QA.dll" $video "$check/video-qa-gpu-retry/result.srt"
& $dotnet "$check/video-qa/SubtitleForge-Revision-Video-QA.dll" $video "$check/video-qa-cancel/result.srt" cancel
$env:CUDA_VISIBLE_DEVICES = '-1'
try {
    & $dotnet "$check/video-qa/SubtitleForge-Revision-Video-QA.dll" $video "$check/video-qa-fallback/result.srt"
} finally {
    Remove-Item Env:CUDA_VISIBLE_DEVICES
}
```
