using System.IO;
using GameLauncher.Models;
using Microsoft.Win32;

namespace GameLauncher.Services;

/// <summary>从 Windows“卸载程序”注册表项中发现独立安装的游戏。</summary>
public static class RegistryScanner
{
    private static readonly string[] UninstallRoots =
    {
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
        @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"
    };

    private static readonly string[] ExcludedWords =
    {
        "microsoft", "visual c++", "redistributable", "update", "runtime", "sdk", "driver",
        "directx", ".net", "office", "adobe", "java", "python", "node.js", "git", "toolkit",
        "service", "component", "antivirus", "security", "defender", "game bar", "gameinput",
        "xbox", "launcher", "server", "agent", "myasus", "armoury", "vantage", "control center",
        "synaptics", "realtek", "nvidia", "intel", "amd ", "utility", "manager", "browser",
        "store", "discord", "spotify", "teams", "zoom", "wallpaper engine", "steam", "steamvr",
        "微信", "qq", "钉钉", "输入法", "压缩", "驱动", "运行库",
        "百度", "网盘", "剪映", "必剪", "直播姬", "哔哩哔哩", "bilibili", "腾讯视频", "腾讯会议",
        "qq音乐", "网易云音乐", "wps", "winrar", "7-zip", "cpu-z", "gpu-z", "furmark", "aida64",
        "navicat", "pycharm", "webstorm", "vscode", "visual studio", "cherry studio", "clash",
        "obsidian", "typora", "直播", "音乐", "wegame", "ubisoft"
    };

    public static List<GameEntry> Scan()
    {
        var games = new List<GameEntry>();

        foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            foreach (var rootPath in UninstallRoots)
            {
                using var root = hive.OpenSubKey(rootPath);
                if (root is null) continue;

                foreach (var subName in root.GetSubKeyNames())
                {
                    try
                    {
                        using var sub = root.OpenSubKey(subName);
                        if (sub is null) continue;

                        var title = (sub.GetValue("DisplayName") as string)?.Trim();
                        if (string.IsNullOrWhiteSpace(title)) continue;
                        if (IsExcludedName(title)) continue;

                        var installLocation = (sub.GetValue("InstallLocation") as string)?.Trim().Trim('"');
                        var displayIcon = sub.GetValue("DisplayIcon") as string;

                        var exe = ResolveExe(displayIcon, installLocation, title);
                        if (exe is null) continue;

                        var dir = Path.GetDirectoryName(exe);
                        if (string.IsNullOrEmpty(dir)) continue;

                        if (!GameHeuristics.LooksLikeGameTitle(title) &&
                            !GameHeuristics.HasGameSignals(dir) &&
                            !GameHeuristics.IsInGameRoot(dir))
                            continue;

                        games.Add(new GameEntry
                        {
                            Title = title,
                            Source = "本地程序",
                            InstallPath = dir,
                            LaunchTarget = exe,
                            ExePath = exe
                        });
                    }
                    catch
                    {
                        // 单个注册表项异常时继续。
                    }
                }
            }
        }

        return games;
    }

    private static string? ResolveExe(string? displayIcon, string? installLocation, string title)
    {
        var fromIcon = TryExeFromIcon(displayIcon);
        if (fromIcon is not null) return fromIcon;

        if (!string.IsNullOrWhiteSpace(installLocation) && Directory.Exists(installLocation))
            return ExeLocator.FindMainExe(installLocation, title);

        return null;
    }

    private static string? TryExeFromIcon(string? displayIcon)
    {
        if (string.IsNullOrWhiteSpace(displayIcon)) return null;

        try
        {
            var value = Environment.ExpandEnvironmentVariables(displayIcon.Trim().Trim('"'));
            var index = value.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (index <= 0) return null;

            var path = value[..(index + 4)];
            return File.Exists(path) ? path : null;
        }
        catch
        {
            return null;
        }
    }

    private static bool IsExcludedName(string title)
    {
        var lower = title.ToLowerInvariant();
        return ExcludedWords.Any(w => lower.Contains(w, StringComparison.Ordinal));
    }
}
