# 字幕翻译的 NVIDIA GPU 加速

## 实现

- 「设置 → 本地模型 → 字幕翻译设备」提供自动、CPU 和 NVIDIA GPU。工作区把选择保存到 `workspace.json` 的 `TranslationDevice` 字段。旧工作区默认自动，语音识别设备继续保存在 `SpeechDevice`。[设置界面](../../src/SubtitleForge-Revision/MainWindow.xaml) · [工作区数据](../../src/SubtitleForge-Revision/MainWindow.Workspace.cs)
- `LocalSubtitleTranslator.OpenAsync` 接收 GGUF 路径、上下文大小、设备选项和取消标记，在后台创建同一个翻译器。自动模式枚举实际 CUDA 设备，尝试将模型层放入显存。无 CUDA 设备或 GPU 无法初始化模型及推理上下文时重新用 CPU 加载。强制 NVIDIA GPU 模式会报告检测或加载失败的原因。CPU 模式将 GPU 层数设为 0，并关闭计算卸载。[翻译器](../../src/SubtitleForge-Revision/LocalSubtitleTranslator.cs)
- 整段翻译、单行重译、选段合译和自然版候选共用设备选择。继续使用 `Hy-MT3-1.8B-Q4_K_M.gguf` 和原有的提示词、译文行数校验及候选确认流程。任务详情和处理记录保存实际设备，有回退时记录原因。[整段翻译](../../src/SubtitleForge-Revision/MainWindow.Translation.cs) · [重译与合译](../../src/SubtitleForge-Revision/MainWindow.Revision.cs)

## 依赖和遇到的问题

- 默认的 LLamaSharp Windows 加载器通过 CUDA Toolkit 的环境和版本信息选择后端。本机只有显卡驱动和软件目录中的 CUDA 组件。存在随应用发布的 `ggml-cuda.dll` 时，翻译器把 CUDA 12 交给 LLamaSharp 的原生库选择器，同时保留 CPU 后端作为备选。这项配置在进程内生效。[CUDA 后端包](https://www.nuget.org/packages/LLamaSharp.Backend.Cuda12.Windows/0.30.0)
- 检查 DLL 导入表发现后端还需要 `cudart64_12.dll`。从核对过 SHA-256 的 NVIDIA Windows wheel 提取 CUDA Runtime 12.9.79 和许可文件，放入本地 `SpeechRuntime/CudaRuntime`。翻译和识别共用已有的 cuBLAS DLL。CUDA 后端包的 NuGet 仓库签名已识别，本机离线检查时无法连接证书吊销服务。[CUDA Runtime 12.9.79](https://pypi.org/project/nvidia-cuda-runtime-cu12/12.9.79/)
- 离线还原项目时，NuGet 按项目目录解释相对源路径。改用工作区内两个包源的绝对路径后，构建与发布通过。

## 实际验证

| 检查 | 结果 |
| --- | --- |
| 默认值与重启恢复 | 工作区 QA 先因缺少设备控件失败，改动后通过。翻译设为 GPU、语音识别设为 CPU，重启后分别恢复。 |
| RTX 4060 Laptop GPU | 原生日志确认 GPU 模式卸载 33/33 层，强制 CPU 模式卸载 0/33 层。同一进程依次切换 CPU、强制 GPU、自动和 CPU 均通过。 |
| 同一模型的 8 条单行翻译 | 首轮 CPU 模型加载 1.54 秒，翻译 4.60 秒。强制 GPU 模型加载 0.95 秒，翻译 0.90 秒。自动也选择 CUDA。计时仅为本机这组样本的结果。 |
| 无 CUDA 设备和缺运行库 | 用 `CUDA_VISIBLE_DEVICES=-1` 模拟无设备，用未包含 NVIDIA DLL 的 QA 目录模拟缺库。两种情况下自动模式均完成 CPU 翻译。模拟无设备时，强制 GPU 报告原因和可用操作。 |
| 视频与编辑流程 | 视频 QA 在 GPU 和模拟无 CUDA 设备的场景中均通过识别、整段翻译、导出及单行重识别，任务记录包含翻译设备及回退原因。重译 QA 通过选段合译、自然版、单行重译、预览取消及撤销检查。 |
| 本地交付 | 生成 `SubtitleForge-v0.8-翻译GPU.exe`。校验可执行文件包含本次构建的程序集，发布目录与本地 CUDA 后端文件哈希一致，并通过启动检查。 |

## 验证命令

以下命令从本机工作区根目录执行。`$check/desktop-qa` 是从视频 QA 和重译 QA 构建的隔离目录，包含模型及运行组件的测试副本。

```powershell
$env:DOTNET_CLI_HOME = Join-Path $PWD 'work/dotnet'
$env:NUGET_PACKAGES = Join-Path $PWD 'work/translation-packages'
$dotnet = 'work/dotnet10/dotnet.exe'
$feed = Join-Path $PWD 'work/TranslationCuda-Feed'
$localFeed = Join-Path $PWD 'work/wpfui-packages'
$qa = 'work/SubtitleForge-Workspace-QA'
$check = 'work/SubtitleForge-TranslationDevice-Check'
$model = (Resolve-Path 'Models/Hy-MT3-1.8B-Q4_K_M.gguf').Path
$video = (Resolve-Path 'work/日语验证 车站.mp4').Path

& $dotnet build "$qa/SubtitleForge-Workspace-QA.csproj" --source $localFeed --source $feed -p:NuGetAudit=false
& $dotnet "$qa/bin/Debug/net10.0-windows/SubtitleForge-Workspace-QA.dll" "$qa/results"
& $dotnet build "$check/Check.csproj" --source $localFeed --source $feed -p:NuGetAudit=false
$probe = "$check/bin/Debug/net10.0-windows/Check.dll"
& $dotnet $probe . $model switch
& $dotnet $probe "$qa/bin/Debug/net10.0-windows" $model fallback
& $dotnet $probe . $model cancel
& $dotnet "$check/desktop-qa/SubtitleForge-Revision-QA.dll" $model
& $dotnet "$check/desktop-qa/SubtitleForge-Revision-Video-QA.dll" $video "$check/video/results.srt"

$env:CUDA_VISIBLE_DEVICES = '-1'
try {
    & $dotnet $probe . $model fallback
    & $dotnet $probe . $model explicit-unavailable
    & $dotnet "$check/desktop-qa/SubtitleForge-Revision-Video-QA.dll" $video "$check/video-masked/results.srt"
} finally {
    Remove-Item Env:CUDA_VISIBLE_DEVICES
}
```
