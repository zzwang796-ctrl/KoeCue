# 桌面版更名为 KoeCue

## 实现

- 窗口标题、标题栏、侧栏、项目文件对话框和空作品库提示统一显示 KoeCue。无视频时，导出字幕的默认文件名也采用 KoeCue。[主界面](../../src/SubtitleForge-Revision/MainWindow.xaml) · [项目操作](../../src/SubtitleForge-Revision/MainWindow.Project.cs) · [作品库](../../src/SubtitleForge-Revision/MainWindow.Workspace.cs)
- 将程序集名称改为 `KoeCue`，由 .NET 生成 `KoeCue.exe` 和对应的 Windows 产品信息。工作区配置路径、默认项目目录和 `.subtitleforge.json` 项目格式沿用现有值。[构建项目](../../src/SubtitleForge-Revision/SubtitleForge-Desktop.csproj)
- 标题栏和侧栏图标原先通过包含旧程序集名称的 WPF 资源路径加载。改用同一程序集内的相对资源路径，并在作品库预览中确认两个图标都可以显示。

## 验证

新增的工作区 QA 检查在更名前因旧标题失败。更名后，窗口标题、标题栏和侧栏检查通过，已有项目可打开，系列、收藏和设备设置可恢复。发布后的 `KoeCue.exe` 已启动验证，Windows 窗口标题、产品名和文件描述均为 KoeCue。

以下命令从本机工作区根目录运行。

```powershell
$env:DOTNET_CLI_HOME = Join-Path $PWD 'work/dotnet'
$env:NUGET_PACKAGES = Join-Path $PWD 'work/translation-packages'
$dotnet = 'work/dotnet10/dotnet.exe'
$qa = 'work/SubtitleForge-Workspace-QA'
$feeds = @('--source', "$PWD/work/wpfui-packages", '--source', "$PWD/work/TranslationCuda-Feed")

& $dotnet build "$qa/SubtitleForge-Workspace-QA.csproj" @feeds -p:NuGetAudit=false
& $dotnet "$qa/bin/Debug/net10.0-windows/SubtitleForge-Workspace-QA.dll" "$qa/results" 'work/KoeCue-Branding-QA'
& $dotnet publish work/SubtitleForge-Revision/SubtitleForge-Desktop.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:EnableSingleFileAnalyzer=false -p:DebugType=None -p:NuGetAudit=false @feeds -o work/KoeCue-v0.8-Release
(Get-Item KoeCue.exe).VersionInfo | Select-Object ProductName, FileDescription
```
