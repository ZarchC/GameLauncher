using System.Globalization;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace GameLauncher.Services;

public sealed class SteamGridDbService
{
    private readonly HttpClient _http;
    public string ApiKey { get; set; } = "";

    public SteamGridDbService(HttpClient http)
    {
        _http = http;
    }

    /// <summary>按游戏名搜索，并返回一张 600x900 竖版封面的 URL。</summary>
    public async Task<string?> FindGridUrlAsync(string title, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(ApiKey) || string.IsNullOrWhiteSpace(title)) return null;

        using var searchDoc = await GetJsonAsync(
            "https://www.steamgriddb.com/api/v2/search/autocomplete/" + Uri.EscapeDataString(title), ct);
        if (searchDoc is null) return null;

        if (!searchDoc.RootElement.TryGetProperty("data", out var data) ||
            data.ValueKind != JsonValueKind.Array)
            return null;

        var normalizedTitle = Normalize(title);
        int? gameId = null;
        int? firstId = null;

        foreach (var item in data.EnumerateArray())
        {
            if (!item.TryGetProperty("id", out var idElement) || !idElement.TryGetInt32(out var id)) continue;
            firstId ??= id;

            var name = item.TryGetProperty("name", out var nameElement)
                ? nameElement.GetString() ?? ""
                : "";
            if (Normalize(name) == normalizedTitle)
            {
                gameId = id;
                break;
            }
        }

        gameId ??= firstId;
        if (gameId is null) return null;

        using var gridsDoc = await GetJsonAsync(
            $"https://www.steamgriddb.com/api/v2/grids/game/{gameId}?dimensions=600x900&types=static", ct);
        if (gridsDoc is null) return null;

        if (!gridsDoc.RootElement.TryGetProperty("data", out var grids) ||
            grids.ValueKind != JsonValueKind.Array)
            return null;

        foreach (var grid in grids.EnumerateArray())
        {
            if (grid.TryGetProperty("url", out var urlElement))
            {
                var url = urlElement.GetString();
                if (!string.IsNullOrWhiteSpace(url)) return url;
            }
        }

        return null;
    }

    private async Task<JsonDocument?> GetJsonAsync(string url, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ApiKey);

        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode) return null;

        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        return await JsonDocument.ParseAsync(stream, cancellationToken: ct);
    }

    private static string Normalize(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var c in value)
        {
            var category = char.GetUnicodeCategory(c);
            if (char.IsLetterOrDigit(c) || category == UnicodeCategory.OtherLetter)
                builder.Append(char.ToLowerInvariant(c));
        }
        return builder.ToString();
    }
}
