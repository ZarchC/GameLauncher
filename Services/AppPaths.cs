using System.IO;
using System.Text.Json;

namespace GameLauncher.Services;

public static class AppPaths
{
    static AppPaths()
    {
        var local = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameLauncher");

        try
        {
            Directory.CreateDirectory(local);
            Directory.CreateDirectory(Path.Combine(local, "cache"));
            DataDir = local;
        }
        catch
        {
            // 用户目录不可写时（例如受限环境），退回到程序目录，方便便携使用。
            DataDir = Path.Combine(AppContext.BaseDirectory, "GameLauncherData");
            try
            {
                Directory.CreateDirectory(DataDir);
                Directory.CreateDirectory(Path.Combine(DataDir, "cache"));
            }
            catch
            {
                // 仍然不可写时，后续写入都会被各自的安全包装忽略。
            }
        }
    }

    public static string DataDir { get; }
    public static string CacheDir => Path.Combine(DataDir, "cache");
    public static string SettingsFile => Path.Combine(DataDir, "settings.json");
    public static string LibraryFile => Path.Combine(DataDir, "library.json");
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
}
