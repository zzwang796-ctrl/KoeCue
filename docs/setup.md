# 安装与本地运行

## Windows 发布包

1. 安装 [Microsoft .NET 10 Desktop Runtime（x64）](https://dotnet.microsoft.com/en-us/download/dotnet/10.0)。
2. 解压所选版本的 `SubtitleForge-vX.Y-win-x64.zip`。可执行文件和 `runtimes` 目录应在同一层。
3. 需要语音识别时，将 `KoeCue-SpeechRuntime-win-x64.zip` 解压到同一目录，把它的 `SpeechRuntime` 目录与发布包的同名目录合并，保留发布包自带的 `recognize.py`。
4. 按所需功能放置模型，再运行 `SubtitleForge.exe`。

## 模型文件

| 功能 | 下载来源 | 放置位置 |
| --- | --- | --- |
| 日语语音识别 | [Systran faster-whisper-small](https://huggingface.co/Systran/faster-whisper-small/tree/main) 的 `config.json`、`model.bin`、`tokenizer.json` 和 `vocabulary.txt` | `Models/faster-whisper-small/` |
| 日语字幕翻译 | [腾讯 Hy-MT3 1.8B GGUF](https://huggingface.co/tencent/Hy-MT3-1.8B-GGUF/tree/main) 的 `Hy-MT3-1.8B-Q4_K_M.gguf` | `Models/Hy-MT3-1.8B-Q4_K_M.gguf` |

完整布局如下。

```text
SubtitleForge.exe
runtimes/win-x64/
SpeechRuntime/python.exe
SpeechRuntime/recognize.py
Models/Hy-MT3-1.8B-Q4_K_M.gguf
Models/faster-whisper-small/config.json
Models/faster-whisper-small/model.bin
Models/faster-whisper-small/tokenizer.json
Models/faster-whisper-small/vocabulary.txt
Licenses/
```

只做字幕导入、手工校对和导出时，可直接使用桌面程序。配置好所需模型后，识别和翻译在本机运行。
