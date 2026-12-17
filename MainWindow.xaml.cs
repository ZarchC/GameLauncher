using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using GameLauncher.Models;
using GameLauncher.Services;
using Microsoft.Win32;

namespace GameLauncher;

public partial class MainWindow : Window, INotifyPropertyChanged
{
    private readonly GameScanner _scanner = new();
    private readonly IconService _iconService = new();
    private readonly ArtworkService _artwork = new();
    private readonly DataStore _store = new();
    private readonly List<GameEntry> _all = new();
    private readonly ObservableCollection<GameEntry> _games = new();

    private CancellationTokenSource? _scanCts;
    private CancellationTokenSource? _coverCts;
    private GameEntry? _selectedGame;
    private string _status = "准备中…";
    private AppSettings _settings = new();
    private LibraryState _library = new();
    private bool _loaded;

    public ObservableCollection<GameEntry> Games => _games;

    public string Status
    {
        get => _status;
        private set
        {
            if (_status == value) return;
            _status = value;
            OnPropertyChanged();
        }
    }

    public GameEntry? SelectedGame
    {
        get => _selectedGame;
        set
        {
            if (ReferenceEquals(_selectedGame, value)) return;
            _selectedGame = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasSelection));
            _ = LoadCoverAsync(value);
        }
    }

    public bool HasSelection => _selectedGame is not null;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = this;
        SourceInitialized += (_, _) => EnableDarkTitleBar();
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    private void EnableDarkTitleBar()
    {
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            var enabled = 1;
            if (DwmSetWindowAttribute(hwnd, 20, ref enabled, sizeof(int)) != 0)
                DwmSetWindowAttribute(hwnd, 19, ref enabled, sizeof(int));
        }
        catch
        {
            // 老版本 Windows 不支持深色标题栏时忽略。
        }
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        if (_loaded) return;
        _loaded = true;

        AppPaths.Ensure();
        _settings = _store.LoadSettings();
        _library = _store.LoadLibrary();
        _artwork.ApiKey = _settings.SteamGridDbApiKey;

        // 优先读取上次扫描的缓存，避免每次启动都重新扫描磁盘。
        if (!await LoadCacheAsync())
            await ScanAsync();
    }

    private async Task ScanAsync()
    {
        _scanCts?.Cancel();
        _scanCts?.Dispose();
        var cts = new CancellationTokenSource();
        _scanCts = cts;

        Status = "正在扫描…";
        SelectedGame = null;
        Games.Clear();

        var progress = new Progress<string>(text =>
        {
            if (!cts.IsCancellationRequested) Status = text;
        });

        try
        {
            var scan = await Task.Run(() => _scanner.Scan(progress, cts.Token), cts.Token);
            if (cts.IsCancellationRequested) return;

            var games = scan.Games;
            _store.SaveScanCache(ScanCache.FromGames(
                games, scan.Truncated, scan.DirectoriesScanned, DateTime.UtcNow));

            await Task.Run(() => AssignIcons(games), cts.Token);
            if (cts.IsCancellationRequested) return;

            SetAutoGames(games);

            Status = scan.Truncated
                ? $"共 {_all.Count} 个游戏（目录过多，扫描已提前结束，可手动添加）"
                : $"共 {_all.Count} 个游戏 · 检查了 {scan.DirectoriesScanned} 个文件夹";
        }
        catch (OperationCanceledException)
        {
            // 新的扫描覆盖了本次扫描。
        }
        catch (Exception ex)
        {
            Status = "扫描失败：" + ex.Message;
        }
    }

    private async Task<bool> LoadCacheAsync()
    {
        var cache = _store.LoadScanCache();
        if (cache is null) return false;

        var games = cache.ToGames();

        // 本地游戏的可执行文件不存在时，不显示陈旧条目；Steam 游戏通过协议启动，保留。
        games = games.Where(g =>
            g.SteamAppId.HasValue ||
            (!string.IsNullOrWhiteSpace(g.ExePath) && File.Exists(g.ExePath))).ToList();

        if (games.Count == 0 && cache.Games.Count > 0) return false;

        await Task.Run(() => AssignIcons(games));

        SetAutoGames(games);

        var scannedAt = cache.ScannedAtUtc.ToLocalTime();
        Status = cache.Truncated
            ? $"共 {_all.Count} 个游戏 · 已缓存（上次扫描未完成）"
            : $"共 {_all.Count} 个游戏 · 已缓存 {scannedAt:MM-dd HH:mm}";
        return true;
    }

    private void SetAutoGames(IEnumerable<GameEntry> autoGames)
    {
        _all.Clear();
        _all.AddRange(autoGames.Where(g => !_library.HiddenKeys.Contains(g.Key)));

        foreach (var record in _library.ManualGames.ToList())
        {
            if (string.IsNullOrWhiteSpace(record.ExePath) || !File.Exists(record.ExePath)) continue;

            var key = "exe:" + record.ExePath.Trim().Trim('"').Replace('/', '\\').ToLowerInvariant();
            _library.HiddenKeys.Remove(key);
            if (_all.Any(g => string.Equals(g.Key, key, StringComparison.OrdinalIgnoreCase))) continue;

            var entry = new GameEntry
            {
                Title = string.IsNullOrWhiteSpace(record.Title) ? GetGameTitle(record.ExePath) : record.Title,
                Source = "手动添加",
                InstallPath = Path.GetDirectoryName(record.ExePath) ?? "",
                LaunchTarget = record.ExePath,
                ExePath = record.ExePath,
                IsManual = true
            };
            entry.Icon = _iconService.GetIcon(record.ExePath);
            _all.Add(entry);
        }

        _store.SaveLibrary(_library);
        ApplyFilter();
    }

    private void AssignIcons(IEnumerable<GameEntry> games)
    {
        foreach (var game in games)
        {
            if (game.Icon is null && game.ExePath is not null)
                game.Icon = _iconService.GetIcon(game.ExePath);
        }
    }

    private void ApplyFilter()
    {
        if (SearchBox is null) return;

        var query = SearchBox.Text?.Trim() ?? "";
        var selectedKey = SelectedGame?.Key;

        IEnumerable<GameEntry> source = _all;
        if (query.Length > 0)
        {
            source = source.Where(g =>
                g.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                g.Source.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                g.InstallPath.Contains(query, StringComparison.OrdinalIgnoreCase));
        }

        Games.Clear();
        foreach (var game in source.OrderBy(g => g.IsSteam)
                     .ThenBy(g => g.Title, StringComparer.CurrentCultureIgnoreCase))
        {
            Games.Add(game);
        }

        var target = selectedKey is null ? null : Games.FirstOrDefault(g => g.Key == selectedKey);
        target ??= Games.FirstOrDefault();

        if (!ReferenceEquals(SelectedGame, target)) SelectedGame = target;
        if (!ReferenceEquals(GameList.SelectedItem, target)) GameList.SelectedItem = target;
    }

    private async Task LoadCoverAsync(GameEntry? game)
    {
        _coverCts?.Cancel();
        _coverCts?.Dispose();
        _coverCts = null;

        if (game is null) return;

        var cts = new CancellationTokenSource();
        _coverCts = cts;
        // 没有在线封面时不把 32px 图标拉伸成封面，详情区会居中显示图标。
        game.Cover = null;

        try
        {
            var cover = await _artwork.GetCoverAsync(game, cts.Token);
            if (cover is not null && !cts.IsCancellationRequested && ReferenceEquals(_selectedGame, game))
                game.Cover = cover;
        }
        catch (OperationCanceledException)
        {
            // 已切换到其它游戏。
        }
        catch
        {
            // 封面加载失败时保留图标回退。
        }
    }

    private void SearchBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (!_loaded) return;
        ApplyFilter();
    }

    private async void Scan_Click(object sender, RoutedEventArgs e)
    {
        await ScanAsync();
    }

    private void AddGame_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "选择游戏可执行文件",
            Filter = "可执行文件 (*.exe)|*.exe|所有文件 (*.*)|*.*",
            Multiselect = false
        };
        if (dialog.ShowDialog(this) != true) return;

        var exe = dialog.FileName;
        var existing = _all.FirstOrDefault(g => SamePath(g.ExePath, exe));
        if (existing is not null)
        {
            SelectedGame = existing;
            GameList.ScrollIntoView(existing);
            Status = "该游戏已在列表中";
            return;
        }

        var key = "exe:" + exe.Trim('"').Replace('/', '\\').ToLowerInvariant();
        if (_library.HiddenKeys.Remove(key)) _store.SaveLibrary(_library);

        var title = GetGameTitle(exe);
        var entry = new GameEntry
        {
            Title = title,
            Source = "手动添加",
            InstallPath = Path.GetDirectoryName(exe) ?? "",
            LaunchTarget = exe,
            ExePath = exe,
            IsManual = true
        };
        entry.Icon = _iconService.GetIcon(exe);

        _all.Add(entry);
        if (!_library.ManualGames.Any(m => SamePath(m.ExePath, exe)))
            _library.ManualGames.Add(new ManualGame { Title = title, ExePath = exe });
        _store.SaveLibrary(_library);

        ApplyFilter();
        SelectedGame = Games.FirstOrDefault(g => g.Key == entry.Key);
        if (SelectedGame is not null) GameList.ScrollIntoView(SelectedGame);
        Status = "已添加 " + title;
    }

    private async void Settings_Click(object sender, RoutedEventArgs e)
    {
        var window = new SettingsWindow(_settings.SteamGridDbApiKey, _library.HiddenKeys.Count) { Owner = this };
        if (window.ShowDialog() != true) return;

        _settings.SteamGridDbApiKey = window.ApiKey;
        _store.SaveSettings(_settings);
        _artwork.ApiKey = _settings.SteamGridDbApiKey;

        if (window.RestoreHidden)
        {
            _library.HiddenKeys.Clear();
            _store.SaveLibrary(_library);
            // 优先从扫描缓存恢复，避免为了恢复隐藏项再完整扫描一次。
            if (!await LoadCacheAsync()) await ScanAsync();
            return;
        }

        if (SelectedGame is not null) _ = LoadCoverAsync(SelectedGame);
    }

    private void Launch_Click(object sender, RoutedEventArgs e)
    {
        LaunchSelected();
    }

    private void GameList_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (GameList.SelectedItem is GameEntry) LaunchSelected();
    }

    private void LaunchSelected()
    {
        var game = SelectedGame;
        if (game is null) return;

        try
        {
            if (game.SteamAppId is int appId)
            {
                Process.Start(new ProcessStartInfo($"steam://rungameid/{appId}") { UseShellExecute = true });
            }
            else if (!string.IsNullOrWhiteSpace(game.LaunchTarget) && File.Exists(game.LaunchTarget))
            {
                Process.Start(new ProcessStartInfo(game.LaunchTarget)
                {
                    UseShellExecute = true,
                    WorkingDirectory = Path.GetDirectoryName(game.LaunchTarget) ?? ""
                });
            }
            else
            {
                MessageBox.Show(this, "找不到可执行文件：\n" + game.LaunchTarget, "无法启动",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            Status = "已启动 " + game.Title;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "启动失败：\n" + ex.Message, "无法启动",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        var game = SelectedGame;
        if (game is null) return;

        var target = game.ExePath;
        if (string.IsNullOrWhiteSpace(target) || !File.Exists(target))
            target = Directory.Exists(game.InstallPath) ? game.InstallPath : null;

        if (target is null)
        {
            MessageBox.Show(this, "找不到游戏目录。", "打开文件夹", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            var startInfo = new ProcessStartInfo("explorer.exe");
            startInfo.Arguments = File.Exists(target) ? $"/select,\"{target}\"" : $"\"{target}\"";
            Process.Start(startInfo);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "打开文件夹失败：\n" + ex.Message, "打开文件夹",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void Hide_Click(object sender, RoutedEventArgs e)
    {
        var game = SelectedGame;
        if (game is null) return;

        var wasManual = game.IsManual ||
                        _library.ManualGames.Any(m => SamePath(m.ExePath, game.ExePath));
        if (wasManual)
            _library.ManualGames.RemoveAll(m => SamePath(m.ExePath, game.ExePath));

        if (!game.IsManual && !_library.HiddenKeys.Contains(game.Key))
            _library.HiddenKeys.Add(game.Key);

        _store.SaveLibrary(_library);

        _all.Remove(game);
        Games.Remove(game);
        SelectedGame = Games.FirstOrDefault();
        Status = wasManual
            ? $"已移除 {game.Title}"
            : $"已移出 {game.Title}（可在设置中恢复隐藏项）";
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        _scanCts?.Cancel();
        _coverCts?.Cancel();
        _artwork.Dispose();
    }

    private static string GetGameTitle(string exe)
    {
        try
        {
            var info = FileVersionInfo.GetVersionInfo(exe);
            var product = info.ProductName?.Trim();
            if (!string.IsNullOrWhiteSpace(product) && product.Length <= 60) return product;
        }
        catch
        {
            // 读取版本信息失败时用文件名。
        }

        return Path.GetFileNameWithoutExtension(exe);
    }

    private static bool SamePath(string? a, string? b)
    {
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return false;
        try
        {
            return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return string.Equals(a.Trim('"'), b.Trim('"'), StringComparison.OrdinalIgnoreCase);
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
