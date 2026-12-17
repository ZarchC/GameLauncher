using System.Windows;

namespace GameLauncher;

public partial class SettingsWindow : Window
{
    public string ApiKey => KeyBox.Text.Trim();
    public bool RestoreHidden { get; private set; }

    public SettingsWindow(string apiKey, int hiddenCount)
    {
        InitializeComponent();
        KeyBox.Text = apiKey;
        HiddenInfo.Text = hiddenCount > 0
            ? $"当前有 {hiddenCount} 个游戏被移出列表，点击“恢复隐藏项”后会重新显示（优先使用扫描缓存）。"
            : "当前没有被移出的游戏。";
        RestoreButton.Visibility = hiddenCount > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }

    private void Restore_Click(object sender, RoutedEventArgs e)
    {
        RestoreHidden = true;
        DialogResult = true;
    }
}
