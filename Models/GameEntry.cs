using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;

namespace GameLauncher.Models;

public sealed class GameEntry : INotifyPropertyChanged
{
    private ImageSource? _icon;
    private ImageSource? _cover;

    public required string Title { get; init; }
    public required string Source { get; init; }
    public string InstallPath { get; init; } = "";
    public string LaunchTarget { get; init; } = "";
    public int? SteamAppId { get; init; }
    public string? ExePath { get; init; }
    public bool IsManual { get; init; }

    public bool IsSteam => SteamAppId.HasValue;

    /// <summary>用于去重、隐藏和恢复的唯一标识。</summary>
    public string Key => SteamAppId is int id
        ? $"steam:{id}"
        : "exe:" + LaunchTarget.Trim().Trim('"').Replace('/', '\\').ToLowerInvariant();

    public ImageSource? Icon
    {
        get => _icon;
        set
        {
            if (ReferenceEquals(_icon, value)) return;
            _icon = value;
            OnPropertyChanged();
        }
    }

    public ImageSource? Cover
    {
        get => _cover;
        set
        {
            if (ReferenceEquals(_cover, value)) return;
            _cover = value;
            OnPropertyChanged();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
