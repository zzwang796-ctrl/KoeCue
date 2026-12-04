# 作品库收藏星标

## 实现

- 项目封面模板读取现有的 `ProjectCardInfo.IsFavorite`。已收藏时在左上角显示黄色实心星，深色半透明底让图标在浅色或复杂封面上也清晰。切换收藏后由现有的 `RefreshLibrary()` 刷新卡片。[封面模板](../../src/SubtitleForge-Revision/WorkspaceTheme.xaml)
- 系列项目的集数标签原本也在左上角。项目已收藏时将集数标签移到星标右侧，避免重叠。[项目卡片](../../src/SubtitleForge-Revision/MainWindow.xaml)

## 验证

- 新增界面检查在修改前因找不到星标而失败。修改后工作区 QA 全部通过，覆盖收藏后显示、取消收藏后隐藏、已保存收藏的系列项目显示，以及星标与集数标签互不重叠。[工作区 QA](../../src/SubtitleForge-Workspace-QA/Program.cs)
- 检查生成的 `work/KoeCue-FavoriteStar-QA/SeriesCover.png`，确认系列内星标位置、颜色和集数标签间距。
- Windows x64 单文件发布成功。启动检查读到窗口标题 `KoeCue`，工作区根目录的 `KoeCue.exe` 与发布产物的 SHA-256 一致。

```powershell
$env:DOTNET_CLI_HOME = Join-Path $PWD 'work/dotnet'
$env:NUGET_PACKAGES = Join-Path $PWD 'work/translation-packages'
$dotnet = 'work/dotnet10/dotnet.exe'
$feeds = @('--source', "$PWD/work/wpfui-packages", '--source', "$PWD/work/TranslationCuda-Feed")
$qa = 'work/SubtitleForge-Workspace-QA'

& $dotnet build "$qa/SubtitleForge-Workspace-QA.csproj" @feeds -p:NuGetAudit=false -v quiet
& $dotnet "$qa/bin/Debug/net10.0-windows/SubtitleForge-Workspace-QA.dll" "$qa/results" 'work/KoeCue-FavoriteStar-QA'
& $dotnet publish work/SubtitleForge-Revision/SubtitleForge-Desktop.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:EnableSingleFileAnalyzer=false -p:DebugType=None -p:NuGetAudit=false @feeds -o work/KoeCue-FavoriteStar-Release
```
