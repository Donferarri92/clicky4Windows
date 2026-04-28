using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows;
using Clicky.Services;
using Clicky.ViewModels;
using Clicky.Views;
using Hardcodet.Wpf.TaskbarNotification;

namespace Clicky;

public partial class App : Application
{
    private TaskbarIcon? _trayIcon;
    private OverlayWindow? _overlayWindow;
    private TrayPopupWindow? _trayPopupWindow;
    private CompanionViewModel? _viewModel;
    private SettingsService? _settingsService;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _settingsService = new SettingsService();
        _settingsService.Load();

        if (!_settingsService.HasValidConfiguration)
        {
            var setupWindow = new SettingsWindow(_settingsService, isCancellable: false);
            setupWindow.ShowDialog();

            if (!setupWindow.WasSaved || !_settingsService.HasValidConfiguration)
            {
                Shutdown();
                return;
            }
        }

        _overlayWindow = new OverlayWindow();
        _trayPopupWindow = new TrayPopupWindow();

        _viewModel = new CompanionViewModel(_settingsService);
        _viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(CompanionViewModel.StatusText))
            {
                Dispatcher.Invoke(() =>
                    _trayPopupWindow?.UpdateStatus(
                        _viewModel.StatusText,
                        _viewModel.State != CompanionState.Idle));
            }
            else if (args.PropertyName == nameof(CompanionViewModel.LastTranscript))
            {
                Dispatcher.Invoke(() =>
                    _trayPopupWindow?.ShowTranscript(_viewModel.LastTranscript));
            }
        };

        _viewModel.Initialize(_overlayWindow);
        _trayPopupWindow.SetViewModel(_viewModel);

        SetupTrayIcon();
    }

    private void SetupTrayIcon()
    {
        _trayIcon = new TaskbarIcon
        {
            ToolTipText = "Clicky - Hold Ctrl+Alt to talk",
            Icon = CreateDefaultIcon()
        };

        _trayIcon.TrayLeftMouseDown += (_, _) => ToggleTrayPopup();
        _trayIcon.TrayRightMouseDown += (_, _) => ToggleTrayPopup();
    }

    private void ToggleTrayPopup()
    {
        if (_trayPopupWindow == null) return;

        if (_trayPopupWindow.IsVisible)
        {
            _trayPopupWindow.Hide();
        }
        else
        {
            var cursorPhysical = System.Windows.Forms.Cursor.Position;
            var source = PresentationSource.FromVisual(_trayPopupWindow);
            double dpiScaleX = source?.CompositionTarget?.TransformFromDevice.M11 ?? (1.0 / (System.Windows.Forms.Screen.PrimaryScreen?.Bounds.Width > 0 ? SystemParameters.PrimaryScreenWidth / System.Windows.Forms.Screen.PrimaryScreen.Bounds.Width : 1.0));
            double dpiScaleY = source?.CompositionTarget?.TransformFromDevice.M22 ?? dpiScaleX;

            double dipX = cursorPhysical.X * Math.Abs(dpiScaleX);
            double dipY = cursorPhysical.Y * Math.Abs(dpiScaleY);

            _trayPopupWindow.ShowAtTrayPosition(dipX, dipY);
        }
    }

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr handle);

    private static Icon CreateDefaultIcon()
    {
        using var bitmap = new Bitmap(16, 16);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using var brush = new SolidBrush(Color.FromArgb(0x4D, 0x8B, 0xFF));
            g.FillEllipse(brush, 1, 1, 14, 14);
        }
        var hIcon = bitmap.GetHicon();
        var icon = (Icon)Icon.FromHandle(hIcon).Clone();
        DestroyIcon(hIcon);
        return icon;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _viewModel?.Dispose();
        _trayIcon?.Dispose();
        _overlayWindow?.Close();
        _trayPopupWindow?.Close();
        base.OnExit(e);
    }
}
