using System.Text.Json.Serialization;

namespace GameLauncher.Models;

/// <summary>扫描结果缓存：只保存名称和路径，不保存图片，文件很小。</summary>
public sealed class ScanCache
{
    public const int CurrentVersion = 1;

    [JsonPropertyName("v")]
    public int Version { get; set; } = CurrentVersion;

    [JsonPropertyName("at")]
    public DateTime ScannedAtUtc { get; set; }

    [JsonPropertyName("tr")]
    public bool Truncated { get; set; }

    [JsonPropertyName("dirs")]
    public int DirectoriesScanned { get; set; }

    [JsonPropertyName("games")]
    public List<ScanCacheEntry> Games { get; set; } = new();

    public static ScanCache FromGames(IEnumerable<GameEntry> games, bool truncated, int directoriesScanned, DateTime scannedAtUtc)
    {
        var cache = new ScanCache
        {
            ScannedAtUtc = scannedAtUtc,
            Truncated = truncated,
            DirectoriesScanned = directoriesScanned
        };

        foreach (var game in games)
            cache.Games.Add(ScanCacheEntry.FromGame(game));

        return cache;
    }

    public List<GameEntry> ToGames()
    {
        var games = new List<GameEntry>(Games.Count);
        foreach (var entry in Games)
        {
            var game = entry.ToGame();
            if (!string.IsNullOrWhiteSpace(game.Title)) games.Add(game);
        }
        return games;
    }
}

public sealed class ScanCacheEntry
{
    [JsonPropertyName("t")] public string Title { get; set; } = "";
    [JsonPropertyName("s")] public string Source { get; set; } = "";
    [JsonPropertyName("i")] public string InstallPath { get; set; } = "";
    [JsonPropertyName("l")] public string LaunchTarget { get; set; } = "";
    [JsonPropertyName("a")] public int? SteamAppId { get; set; }
    [JsonPropertyName("e")] public string? ExePath { get; set; }

    public static ScanCacheEntry FromGame(GameEntry game) => new()
    {
        Title = game.Title,
        Source = game.Source,
        InstallPath = game.InstallPath,
        LaunchTarget = game.LaunchTarget,
        SteamAppId = game.SteamAppId,
        ExePath = game.ExePath
    };

    public GameEntry ToGame() => new()
    {
        Title = Title,
        Source = Source,
        InstallPath = InstallPath,
        LaunchTarget = LaunchTarget,
        SteamAppId = SteamAppId,
        ExePath = ExePath
    };
}
