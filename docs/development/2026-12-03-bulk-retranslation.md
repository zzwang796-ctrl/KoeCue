# 全部字幕重译

## 实现

- 制作页只要有可译原文就会提供翻译入口。已有的译文全部填满时，按钮显示「全部重译」，确认窗口默认聚焦「取消」。当项目只有部分字幕缺译时，同一个按钮提供「补译缺译」与「全部重译」，默认选择补译。[翻译入口](../../src/SubtitleForge-Revision/MainWindow.Translation.cs) · [确认窗口](../../src/SubtitleForge-Revision/MainWindow.Dialogs.cs)
- 两种选择共用原有分批推理、设备设置和 ASMR 上下文。补译处理缺译行。全部重译包含每一条有原文的字幕，写回时只替换校验通过且当前译文仍与任务快照一致的行。原文和时间码保持原值。任务失败、停止或用户继续编辑时，未写回的行保留当前译文。[写回校验](../../src/SubtitleForge-Revision/LocalSubtitleTranslator.cs)

## 问题与验证

- 新增界面检查先复现已有译文的项目无法启动整批翻译。共享确认窗口添加可选按钮文字后，更新了直接用反射调用该方法的既有 QA 参数。
- 工作区 QA 通过全译项目按钮启用、确认窗口默认取消及关闭确认后保持字幕数据的检查。
- 使用本地混元模型完成同一份五行 SRT 的补译和全部重译。补译保留原有人工译文，全部重译生成五条结果并替换原人工译文，原文和时间码一致。写回检查也验证空结果和过期结果不会覆盖当前译文。
- ASMR 实际模型检查通过，原有跨行衔接和否定语义检查继续有效。Windows x64 单文件发布成功，并完成新版 `KoeCue.exe` 启动与哈希校验。

```powershell
$env:DOTNET_CLI_HOME = Join-Path $PWD 'work/dotnet'
$env:NUGET_PACKAGES = Join-Path $PWD 'work/translation-packages'
$dotnet = 'work/dotnet10/dotnet.exe'
$feeds = @('--source', "$PWD/work/wpfui-packages", '--source', "$PWD/work/TranslationCuda-Feed")
$workspace = 'work/SubtitleForge-Workspace-QA'
$srt = 'work/SubtitleForge-Revision-SRT-QA'
$model = 'Models/Hy-MT3-1.8B-Q4_K_M.gguf'

& $dotnet build "$workspace/SubtitleForge-Workspace-QA.csproj" @feeds -p:NuGetAudit=false
& $dotnet "$workspace/bin/Debug/net10.0-windows/SubtitleForge-Workspace-QA.dll" "$workspace/results"
& $dotnet build "$srt/SubtitleForge-Revision-SRT-QA.csproj" @feeds -p:NuGetAudit=false
& $dotnet "$srt/bin/Debug/net10.0-windows/SubtitleForge-Revision-SRT-QA.dll" $model 'work/KoeCue-BulkRetranslation-QA'
& $dotnet "$srt/bin/Debug/net10.0-windows/SubtitleForge-Revision-SRT-QA.dll" $model 'work/KoeCue-BulkRetranslation-QA-ASMR' asmr
& $dotnet publish work/SubtitleForge-Revision/SubtitleForge-Desktop.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:EnableSingleFileAnalyzer=false -p:DebugType=None -p:NuGetAudit=false @feeds -o work/KoeCue-BulkRetranslation-Release
```
