using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using GameLauncher.Models;

namespace GameLauncher.Services;

public static class AppPaths
{
    static AppPaths()
    {
        var local = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameLauncher");

        if (TryPrepare(local))
        {
            DataDir = local;
        }
        else
        {
            // 用户目录不可写时（例如受限/便携环境），退回到程序目录。
            var fallback = Path.Combine(AppContext.BaseDirectory, "GameLauncherData");
            DataDir = TryPrepare(fallback) ? fallback : local;
        }
    }

    private static bool TryPrepare(string dir)
    {
        try
        {
            Directory.CreateDirectory(dir);
            Directory.CreateDirectory(Path.Combine(dir, "cache"));

            // 仅创建目录不够，部分受限环境允许建目录但禁止写文件。
            var probe = Path.Combine(dir, ".write-test");
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static string DataDir { get; }
    public static string CacheDir => Path.Combine(DataDir, "cache");
    public static string SettingsFile => Path.Combine(DataDir, "settings.json");
    public static string LibraryFile => Path.Combine(DataDir, "library.json");
    public static string ScanCacheFile => Path.Combine(DataDir, "scan-cache.json");
    public static string LogFile => Path.Combine(DataDir, "log.txt");

    public static void Ensure()
    {
        try
        {
            Directory.CreateDirectory(DataDir);
            Directory.CreateDirectory(CacheDir);
        }
        catch
        {
            // 忽略，写入操作会单独处理失败。
        }
    }
}

public sealed class AppSettings
{
    public string SteamGridDbApiKey { get; set; } = "";
}

public sealed class ManualGame
{
    public string Title { get; set; } = "";
    public string ExePath { get; set; } = "";
}

public sealed class LibraryState
{
    public List<ManualGame> ManualGames { get; set; } = new();
    public List<string> HiddenKeys { get; set; } = new();
}

public sealed class DataStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private static readonly JsonSerializerOptions CacheJsonOptions = new()
    {
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNameCaseInsensitive = true
    };

    public AppSettings LoadSettings()
    {
        try
        {
            if (File.Exists(AppPaths.SettingsFile))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(AppPaths.SettingsFile), JsonOptions) ?? new AppSettings();
        }
        catch
        {
            // 配置文件损坏时回退为默认设置。
        }
        return new AppSettings();
    }

    public void SaveSettings(AppSettings settings)
    {
        try
        {
            AppPaths.Ensure();
            File.WriteAllText(AppPaths.SettingsFile, JsonSerializer.Serialize(settings, JsonOptions));
        }
        catch
        {
            // 忽略写入失败，不阻塞主流程。
        }
    }

    public LibraryState LoadLibrary()
    {
        try
        {
            if (File.Exists(AppPaths.LibraryFile))
                return JsonSerializer.Deserialize<LibraryState>(File.ReadAllText(AppPaths.LibraryFile), JsonOptions) ?? new LibraryState();
        }
        catch
        {
            // 配置损坏时回退为空库。
        }
        return new LibraryState();
    }

    public void SaveLibrary(LibraryState state)
    {
        try
        {
            AppPaths.Ensure();
            File.WriteAllText(AppPaths.LibraryFile, JsonSerializer.Serialize(state, JsonOptions));
        }
        catch
        {
            // 忽略写入失败。
        }
    }

    public ScanCache? LoadScanCache()
    {
        try
        {
            if (!File.Exists(AppPaths.ScanCacheFile)) return null;

            var cache = JsonSerializer.Deserialize<ScanCache>(
                File.ReadAllText(AppPaths.ScanCacheFile), CacheJsonOptions);
            return cache is { Version: ScanCache.CurrentVersion } ? cache : null;
        }
        catch
        {
            // 缓存损坏或版本不匹配时回退到完整扫描。
        }

        return null;
    }

    public void SaveScanCache(ScanCache cache)
    {
        try
        {
            AppPaths.Ensure();
            var temp = AppPaths.ScanCacheFile + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(cache, CacheJsonOptions));
            File.Move(temp, AppPaths.ScanCacheFile, true);
        }
        catch
        {
            // 缓存写入失败不影响正常使用，下次会重新扫描。
        }
    }
}
