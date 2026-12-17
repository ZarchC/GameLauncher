using System.IO;
using System.Text;

namespace GameLauncher.Services;

/// <summary>在游戏目录中挑出最像“主程序”的 exe。</summary>
public static class ExeLocator
{
    private static readonly string[] BadTokens =
    {
        "unins", "uninstall", "setup", "install", "updat", "crash", "report", "redist",
        "dxsetup", "oalinst", "vcredist", "dotnet", "benchmark", "config", "settings",
        "easyanticheat", "battleye", "activation", "prereq", "helper", "repair", "cleanup",
        "vconsole", "pbsvc", "punkbuster", ".patch.", "patch.v", "trainer", "crack", "破解",
        "安装", "卸载", "修复", "配置", "设置", "更新", "工具", "辅助", "补丁", "汉化", "修改器", "mod盒子"
    };

    public static string? FindMainExe(string? dir, string? preferredName = null)
    {
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return null;

        var candidates = new List<(string Path, int Depth)>();
        var stack = new Stack<(string Dir, int Depth)>();
        stack.Push((dir, 0));

        while (stack.Count > 0 && candidates.Count < 600)
        {
            var (current, depth) = stack.Pop();
            try
            {
                foreach (var file in Directory.EnumerateFiles(current, "*.exe"))
                    candidates.Add((file, depth));
            }
            catch
            {
                // 无权限的目录直接跳过。
            }

            if (depth >= 3) continue;
            try
            {
                foreach (var sub in Directory.EnumerateDirectories(current))
                {
                    var name = Path.GetFileName(sub);
                    if (name.Equals("node_modules", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals(".git", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("__pycache__", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("redist", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("_CommonRedist", StringComparison.OrdinalIgnoreCase))
                        continue;
                    stack.Push((sub, depth + 1));
                }
            }
            catch
            {
                // 忽略无法枚举的子目录。
            }
        }

        var preferred = preferredName ?? Path.GetFileName(dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        var scored = new List<(string Path, int Score)>();

        foreach (var item in candidates)
        {
            var fileName = Path.GetFileNameWithoutExtension(item.Path);
            if (IsBadExeName(fileName)) continue;

            var score = Score(item.Path, fileName, preferred, item.Depth);
            scored.Add((item.Path, score));
        }

        if (scored.Count == 0) return null;
        return scored
            .OrderByDescending(x => x.Score)
            .ThenByDescending(x => TryGetLength(x.Path))
            .ThenBy(x => x.Path.Length)
            .First().Path;
    }

    public static bool IsBadExeName(string name)
    {
        var lower = name.ToLowerInvariant();
        return BadTokens.Any(t => lower.Contains(t, StringComparison.Ordinal));
    }

    private static int Score(string filePath, string fileName, string preferredName, int depth)
    {
        var score = 0;
        var normFile = Normalize(fileName);
        var normPreferred = Normalize(preferredName);

        if (normPreferred.Length > 0 && normFile == normPreferred) score += 100;
        else if (normPreferred.Length > 0 && normFile.Contains(normPreferred, StringComparison.Ordinal)) score += 60;

        if (fileName.Contains("game", StringComparison.OrdinalIgnoreCase) || fileName.Contains("游戏"))
            score += 30;

        if (fileName.Contains("launcher", StringComparison.OrdinalIgnoreCase))
            score -= 15;

        score -= depth * 8;
        if (depth == 0) score += 20;

        try
        {
            var length = new FileInfo(filePath).Length;
            if (length > 20_000_000) score += 12;
            else if (length > 5_000_000) score += 8;
            else if (length > 1_000_000) score += 4;
        }
        catch
        {
            // 不影响排序。
        }

        return score;
    }

    private static long TryGetLength(string path)
    {
        try { return new FileInfo(path).Length; }
        catch { return 0; }
    }

    private static string Normalize(string value)
    {
        var sb = new StringBuilder(value.Length);
        foreach (var c in value)
        {
            if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
        }
        return sb.ToString();
    }
}
