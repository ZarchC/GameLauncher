using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GameLauncher.Models;

namespace GameLauncher.Services;

/// <summary>加载封面：优先 SteamGridDB，Steam 游戏回退到官方 CDN，本地游戏无封面时由界面回退到 exe 图标。</summary>
public sealed class ArtworkService : IDisposable
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private readonly SteamGridDbService _steamGridDb;

    public string ApiKey
    {
        get => _steamGridDb.ApiKey;
        set => _steamGridDb.ApiKey = value ?? "";
    }

    public ArtworkService()
    {
        _steamGridDb = new SteamGridDbService(_http);
    }

    public async Task<ImageSource?> GetCoverAsync(GameEntry game, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(ApiKey))
        {
            try
            {
                var url = await _steamGridDb.FindGridUrlAsync(game.Title, ct);
                if (!string.IsNullOrWhiteSpace(url))
                {
                    var image = await LoadFromUrlCachedAsync(url, "sgdb_grid_" + game.Title, ct);
                    if (image is not null) return image;
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                // 在线封面失败时继续走本地/Steam 回退。
            }
        }

        if (game.SteamAppId is int appId)
        {
            foreach (var host in new[] { "cdn.cloudflare.steamstatic.com", "cdn.akamai.steamstatic.com" })
            {
                try
                {
                    var image = await LoadFromUrlCachedAsync(
                        $"https://{host}/steam/apps/{appId}/header.jpg", "steam_header_" + appId, ct);
                    if (image is not null) return image;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch
                {
                    // 换一个 CDN 主机重试。
                }
            }
        }

        return null;
    }

    private async Task<ImageSource?> LoadFromUrlCachedAsync(string url, string cacheKey, CancellationToken ct)
    {
        AppPaths.Ensure();
        var file = CacheFile(cacheKey);

        if (!File.Exists(file) || new FileInfo(file).Length == 0)
        {
            var bytes = await _http.GetByteArrayAsync(url, ct);
            if (bytes.Length == 0) return null;

            var temp = file + ".tmp";
            await File.WriteAllBytesAsync(temp, bytes, ct);
            File.Move(temp, file, true);
        }

        ct.ThrowIfCancellationRequested();
        return await Task.Run(() => LoadBitmap(file), ct);
    }

    private static ImageSource LoadBitmap(string file)
    {
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
        bitmap.UriSource = new Uri(file, UriKind.Absolute);
        bitmap.EndInit();
        bitmap.Freeze();
        return bitmap;
    }

    private static string CacheFile(string key)
    {
        var hash = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(key)));
        return Path.Combine(AppPaths.CacheDir, hash + ".img");
    }

    public void Dispose() => _http.Dispose();
}
