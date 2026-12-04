# 作品库右键菜单、收藏与删除

## 实现

- 作品卡片、首页「上次编辑」卡片和「⋯」共用 `LibraryProjectMenu`。右键菜单打开时从 `PlacementTarget` 获取当前作品。「⋯」打开时以按钮为定位目标，菜单关闭后清除临时定位，下一次右键由 WPF 重新定位。菜单保留加入或移动系列、编辑集数和移出系列。
- 收藏在 `workspace.json` 的 `FavoriteProjects` 中按项目路径保存，比较路径时忽略大小写。旧工作区缺少此字段时按空列表读取。收藏路径也参与作品库扫描，因此目录外的收藏仍可显示。「收藏项目」视图沿用搜索与状态筛选。
- 删除前显示项目名称、路径及文件影响，默认选中「取消」。确认后先删除 `.subtitleforge.json`，再清理最近项目、收藏、系列成员和导出关联，并解除任务历史中指向该项目的链接。已有备份、源视频和导出文件保留。删除当前编辑项目后清空编辑器并停止自动保存，避免关闭窗口时重建文件。作品正在加载或处理时，等操作结束后才能删除。

相关源码见 [MainWindow.xaml](../../src/SubtitleForge-Revision/MainWindow.xaml)、[MainWindow.Series.cs](../../src/SubtitleForge-Revision/MainWindow.Series.cs) 和 [MainWindow.Workspace.cs](../../src/SubtitleForge-Revision/MainWindow.Workspace.cs)。工作区的 `work/SubtitleForge-Revision` 与仓库的 `src/SubtitleForge-Revision` 均已同步这次改动。

## 遇到的问题

1. **切换收藏视图后，测试找不到卡片。** `Items.Count` 已更新，但 WPF 还没为新列表生成卡片。测试在遍历视觉树前调用 `window.UpdateLayout()`，再检查菜单状态和删除流程。
2. **发布时 NuGet 在线源无法访问。** 默认还原报 `NU1801`。最终用现有的 `work/translation-packages` 缓存，并指定 `work/wpfui-packages` 为本地源完成发布。`-p:EnableSingleFileAnalyzer=false` 和 `-p:NuGetAudit=false` 仅用于这次离线发布命令。

## 验证

[工作区 QA](../../src/SubtitleForge-Workspace-QA/Program.cs) 中的 `VerifyProjectActions` 先在改动前因缺少卡片菜单而失败，改动后通过。用临时项目验证了收藏重启恢复、取消收藏、删除确认的默认选项、取消后保留项目、确认后清理收藏和系列归属，以及关闭编辑器后项目文件不会被重新创建。原有系列、编辑器和任务历史检查也通过。

本地发布生成了 `SubtitleForge-v0.8-作品库.exe`，并验证程序可启动。该文件位于工作区根目录，可使用同级的模型和运行组件。

以下命令在本机工作区根目录复跑工作区 QA。

```powershell
$env:DOTNET_CLI_HOME = Join-Path $PWD 'work/dotnet'
$env:NUGET_PACKAGES = Join-Path $PWD 'work/translation-packages'
& work/dotnet10/dotnet.exe build work/SubtitleForge-Workspace-QA --no-restore
if ($LASTEXITCODE -ne 0) { throw '工作区 QA 构建失败' }
& work/dotnet10/dotnet.exe work/SubtitleForge-Workspace-QA/bin/Debug/net10.0-windows/SubtitleForge-Workspace-QA.dll (Join-Path ([IO.Path]::GetTempPath()) 'SubtitleForge-QA')
if ($LASTEXITCODE -ne 0) { throw '工作区 QA 未通过' }
```
