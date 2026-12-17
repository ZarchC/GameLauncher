using System.IO;
using System.Text.RegularExpressions;

namespace GameLauncher.Services;

/// <summary>判断一个目录/名称是否像游戏。只使用较可靠的特征，尽量不把普通软件误收进来。</summary>
public static class GameHeuristics
{
    private static readonly Regex GameWordRegex =
        new(@"(?i)(?:^|[^a-z])(?:game|games)(?:[^a-z]|$)|游戏", RegexOptions.Compiled);

    // 这些文件几乎只会出现在游戏里。Chromium 应用常见的 d3dcompiler、xinput 等已移除，避免误报。
    private static readonly HashSet<string> StrongFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "steam_api.dll", "steam_api64.dll", "steam_appid.txt",
        "unityplayer.dll", "gameassembly.dll",
        "package.nw", "data.win", "rpg_rt.ini"
    };

    private static readonly string[] StrongPrefixes = { "rgss" };
    private static readonly string[] StrongExtensions = { ".rgss3a", ".rgss2a", ".rgssad", ".pck" };

    // 只有这些目录名才被视为“游戏库根目录”，避免路径里随便出现“游戏”二字就误判。
    private static readonly HashSet<string> GameRootNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "games", "game", "all game", "all games", "游戏", "游戏库", "游戏合集", "我的游戏", "游戏之家",
        "my games", "pc games", "games collection", "game library",
        "steamlibrary", "steamapps", "gog games", "epic games", "itch games", "wegameapps", "xboxgames",
        "roms", "roms games"
    };

    private static readonly HashSet<string> CollectionDirNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "games", "all game", "all games", "游戏", "游戏库", "游戏合集", "我的游戏", "游戏之家",
        "my games", "pc games", "games collection", "game library",
        "steamlibrary", "steamapps", "gog games", "epic games", "itch games", "roms", "roms games"
    };

    private static readonly HashSet<string> KnownNonGameTitles = new(StringComparer.OrdinalIgnoreCase)
    {
        "Steamworks Common Redistributables", "Steamworks Shared", "SteamVR",
        "OBS Studio", "Wallpaper Engine", "Lossless Scaling", "Blender", "Godot Engine"
    };

    public static bool LooksLikeGameTitle(string? title)
    {
        if (string.IsNullOrWhiteSpace(title)) return false;
        return GameWordRegex.IsMatch(title);
    }

    public static bool IsKnownNonGame(string? title)
    {
        if (string.IsNullOrWhiteSpace(title)) return false;
        var trimmed = title.Trim();
        if (KnownNonGameTitles.Contains(trimmed)) return true;

        var lower = trimmed.ToLowerInvariant();
        return lower.Contains("redistributable") ||
               lower.Contains("steam linux runtime") ||
               lower.StartsWith("steamworks ") ||
               lower.StartsWith("steamvr") ||
               lower.Contains("benchmark tool");
    }

    public static bool IsCollectionDirName(string? name)
        => !string.IsNullOrWhiteSpace(name) && CollectionDirNames.Contains(name.Trim());

    /// <summary>Games、SteamLibrary、WeGameApps 等游戏库根目录，扫描时可以多深入几层。</summary>
    public static bool IsGameLibraryRoot(string? name)
        => !string.IsNullOrWhiteSpace(name) && GameRootNames.Contains(name.Trim());

    /// <summary>例如 MyGame、Game、游戏——用于判断叶子目录名本身是否像游戏目录。</summary>
    public static bool LooksLikeGameFolderName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        if (name.Contains("游戏", StringComparison.Ordinal)) return true;

        var normalized = new string(name.Where(char.IsLetterOrDigit).ToArray());
        return normalized.EndsWith("game", StringComparison.OrdinalIgnoreCase) ||
               normalized.EndsWith("games", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>路径中是否包含 Games、游戏、SteamLibrary 等明确的游戏库目录。</summary>
    public static bool IsInGameRoot(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        try
        {
            foreach (var seg in path.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (GameRootNames.Contains(seg.Trim())) return true;
            }
        }
        catch
        {
            // 忽略异常路径。
        }
        return false;
    }

    public static bool HasGameSignals(string dir)
    {
        if (!Directory.Exists(dir)) return false;
        if (HasStrongFileSignals(dir)) return true;

        try
        {
            foreach (var sub in Directory.EnumerateDirectories(dir))
            {
                var name = Path.GetFileName(sub);
                // Unity 的目录名是 GameName_Data（大写 D）。这里必须区分大小写，否则 cms_data、pydoc_data 等会误报。
                if (name.EndsWith("_Data", StringComparison.Ordinal)) return true;
            }
        }
        catch
        {
            // 忽略无法读取的目录。
        }

        return HasStrongDirectorySignals(dir) || HasGameStructureSignals(dir);
    }

    public static bool HasStrongDirectorySignals(string dir)
    {
        if (!Directory.Exists(dir)) return false;

        try
        {
            foreach (var sub in Directory.EnumerateDirectories(dir))
            {
                var name = Path.GetFileName(sub);
                if (name.Equals("_retail_", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("_ptr_", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("steam_settings", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("steamworks", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("renpy", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }
        catch
        {
            // 忽略无法读取的目录。
        }

        return false;
    }

    /// <summary>只检查顶层文件，用于“没有顶层 exe、但可能有嵌套主程序”的情况。</summary>
    public static bool HasStrongFileSignals(string dir)
    {
        if (!Directory.Exists(dir)) return false;

        try
        {
            foreach (var file in Directory.EnumerateFiles(dir))
            {
                var fileName = Path.GetFileName(file);
                if (StrongFiles.Contains(fileName)) return true;

                var lower = fileName.ToLowerInvariant();
                if (StrongPrefixes.Any(p => lower.StartsWith(p, StringComparison.Ordinal))) return true;
                if (StrongExtensions.Contains(Path.GetExtension(lower))) return true;
            }
        }
        catch
        {
            // 忽略无法读取的目录。
        }

        return false;
    }

    /// <summary>Unreal 等引擎的目录结构，可在没有顶层 exe 时作为强特征。</summary>
    public static bool HasGameStructureSignals(string dir)
    {
        if (!Directory.Exists(dir)) return false;

        try
        {
            if (Directory.Exists(Path.Combine(dir, "Binaries")) &&
                (Directory.Exists(Path.Combine(dir, "Content")) ||
                 Directory.Exists(Path.Combine(dir, "Engine"))))
                return true;

            if (Directory.Exists(Path.Combine(dir, "Content", "Paks"))) return true;
        }
        catch
        {
            // 忽略无法读取的目录。
        }

        return false;
    }
}
