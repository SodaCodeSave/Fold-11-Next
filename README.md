# Fold 11 Next

现代 Fluent Design 风格的 Windows 文件夹图标批量定制工具。基于原生 **C# / WinUI 3（Windows App SDK 1.8）** 开发，采用 Mica 云母背景、自定义标题栏与 NavigationView，图标源来自社区开源图标库 **Folder11**。

![Release](https://github.com/SodaCodeSave/Fold-11-Next/actions/workflows/release.yml/badge.svg)
![Platform](https://img.shields.io/badge/platform-Windows%2010%2F11%20x64-blue)
![.NET](https://img.shields.io/badge/.NET-8.0-512BD4)

## 界面预览

| 文件夹工作台（变体切换 / 配色染色） | 图标库（变体合并叠放展示） |
| :---: | :---: |
| ![文件夹工作台](docs/screenshots/workspace.png) | ![图标库](docs/screenshots/library.png) |

## 下载安装

前往 [Releases](https://github.com/SodaCodeSave/Fold-11-Next/releases) 下载最新版本的 `Fold11Next-*-win-x64.zip`：

1. 自包含便携包，内置 .NET 8 与 Windows App SDK 运行时，**无需在电脑安装任何运行库**。
2. 解压到任意目录，双击 `Fold11Next.exe` 即可运行（支持 Windows 10 19041+ / Windows 11 x64）。
3. 首次修改文件夹图标前会自动备份原有的 `desktop.ini` 与文件夹属性。

## 功能特性

### 核心能力
- **拖入自动匹配**：将文件夹直接拖入窗口即可按名称自动匹配并更换图标，也可点击“一键自动匹配”批量处理。
- **丰富的图标源**：采用 Folder11 官方配套的 [`icon11-community/Folder-Ico`](https://github.com/icon11-community/Folder-Ico)（1982 个现成 `.ico` 图标），内置官方推荐规则与分类体系；网络下载默认直连 GitHub，可在「设置 → 网络与镜像源」填写自定义镜像模板（支持 `{url}` 占位符或纯前缀，如 `https://gh-proxy.com/{url}`）。
- **AI 智能选图标**：
  - 内置**本地语义引擎**（中英文同义词库 + 标签倒排索引 + 文件夹特征文件识别），离线零配置、毫秒级出结果。
  - 在“设置 → AI 智能选图标”中开启 OpenAI 兼容接口（DeepSeek / OpenAI / 本地 Ollama 等）并填入 API Key 后，切换为大模型批量语义精排，失败自动回退本地引擎。API Key 使用 Windows DPAPI 加密保存在本机。未配置大模型时界面自动隐藏 AI 按钮。
- **一键清空恢复默认**：移除自定义图标并还原首次修改前的原始 `desktop.ini` 与文件夹属性，自动刷新 Windows 资源管理器图标缓存。
- **本地缓存**：图标 `.ico` 与 128px PNG 缩略图永久保存在 `%LOCALAPPDATA%\Fold11Next`，重启秒加载。支持“预下载全部图标”（带进度与取消）和清理无用缓存。
- **子文件夹递归**：支持 0～20 层递归深度，修改后自动展开并匹配子文件夹。

### 变体、自定义与效率工具
- **变体合并与切换**：`music`、`music-1` 等变体在图标库合并为叠放卡片展示（1982 个图标合并为 1390 组），点击弹出变体选择窗；选中已设置图标的文件夹后，右侧详情栏可直接点击缩略图或用左右箭头切换变体。
- **本地自定义图标**：点击“本地图标”或直接把 `.ico` / `.png` / `.jpg` / `.bmp` 图片拖进窗口，自动生成多分辨率 `.ico` 并归入“自定义图标”分类，参与语义索引。
- **文件夹配色染色**：详情面板提供 8 种配色色板，基于 HSL 色相偏移保留明暗层次与黑白细节，一键为选中文件夹染色。
- **Ctrl+Z 撤销**：最多记录 25 步图标操作历史，随时按 `Ctrl+Z` 精确回到上一步状态（输入框内保留原生文字撤销）。另有“清空列表”按钮仅清空界面列表、不改动磁盘图标。

### 系统集成与自动化
- **资源管理器右键菜单**：在设置中开启后（写入 `HKCU`，无需管理员权限），在任意文件夹右键 → “显示更多选项”（或 `Shift+F10`）即可直接“按名称换图标”、“选择图标…”或“恢复默认图标”。
- **监控目录自动补图标**：添加常驻监控目录并开启开关后，新建子文件夹或重命名文件夹会自动按新名称匹配应用图标。
- **图标方案导出/导入**：将整套“路径 → 图标”映射导出为 JSON 文件（自定义与染色图标自动内嵌为 Base64），换机一键还原，导入操作同样支持 `Ctrl+Z` 撤销。

## 快捷键

| 快捷键 | 作用 |
| --- | --- |
| `Ctrl + K` | 聚焦顶部搜索框 |
| `Ctrl + Z` | 撤销上一次图标更改（输入框聚焦时撤销文字） |
| `Enter`（搜索框内） | 执行搜索 |

## 本地构建

需要安装 [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)（无需 Visual Studio）。

```powershell
dotnet restore Fold11Next.csproj
dotnet build Fold11Next.csproj -c Release -p:Platform=x64

# 发布自包含免安装目录
dotnet publish Fold11Next.csproj -c Release -r win-x64 -p:Platform=x64 `
  -p:SelfContained=true -p:WindowsAppSDKSelfContained=true `
  -o publish/Fold11Next
```

工程内已配置 MSBuild 发布目标，自动补齐 WinUI 自包含发布所需的 `.pri` 与 `.xbf` 文件。

## 数据目录

所有用户数据均保存在 `%LOCALAPPDATA%\Fold11Next\` 下：

- `Icons/`：下载及生成的 `.ico` 文件与自定义图标清单
- `Thumbs/`：128×128 PNG 缩略图缓存
- `settings.json` / `session.json`：应用设置、递归深度、LLM 配置（密钥已加密）与会话状态
- `Backups/`：首次修改文件夹前备份的原始 `desktop.ini` 与属性信息

## 致谢与版权说明

- 图标数据与图标文件来自开源社区仓库 [icon11-community/Folder11](https://github.com/icon11-community/Folder11) 与 [icon11-community/Folder-Ico](https://github.com/icon11-community/Folder-Ico)，各图标版权归对应贡献作者所有。
- 名称推荐规则与分类元数据参考自 Fold11 应用内置元数据。本项目为独立开发的第三方工具，与 Fold11 原作者无隶属关系。
