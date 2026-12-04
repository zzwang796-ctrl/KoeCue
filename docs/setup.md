# 安装与本地运行

## Windows 安装

1. 安装 [Microsoft .NET 10 Desktop Runtime（x64）](https://dotnet.microsoft.com/en-us/download/dotnet/10.0)。
2. 在 [KoeCue v0.9](https://github.com/zzwang796-ctrl/KoeCue/releases/tag/v0.9) 下载 `KoeCue-v0.9-win-x64-base.zip`。如果要从视频识别日语，另下载配套的[语音运行库](https://github.com/zzwang796-ctrl/KoeCue/releases/download/v0.8/KoeCue-SpeechRuntime-win-x64.zip)。
3. 将附件解压至同一个可写目录。解压语音运行环境后再解压主程序包，以主程序包中的两个识别脚本为准。只手工校对或导出 SRT 时，主程序包即可使用。
4. 按下表准备所用功能的模型，运行 `KoeCue.exe`。可按需关闭程序并移动整个目录。

旧版附件沿用各自发布时的程序名，旧项目可以在新版的「作品库 → 打开项目」打开。

## 模型放置位置

| 功能 | 下载来源 | 路径 |
| --- | --- | --- |
| Whisper Small 语音识别 | [Systran faster-whisper-small](https://huggingface.co/Systran/faster-whisper-small/tree/main) | `Models/faster-whisper-small/`，放置 `config.json`、`model.bin`、`tokenizer.json`、`vocabulary.txt` |
| 字幕翻译 | [腾讯 Hy-MT3 1.8B GGUF](https://huggingface.co/tencent/Hy-MT3-1.8B-GGUF/tree/main) | `Models/Hy-MT3-1.8B-Q4_K_M.gguf`，下载同名 Q4_K_M 文件 |
| 可选的 Qwen 语音识别 | [Qwen3-ASR 1.7B](https://modelscope.cn/models/Qwen/Qwen3-ASR-1.7B) | `Models/Qwen3-ASR-1.7B/`，保留权重分片、索引、配置和分词文件 |
| 可选的 Qwen 时间戳对齐 | [Qwen3-ForcedAligner 0.6B](https://modelscope.cn/models/Qwen/Qwen3-ForcedAligner-0.6B) | `Models/Qwen3-ForcedAligner-0.6B/`，保留权重、配置和分词文件 |

配置完成的目录示例如下。`QwenPackages` 和 `CudaRuntime` 按所选模型与设备安装。

```text
KoeCue.exe
Licenses/
runtimes/win-x64/native/
SpeechRuntime/
  python.exe
  recognize.py
  recognize_qwen.py
  CudaRuntime/
  QwenPackages/
Models/
  faster-whisper-small/
    model.bin
  Hy-MT3-1.8B-Q4_K_M.gguf
  Qwen3-ASR-1.7B/
    model-00001-of-00002.safetensors
    model-00002-of-00002.safetensors
  Qwen3-ForcedAligner-0.6B/
    model.safetensors
```

## 可选 NVIDIA 加速

「设置 → 本地模型」可分别选择语音识别和字幕翻译设备。自动模式优先尝试 CUDA。遇到后端报告的设备或加载问题时会采用 CPU，实际设备和回退原因显示在任务状态中。

对于 **Whisper Small CUDA** 和 **Hy-MT3 CUDA 翻译**，装好 NVIDIA 驱动后，把 `cublas64_12.dll`、`cublasLt64_12.dll`、`cudart64_12.dll` 放进 `SpeechRuntime/CudaRuntime/`。语音运行库提供 CTranslate2 使用的 cuDNN 组件。

可在发行目录下用常规 Python 3.12 x64 从 NVIDIA 的 Windows wheel 获取所需 DLL。以下命令把 wheel 展开至临时目录，并复制当前程序使用的文件。

```powershell
$cudaSource = Join-Path $env:TEMP ('koecue-cuda-' + [guid]::NewGuid().ToString('N'))
py -3.12 -m pip install --only-binary=:all: --target $cudaSource `
  'nvidia-cublas-cu12==12.8.4.1' 'nvidia-cuda-runtime-cu12==12.9.79'
if ($LASTEXITCODE -ne 0) { throw 'CUDA 组件安装失败' }
$cudaTarget = New-Item -ItemType Directory -Force 'SpeechRuntime/CudaRuntime'
foreach ($name in 'cublas64_12.dll', 'cublasLt64_12.dll', 'cudart64_12.dll') {
    $file = Get-ChildItem -LiteralPath $cudaSource -Recurse -File -Filter $name | Select-Object -First 1
    if ($null -eq $file) { throw "未找到 $name" }
    Copy-Item -LiteralPath $file.FullName -Destination $cudaTarget.FullName
}
```

[NVIDIA cuBLAS wheel](https://pypi.org/project/nvidia-cublas-cu12/12.8.4.1/) · [NVIDIA CUDA Runtime wheel](https://pypi.org/project/nvidia-cuda-runtime-cu12/12.9.79/)

基础包包含 CPU 翻译后端。要使用 **Hy-MT3 CUDA 翻译**，从 NuGet 下载与应用版本匹配的 [LLamaSharp.Backend.Cuda12.Windows 0.30.0](https://www.nuget.org/packages/LLamaSharp.Backend.Cuda12.Windows/0.30.0)，用 ZIP 工具打开 `.nupkg`。将包内 `LLamaSharpRuntimes/win-x64/native/cuda12/` 的五个 DLL 复制到应用目录的 `runtimes/win-x64/native/cuda12/`，然后重启 KoeCue。选择「设置 → 本地模型 → 字幕翻译设备 → NVIDIA GPU」验证设备。Qwen 的 CUDA 转写按下一节安装 PyTorch。

## 可选 Qwen3-ASR 1.7B

Qwen 使用独立的 Python 依赖。两套权重合计约 6.54 GB，本机实测 CUDA 版 Python 依赖展开后约 8.13 GB。配好上表中的 Qwen 和 ForcedAligner 目录后，在带有 `SpeechRuntime` 的发行目录执行以下命令。需要常规 Python 3.12 x64 和 pip。

```powershell
py -3.12 -m pip install --target SpeechRuntime/QwenPackages --no-deps 'qwen-asr==0.0.6'
if ($LASTEXITCODE -ne 0) { throw 'Qwen 包安装失败' }
py -3.12 -m pip install --target SpeechRuntime/QwenPackages `
  --extra-index-url https://download.pytorch.org/whl/cu128 `
  'torch==2.8.0+cu128' 'transformers==4.57.6' 'accelerate==1.12.0' `
  'nagisa==0.2.11' 'numpy<2.4' librosa soundfile
```

只用 CPU 的机器可将第二条命令的 `cu128` 索引改为 `cpu`，PyTorch 版本改为 `'torch==2.8.0+cpu'`。Qwen 的 CUDA 推理由 PyTorch 提供，ForcedAligner 在 CPU 上运行。回到「设置 → 本地模型」，选择「Qwen3-ASR 1.7B」。

## 校验下载

用 PowerShell 查看文件 SHA-256，再与发布页附带的 `SHA256SUMS.txt` 对照。

```powershell
Get-FileHash -Algorithm SHA256 .\KoeCue-v0.9-win-x64-base.zip
Get-FileHash -Algorithm SHA256 .\KoeCue-SpeechRuntime-win-x64.zip
```

安装完成后查看[使用说明](user-guide.md)。
