using System.IO;
using System.Windows;
using System.Windows.Threading;
using GameLauncher.Services;

namespace GameLauncher;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += OnUnhandledException;
        AppPaths.Ensure();
        base.OnStartup(e);
    }

    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        try
        {
            File.AppendAllText(AppPaths.LogFile, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {e.Exception}\n");
        }
        catch
        {
            // 日志写入失败时忽略，避免二次异常。
        }

        MessageBox.Show("程序发生错误：\n" + e.Exception.Message + "\n\n详细信息已写入日志：" + AppPaths.LogFile,
            "游戏启动器", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}
