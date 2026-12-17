# 游戏启动器

一个纯本地的 Windows 游戏启动器，不需要 Steam 商店/社区。自动收集本机游戏，特别是那些没有 Steam 清单、直接放在磁盘上的“散装游戏”。

![界面截图](docs/screenshot.png)

## 功能

- **自动收集游戏**
  - 解析 Steam 库：`libraryfolders.vdf` + `appmanifest_*.acf`
  - 读取 Windows“卸载程序”注册表项
  - 扫描磁盘上的游戏目录（识别 Unity、Unreal、GameMaker、RPG Maker、Ren'Py、Steamworks 等特征）
  - 扫描游戏合集目录根部的散装 exe（例如 `H:\all game\xxx.exe`）
- **图标**：自动从 exe 提取
- **封面（可选）**：配置 SteamGridDB API Key 后给本地游戏匹配竖版封面；Steam 游戏自动使用 Steam 官方封面
- **使用**：搜索、双击启动、打开所在文件夹、移出列表、恢复隐藏项、手动添加 exe
- **扫描缓存**：扫描结果保存为 `scan-cache.json`，下次启动直接读取，不再重新扫描；点“重新扫描”才会刷新。缓存只保存游戏名和路径，不保存图片，文件通常只有几 KB
- **数据位置**：`%LocalAppData%\GameLauncher`，包含设置、手动添加项、隐藏项和扫描缓存

## 运行

需要 **.NET 7 Desktop Runtime**（当前电脑已经安装；换到别的电脑时需要先安装 .NET 7 Desktop Runtime，见下方“构建”）。

直接双击：

```
publish\GameLauncher.exe
```

也可以从源码运行：

```
dotnet run --project GameLauncher.csproj
```

首次启动会自动扫描并生成缓存；以后启动直接读取缓存。如果某个游戏没有被发现，点左下角 **＋ 添加 exe** 手动添加，或点 **重新扫描** 刷新列表。

## SteamGridDB（可选）

1. 打开 https://www.steamgriddb.com/profile/preferences/api 免费申请 API Key
2. 打开启动器右下角 **设置**，粘贴 Key 并保存
3. 之后选中本地游戏时会自动匹配在线封面

不填 Key 也能正常启动游戏，只是本地游戏不显示在线封面。Key 会以明文保存在本地 `settings.json` 中，请不要把该文件发给别人。

## 误报 / 漏报

游戏识别使用启发式规则，不能保证 100% 准确：

- 误收进来的程序：选中后点 **移出列表**，之后可在 **设置 → 恢复隐藏项** 中恢复
- 没扫到的游戏：点 **＋ 添加 exe**，选择它的主程序即可
- 所有手动添加项和隐藏项都会持久化，下次启动仍然生效

## 构建

需要 .NET 7 SDK：

```
dotnet build -c Release
dotnet publish -c Release -o publish
```

## 已知限制

- 只扫描固定磁盘/可移动磁盘，以及桌面、文档、下载目录；不扫描网络驱动器
- 普通目录最多向下 4 层；识别为游戏库的目录（Games、SteamLibrary、WeGameApps、XboxGames 等）会额外深入约 6 层
- 不解析 Epic/GOG 等平台清单，也不支持模拟器 ROM；但常规安装的游戏通常能通过文件特征或目录规则发现
- 安装不完整、只剩存档或补丁的目录通常不会被当作可启动游戏；少数只带有启动器/补丁 exe 的目录仍可能出现在列表中，可手动移出
- 通过第三方平台启动的游戏会启动对应平台客户端（例如英雄联盟通过 Riot Client）
- 在线封面匹配不保证准确；匹配失败会回退到 exe 图标
- 需要登录/DRM 的游戏由平台自身处理

## 隐私

- 所有游戏列表、设置、扫描缓存都只保存在本地
- 扫描缓存只保存游戏名称和路径，不保存图标或封面图片
- 联网只用于：Steam 游戏封面下载；以及配置 API Key 后查询 SteamGridDB
- 个人使用下载的封面素材请遵守相应版权

## 代码结构

| 文件 | 作用 |
|---|---|
| `Models/ScanCache.cs` | 扫描缓存的数据结构（只保存名称和路径） |
| `Services/AppPaths.cs` | 数据目录，以及设置、手动项、隐藏项、扫描缓存的读写 |
| `Services/GameScanner.cs` | 扫描调度、去重、深度控制 |
| `Services/GameHeuristics.cs` | 游戏特征与命名规则 |
| `Services/SteamScanner.cs` | Steam 库扫描 |
| `Services/RegistryScanner.cs` | 注册表中的独立安装游戏 |
| `Services/ExeLocator.cs` | 从目录中挑主 exe |
| `Services/IconService.cs` | 提取 exe 图标 |
| `Services/ArtworkService.cs` | 封面缓存与加载 |
| `Services/SteamGridDbService.cs` | SteamGridDB 客户端 |
| `MainWindow.xaml(.cs)` | 主界面与启动逻辑 |
| `SettingsWindow.xaml(.cs)` | 设置窗口 |

## 备注

如果你希望进一步调整：

- 希望把某些平台/目录也纳入扫描：可以在 `GameHeuristics.cs` 的 `GameRootNames` 里加目录名
- 某个游戏总是被误识别：可以先点“移出列表”，或者把它的目录/文件名加到排除规则
- 想换成更宽的扫描范围：调整 `GameScanner.cs` 里的 `GetScanRoots` 和深度参数
