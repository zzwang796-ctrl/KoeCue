# 系列详情封面与玻璃控件

## 实现

- 系列卡片和详情背景共用首集封面取值。代码按现有集数顺序定位项目，再绑定项目的 `Cover`。已有的后台缩略图加载完成后，封面自动显示。搜索和状态筛选只影响项目列表。无封面时显示深蓝渐变。[封面取值与页面状态](../../src/SubtitleForge-Revision/MainWindow.Workspace.cs)
- 封面铺满系列详情的右侧内容区。背景在滚动区后方，顶部保留清晰图层，下方逐渐显示模糊图层，并叠加暗色渐变。系列名称和收录数量直接放在封面上，管理按钮靠右。长标题省略显示，悬停可查看全名。[页面布局](../../src/SubtitleForge-Revision/MainWindow.xaml)
- 系列详情中的按钮、搜索框、筛选器和项目卡片采用半透明底色和浅色边缘。主要操作使用蓝色玻璃，图层的透明度独立于文字。作品库首页继续使用原有主题。[控件样式](../../src/SubtitleForge-Revision/WorkspaceTheme.xaml)

## 问题与处理

- 原有封面在后台加载。如果进入详情时只读取一次位图，首集还在载入时会留下空白。详情绑定同一个项目对象的 `Cover` 属性，利用现有属性变更通知切换到真实封面。
- 背景由每个系列首集决定，明亮封面可能影响文字清晰度。顶部保留封面细节，下方加强暗色和模糊，控件的悬停和筛选焦点仍保留可辨识的底色。

## 验证

- 新增 QA 先因缺少系列背景控件而失败。实现后通过首集取图、异步加载更新、搜索及状态筛选、重新排序、返回作品库，以及旧系列操作的检查。
- 用真实视频缩略图渲染了封面详情，并检查了 `1140 × 680` 下的无图渐变、清晰缩略图、文字对比和玻璃边缘。长标题检查通过，右侧按钮保有空间，提示可读全名。
- Windows x64 单文件发布成功，确认发行文件包含当前构建的程序集，启动窗口显示 KoeCue。工作区根目录的 `KoeCue.exe` 与构建产物哈希一致。

```powershell
$env:DOTNET_CLI_HOME = Join-Path $PWD 'work/dotnet'
$env:NUGET_PACKAGES = Join-Path $PWD 'work/translation-packages'
$dotnet = 'work/dotnet10/dotnet.exe'
$qa = 'work/SubtitleForge-Workspace-QA'
$feeds = @('--source', "$PWD/work/wpfui-packages", '--source', "$PWD/work/TranslationCuda-Feed")

& $dotnet build "$qa/SubtitleForge-Workspace-QA.csproj" @feeds -p:NuGetAudit=false
& $dotnet "$qa/bin/Debug/net10.0-windows/SubtitleForge-Workspace-QA.dll" "$qa/results" 'work/KoeCue-SeriesGlass-QA' 'work/日语验证 车站.mp4'
& $dotnet publish work/SubtitleForge-Revision/SubtitleForge-Desktop.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:EnableSingleFileAnalyzer=false -p:DebugType=None -p:NuGetAudit=false @feeds -o work/KoeCue-SeriesGlass-Release
```

## 弱化控件轮廓

系列详情的亮边在封面背景上过于抢眼。界面改用半透明底色区分控件，按钮顶部采用低对比度渐变，搜索和筛选使用稍深的磨砂底。常态边框透明，以原有宽度为焦点环预留空间。项目缩略图上角改用圆角图像画刷，悬停时卡片整体轻微提亮。[样式实现](../../src/SubtitleForge-Revision/WorkspaceTheme.xaml)

工作区 QA 先在常态轮廓检查中复现亮边，修改后验证按钮、搜索框、筛选器和项目卡片边框透明，并确认键盘进入搜索框时可见浅蓝色焦点环。新版以 `KoeCue.exe` 启动成功，已核对发布文件哈希。

```powershell
& $dotnet "$qa/bin/Debug/net10.0-windows/SubtitleForge-Workspace-QA.dll" "$qa/results" 'work/KoeCue-SeriesSoftGlass-QA' 'work/日语验证 车站.mp4'
& $dotnet publish work/SubtitleForge-Revision/SubtitleForge-Desktop.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:EnableSingleFileAnalyzer=false -p:DebugType=None -p:NuGetAudit=false @feeds -o work/KoeCue-SeriesSoftGlass-Release
```

## 浅色磨砂配色

系列详情改用暖灰背景、浅色半透明控件和深色文字。「添加项目」用浅蓝色区分。无封面时显示暖灰渐变，载入封面后用浅色渐变罩住图像，上方透出更多颜色，下方过渡到浅灰。缺图占位和普通状态标签采用暖灰色。[背景图层](../../src/SubtitleForge-Revision/MainWindow.xaml) · [控件配色](../../src/SubtitleForge-Revision/WorkspaceTheme.xaml)

浅底令卡片原有的边框留位和内边距显出细白边。系列模式将两项设为零，封面圆角与卡片对齐，焦点环移到悬停反馈层，获得焦点时无需重新排版。

QA 先因原有深色配色失败，修改后通过浅色背景、深色标题、卡片收边和搜索框键盘焦点检查。已在有封面与无封面状态查看渲染结果。新版 `KoeCue.exe` 启动正常，与发布产物哈希一致。

```powershell
& $dotnet "$qa/bin/Debug/net10.0-windows/SubtitleForge-Workspace-QA.dll" "$qa/results" 'work/KoeCue-SeriesLightGlass-QA' 'work/日语验证 车站.mp4'
& $dotnet publish work/SubtitleForge-Revision/SubtitleForge-Desktop.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:EnableSingleFileAnalyzer=false -p:DebugType=None -p:NuGetAudit=false @feeds -o work/KoeCue-SeriesLightGlass-Release
```

## 清透玻璃与局部折射

- `SeriesGlass` 接收背景视觉和控件类别，在当前布局下计算控件在背景中的矩形位置。两张 `VisualBrush` 分别取样中心和有轻微偏移的边缘，再用遮罩融合。普通按钮轻染白色，主要操作染淡蓝，搜索和筛选增加白色覆盖以便阅读。[取样和动画](../../src/SubtitleForge-Revision/SeriesGlass.cs) · [控件样式](../../src/SubtitleForge-Revision/WorkspaceTheme.xaml)
- 高光沿控件上缘随指针移动，按下时短暂收紧。系列页操作从封面图层取样，卡片菜单从各自的缩略图取样。焦点边界沿用上版样式。[背景绑定](../../src/SubtitleForge-Revision/MainWindow.xaml)
- 原有高不透明度的白底会盖住封面颜色。局部取样保留圆角内的背景细节。滚动和调整窗口会改变控件的位置，取样矩形跟随布局变化。控件卸载时取消布局监听，减少后台处理。

QA 先因按钮没有局部取样画刷失败，修改后验证左右按钮取样坐标不同，搜索和筛选使用同一封面，滚动和缩放时位置正确更新。常态轮廓和搜索框键盘焦点检查继续通过，并渲染了彩色样图。新版 `KoeCue.exe` 已启动验证，安装文件与发布产物哈希一致。

```powershell
& $dotnet build "$qa/SubtitleForge-Workspace-QA.csproj" @feeds -p:NuGetAudit=false
& $dotnet "$qa/bin/Debug/net10.0-windows/SubtitleForge-Workspace-QA.dll" "$qa/results" 'work/KoeCue-SeriesLiquidGlass-QA'
& $dotnet publish work/SubtitleForge-Revision/SubtitleForge-Desktop.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:EnableSingleFileAnalyzer=false -p:DebugType=None -p:NuGetAudit=false @feeds -o work/KoeCue-SeriesLiquidGlass-Release
```

## 精简系列详情页头

- 进入系列时收起作品库首页标题、说明及「新建系列」「打开项目」「新建项目」工具栏。系列详情从「返回作品库」和系列名称开始，管理按钮继续操作当前系列。[页头](../../src/SubtitleForge-Revision/MainWindow.xaml)
- 详情默认只显示页头的收录总数。输入关键词或选择状态时，列表上方显示已匹配的项目数，返回首页时恢复原有作品库计数。[页面状态和计数](../../src/SubtitleForge-Revision/MainWindow.Workspace.cs)
- 初次测试进入系列时，搜索模板仍显示首页文案。将搜索框可访问名称与页面状态一起更新，并让占位提示绑定该名称，用同一个值驱动显示与朗读。[搜索控件模板](../../src/SubtitleForge-Revision/WorkspaceTheme.xaml)

工作区 QA 已通过系列页头收起、项目数量去重、系列搜索和状态筛选计数、返回首页恢复工具栏等检查。确认精简页头后，玻璃仍随滚动正确取样。新版 `KoeCue.exe` 已启动验证。

```powershell
& $dotnet build "$qa/SubtitleForge-Workspace-QA.csproj" @feeds -p:NuGetAudit=false
& $dotnet "$qa/bin/Debug/net10.0-windows/SubtitleForge-Workspace-QA.dll" "$qa/results" 'work/KoeCue-SeriesDetail-QA'
& $dotnet publish work/SubtitleForge-Revision/SubtitleForge-Desktop.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:EnableSingleFileAnalyzer=false -p:DebugType=None -p:NuGetAudit=false @feeds -o work/KoeCue-SeriesDetail-Release
```

## 系列页顶部透明化

系列封面原先从右侧滚动区域开始，标题栏和路径栏各自绘制浅色底。现在封面作为主窗口右列的背景，跨越标题栏与内容区。系列详情可见时，两条栏使用透明背景并收起路径栏底线。左上角沿用侧栏底色，窗口标题用浅色字。标题栏继续使用 WPF UI 原有控件与窗口消息处理。[窗口层级](../../src/SubtitleForge-Revision/MainWindow.xaml)

透明状态同时取决于作品库和系列详情的可见性。从系列直接切换到其他模块时，背景隐藏并恢复常规标题栏。系列按钮继续从同一封面图层按位置读取玻璃背景。

QA 等待窗口数据绑定完成后，验证两栏透明、路径栏底线消失以及封面从窗口顶端开始。返回作品库或直接切换到任务页时，标准顶部样式恢复。Windows 原生命中测试确认空白标题区域仍可拖动，最小化、最大化和恢复命令通过。已查看 `1140 × 680` 的系列界面渲染。

```powershell
& $dotnet build "$qa/SubtitleForge-Workspace-QA.csproj" @feeds -p:NuGetAudit=false
& $dotnet "$qa/bin/Debug/net10.0-windows/SubtitleForge-Workspace-QA.dll" "$qa/results" 'work/KoeCue-SeriesChrome-QA'
& $dotnet publish work/SubtitleForge-Revision/SubtitleForge-Desktop.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:EnableSingleFileAnalyzer=false -p:DebugType=None -p:NuGetAudit=false @feeds -o work/KoeCue-SeriesChrome-Release
```
