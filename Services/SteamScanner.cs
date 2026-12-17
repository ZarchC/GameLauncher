using System.IO;
using System.Text.RegularExpressions;
using GameLauncher.Models;
using Microsoft.Win32;

namespace GameLauncher.Services;

public static class SteamScanner
{
    private static readonly Regex PathRegex = new("\"path\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase);
    private static readonly Regex AppManifestRegex = new("^appmanifest_(\\d+)\\.acf$", RegexOptions.IgnoreCase);

    public static List<GameEntry> Scan()
    {
        var games = new List<GameEntry>();
        var steamRoot = FindSteamRoot();
        if (steamRoot is null) return games;

        var libraries = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { steamRoot };
        var vdf = Path.Combine(steamRoot, "steamapps", "libraryfolders.vdf");
        if (File.Exists(vdf))
        {
            try
            {
                foreach (Match match in PathRegex.Matches(File.ReadAllText(vdf)))
                {
                    var path = UnescapeVdf(match.Groups[1].Value);
                    if (Directory.Exists(path)) libraries.Add(path);
                }
            }
            catch
            {
                // 读取 libraryfolders.vdf 失败时仍使用默认库。
            }
        }

        foreach (var library in libraries)
        {
            var steamApps = Path.Combine(library, "steamapps");
            if (!Directory.Exists(steamApps)) continue;

            IEnumerable<string> manifests;
            try { manifests = Directory.EnumerateFiles(steamApps, "appmanifest_*.acf"); }
            catch { continue; }

            foreach (var manifest in manifests)
            {
                try
                {
                    var match = AppManifestRegex.Match(Path.GetFileName(manifest));
                    if (!match.Success) continue;

                    var text = File.ReadAllText(manifest);
                    var name = GetVdfValue(text, "name");
                    var installDir = GetVdfValue(text, "installdir");
                    if (string.IsNullOrWhiteSpace(name) || !int.TryParse(match.Groups[1].Value, out var appId))
                        continue;

                    var gameDir = Path.Combine(steamApps, "common", installDir);
                    if (!Directory.Exists(gameDir)) continue;

                    var exe = ExeLocator.FindMainExe(gameDir, name);
                    games.Add(new GameEntry
                    {
                        Title = name.Trim(),
                        Source = "Steam",
                        InstallPath = gameDir,
                        LaunchTarget = $"steam://rungameid/{appId}",
                        SteamAppId = appId,
                        ExePath = exe
                    });
                }
                catch
                {
                    // 单个清单解析失败不影响其它游戏。
                }
            }
        }

        return games;
    }

    private static string? FindSteamRoot()
    {
        try
        {
            var fromHkcu = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam")?.GetValue("SteamPath") as string;
            if (!string.IsNullOrWhiteSpace(fromHkcu) && Directory.Exists(fromHkcu)) return fromHkcu;
        }
        catch
        {
            // 继续尝试其它位置。
        }

        try
        {
            var fromHklm = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Valve\Steam")?.GetValue("InstallPath") as string;
            if (!string.IsNullOrWhiteSpace(fromHklm) && Directory.Exists(fromHklm)) return fromHklm;
        }
        catch
        {
            // 继续尝试默认路径。
        }

        foreach (var candidate in new[]
                 {
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam"),
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Steam")
                 })
        {
            if (Directory.Exists(candidate)) return candidate;
        }

        return null;
    }

    private static string GetVdfValue(string text, string key)
    {
        var match = Regex.Match(text, $"\"{Regex.Escape(key)}\"\\s+\"([^\"]*)\"", RegexOptions.IgnoreCase);
        return match.Success ? match.Groups[1].Value : "";
    }

    private static string UnescapeVdf(string value)
        => value.Replace("\\\\", "\\").Replace("\\\"", "\"");
}
