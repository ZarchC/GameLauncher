using System.Diagnostics;
using System.IO;
using GameLauncher.Models;

namespace GameLauncher.Services;

public sealed class ScanResult
{
    public List<GameEntry> Games { get; } = new();
    public bool Truncated { get; set; }
    public int DirectoriesScanned { get; set; }
}

/// <summary>汇总 Steam、注册表和磁盘扫描的结果。</summary>
public sealed class GameScanner
{
    private const int MaxDirectories = 60000;

    private static readonly HashSet<string> SkippedDirNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "windows", "programdata", "$recycle.bin", "system volume information", "windowsapps", "appdata",
        "node_modules", ".git", ".vs", "__pycache__", "temp", "tmp", "cache", "logs", "common files",
        "package cache", "installer", "recovery", "perflogs", "msocache", "winsxs", "windows defender",
        "drivers", "packages", "launcher", "epicgameslauncher", "wegame",
        // 开发引擎/制作工具目录，避免把工具本身当成游戏。
        "gamelancher", "unity", "unity hub", "godot", "unreal engine", "gamemaker", "rpg_making",
        "shared", "plugin", "plugins",
        // 安装器/运行库/平台客户端组件。
        "__installer", "redist", "_commonredist", "common_apps", "5eclient", "xlgame"
    };

    private static readonly string[] SkippedDirContains =
    {
        "rpg制作大师", "rpg maker", "unreal engine", "gamemaker", "game launcher"
    };

    private static readonly HashSet<string> GenericDirNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "bin", "binaries", "win64", "win32", "x64", "x86", "x86_64", "data", "content", "build",
        "release", "debug", "client", "engine", "system", "portal", "directlaunch",
        "game", "games", "all game", "all games", "游戏", "游戏库", "游戏合集", "我的游戏", "游戏之家",
        "games collection", "steamlibrary", "steamapps", "common", "gog games", "epic games",
        "itch games", "roms", "wegameapps", "xboxgames"
    };

    public ScanResult Scan(IProgress<string>? progress, CancellationToken ct)
    {
        var result = new ScanResult();
        var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var steamTitles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var steamRoots = new List<string>();

        void Add(GameEntry game)
        {
            if (GameHeuristics.IsKnownNonGame(game.Title)) return;
            if (!game.IsSteam && IsUnderSteamRoot(game.ExePath, steamRoots)) return;
            if (seenKeys.Add(game.Key)) result.Games.Add(game);
        }

        progress?.Report("正在读取 Steam 游戏库…");
        foreach (var game in SteamScanner.Scan())
        {
            steamTitles.Add(game.Title);
            if (!string.IsNullOrWhiteSpace(game.InstallPath)) steamRoots.Add(NormalizePath(game.InstallPath));
            Add(game);
        }

        ct.ThrowIfCancellationRequested();
        progress?.Report("正在读取已安装程序…");
        foreach (var game in RegistryScanner.Scan())
        {
            if (steamTitles.Contains(game.Title)) continue;
            Add(game);
        }

        ct.ThrowIfCancellationRequested();
        progress?.Report("正在扫描磁盘上的游戏目录…");

        var stack = new Stack<(string Dir, int Remaining)>();
        foreach (var (root, maxDepth) in GetScanRoots())
        {
            stack.Clear();
            stack.Push((root, maxDepth));

            while (stack.Count > 0)
            {
                ct.ThrowIfCancellationRequested();
                var (dir, remaining) = stack.Pop();

                if (result.DirectoriesScanned >= MaxDirectories)
                {
                    result.Truncated = true;
                    break;
                }
                result.DirectoriesScanned++;

                if (result.DirectoriesScanned % 400 == 0)
                    progress?.Report($"正在扫描磁盘…（已检查 {result.DirectoriesScanned} 个文件夹，找到 {result.Games.Count} 个）");

                var dirName = LeafName(dir);
                if (dirName.Length > 0 && IsSkippedDir(dirName)) continue;

                var found = TryCreateGamesAt(dir);
                foreach (var game in found) Add(game);

                // 已经识别为单个游戏目录时不再向下扫描，避免把引擎子目录重复识别成多个游戏。
                // 但 Games/SteamLibrary 之类的“合集目录”即使有散装 exe 也要继续向下扫描。
                var isCollection = dirName.Length > 0 && GameHeuristics.IsCollectionDirName(dirName);
                if (found.Count > 0 && !isCollection) continue;

                // 游戏库根目录下允许再深入约 6 层，覆盖 bin\x64、Binaries\Win64 这类嵌套结构。
                var childRemaining = remaining - 1;
                if (dirName.Length > 0 && GameHeuristics.IsGameLibraryRoot(dirName))
                    childRemaining = Math.Max(childRemaining, 6);

                if (childRemaining < 0) continue;

                foreach (var sub in SafeSubDirectories(dir))
                {
                    var name = Path.GetFileName(sub);
                    if (IsSkippedDir(name)) continue;
                    stack.Push((sub, childRemaining));
                }
            }

            if (result.Truncated) break;
        }

        return result;
    }

    private static List<GameEntry> TryCreateGamesAt(string dir)
    {
        var games = new List<GameEntry>();
        if (IsDriveRoot(dir)) return games;

        List<string> topExes;
        try
        {
            topExes = Directory.EnumerateFiles(dir, "*.exe", SearchOption.TopDirectoryOnly).ToList();
        }
        catch
        {
            return games;
        }

        var dirName = LeafName(dir);

        if (GameHeuristics.IsCollectionDirName(dirName))
        {
            // 合集目录根部的散装 exe 各自算一个游戏；同时调用方会继续向下扫描子目录。
            foreach (var exe in topExes)
            {
                var name = Path.GetFileNameWithoutExtension(exe);
                if (ExeLocator.IsBadExeName(name)) continue;
                games.Add(CreateLooseGame(exe));
            }
            return games;
        }

        var inGameRoot = GameHeuristics.IsInGameRoot(dir);
        var folderLooksLikeGame = GameHeuristics.LooksLikeGameFolderName(dirName);
        var hasSignals = GameHeuristics.HasGameSignals(dir);

        if (topExes.Count > 0)
        {
            if (!inGameRoot && !folderLooksLikeGame && !hasSignals) return games;
        }
        else
        {
            // 没有顶层 exe 时，只接受顶层强文件/强目录特征或 Unreal 之类的引擎结构。
            if (!GameHeuristics.HasStrongFileSignals(dir) &&
                !GameHeuristics.HasStrongDirectorySignals(dir) &&
                !GameHeuristics.HasGameStructureSignals(dir))
                return games;
        }

        var title = TitleFromDir(dir);
        var mainExe = ExeLocator.FindMainExe(dir, title);
        if (mainExe is null) return games;

        games.Add(new GameEntry
        {
            Title = title,
            Source = "本地游戏",
            InstallPath = Path.GetDirectoryName(mainExe) ?? dir,
            LaunchTarget = mainExe,
            ExePath = mainExe
        });

        return games;
    }

    private static GameEntry CreateLooseGame(string exe)
    {
        return new GameEntry
        {
            Title = GetLooseTitle(exe),
            Source = "本地游戏",
            InstallPath = Path.GetDirectoryName(exe) ?? "",
            LaunchTarget = exe,
            ExePath = exe
        };
    }

    private static string GetLooseTitle(string exe)
    {
        try
        {
            var info = FileVersionInfo.GetVersionInfo(exe);
            var product = info.ProductName?.Trim();
            if (!string.IsNullOrWhiteSpace(product) && product.Length <= 60) return product;
        }
        catch
        {
            // 读取不到版本信息时使用文件名。
        }

        return Path.GetFileNameWithoutExtension(exe);
    }

    private static bool IsDriveRoot(string dir)
    {
        try
        {
            var root = Path.GetPathRoot(dir);
            if (string.IsNullOrEmpty(root)) return false;
            return string.Equals(
                root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static string NormalizePath(string path)
    {
        try
        {
            return Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
        catch
        {
            return path.Trim().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
    }

    private static bool IsUnderSteamRoot(string? exePath, List<string> steamRoots)
    {
        if (string.IsNullOrWhiteSpace(exePath) || steamRoots.Count == 0) return false;

        var full = NormalizePath(exePath);
        foreach (var root in steamRoots)
        {
            if (string.IsNullOrEmpty(root)) continue;
            if (full.Equals(root, StringComparison.OrdinalIgnoreCase)) return true;
            if (full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    private static bool IsSkippedDir(string name)
    {
        if (SkippedDirNames.Contains(name)) return true;
        var lower = name.ToLowerInvariant();
        return SkippedDirContains.Any(token => lower.Contains(token, StringComparison.Ordinal));
    }

    private static string LeafName(string dir)
        => Path.GetFileName(dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));

    private static string TitleFromDir(string dir)
    {
        try
        {
            var current = dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            for (var i = 0; i < 5; i++)
            {
                var name = Path.GetFileName(current);
                if (string.IsNullOrEmpty(name)) break;
                if (!GenericDirNames.Contains(name) && !name.EndsWith("_Data", StringComparison.Ordinal))
                    return name;

                var parent = Directory.GetParent(current)?.FullName;
                if (parent is null) break;
                current = parent;
            }

            var fallback = Path.GetFileName(dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            return string.IsNullOrWhiteSpace(fallback) ? "未命名游戏" : fallback;
        }
        catch
        {
            return "未命名游戏";
        }
    }

    private static IEnumerable<string> SafeSubDirectories(string dir)
    {
        string[] subDirs;
        try
        {
            subDirs = Directory.GetDirectories(dir);
        }
        catch
        {
            yield break;
        }

        foreach (var sub in subDirs)
        {
            FileAttributes attributes;
            try
            {
                attributes = File.GetAttributes(sub);
            }
            catch
            {
                continue;
            }

            if ((attributes & FileAttributes.ReparsePoint) != 0) continue;
            yield return sub;
        }
    }

    private static IEnumerable<(string Root, int MaxDepth)> GetScanRoots()
    {
        var yielded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var drive in DriveInfo.GetDrives())
        {
            string? root = null;
            try
            {
                if (drive.DriveType is not (DriveType.Fixed or DriveType.Removable) || !drive.IsReady) continue;
                root = drive.RootDirectory.FullName;
            }
            catch
            {
                // 个别驱动器无法访问时跳过。
            }

            if (root is not null && yielded.Add(root)) yield return (root, 4);
        }

        foreach (var folder in new[]
                 {
                     Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                     Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
                 })
        {
            if (!string.IsNullOrWhiteSpace(folder) && Directory.Exists(folder) && yielded.Add(folder))
                yield return (folder, 4);
        }

        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(profile))
        {
            var downloads = Path.Combine(profile, "Downloads");
            if (Directory.Exists(downloads) && yielded.Add(downloads)) yield return (downloads, 4);
        }
    }
}
