using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows;
using Forms = System.Windows.Forms;

namespace SyncLocalCloud.DesktopHost.Tray;

public sealed class TrayIconManager : IDisposable
{
    private readonly Forms.NotifyIcon _notifyIcon;
    private readonly Window _mainWindow;
    private readonly string _storageRootPath;
    private readonly Action _onExitRequested;
    private bool _disposed;

    public TrayIconManager(Window mainWindow, string storageRootPath, Action onExitRequested)
    {
        _mainWindow = mainWindow;
        _storageRootPath = storageRootPath;
        _onExitRequested = onExitRequested;

        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Открыть панель управления", null, (_, _) => ShowMainWindow());
        menu.Items.Add("Открыть папку хранилища", null, (_, _) => OpenStorageFolder());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Остановить сервер и выйти", null, (_, _) => _onExitRequested());

        _notifyIcon = new Forms.NotifyIcon
        {
            Icon = SystemIcons.Shield,
            Text = "SyncLocalCloud — Персональное облако (Порт 5080)",
            ContextMenuStrip = menu,
            Visible = true
        };

        _notifyIcon.DoubleClick += (_, _) => ShowMainWindow();
    }

    public void ShowMainWindow()
    {
        _mainWindow.Dispatcher.Invoke(() =>
        {
            if (!_mainWindow.IsVisible)
            {
                _mainWindow.Show();
            }

            if (_mainWindow.WindowState == WindowState.Minimized)
            {
                _mainWindow.WindowState = WindowState.Normal;
            }

            _mainWindow.Activate();
            _mainWindow.Focus();
        });
    }

    public void ShowBalloonNotification(string title, string message)
    {
        _notifyIcon.ShowBalloonTip(3000, title, message, Forms.ToolTipIcon.Info);
    }

    private void OpenStorageFolder()
    {
        Directory.CreateDirectory(_storageRootPath);
        Process.Start(new ProcessStartInfo
        {
            FileName = _storageRootPath,
            UseShellExecute = true
        });
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
    }
}
