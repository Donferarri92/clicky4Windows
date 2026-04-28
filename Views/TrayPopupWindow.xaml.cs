using System;
using System.Windows;
using System.Windows.Interop;
using Clicky.Helpers;
using Clicky.ViewModels;

namespace Clicky.Views;

public partial class TrayPopupWindow : Window
{
    private CompanionViewModel? _viewModel;

    public TrayPopupWindow()
    {
        InitializeComponent();
        Deactivated += (_, _) => Hide();
    }

    public void SetViewModel(CompanionViewModel viewModel)
    {
        _viewModel = viewModel;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        var hwnd = new WindowInteropHelper(this).Handle;
        int extendedStyle = Win32Interop.GetWindowLong(hwnd, Win32Interop.GWL_EXSTYLE);
        Win32Interop.SetWindowLong(hwnd, Win32Interop.GWL_EXSTYLE,
            extendedStyle | Win32Interop.WS_EX_TOOLWINDOW);
    }

    public void ShowAtTrayPosition(double trayX, double trayY)
    {
        var workArea = SystemParameters.WorkArea;
        double estimatedHeight = ActualHeight > 0 ? ActualHeight : 250;
        double popupWidth = Width > 0 ? Width : 320;

        Left = trayX - popupWidth / 2;
        Top = workArea.Bottom - estimatedHeight - 12;

        if (Left + popupWidth > workArea.Right)
            Left = workArea.Right - popupWidth - 8;
        if (Left < workArea.Left)
            Left = workArea.Left + 8;
        if (Top < workArea.Top)
            Top = workArea.Top + 8;

        Show();
        Activate();
    }

    public void UpdateStatus(string statusText, bool isActive)
    {
        StatusLabel.Text = statusText;
        StatusDot.Fill = isActive
            ? new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x4D, 0x8B, 0xFF))
            : new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x4C, 0xAF, 0x50));
    }

    public void ShowTranscript(string text)
    {
        TranscriptLabel.Text = text;
        TranscriptLabel.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void SettingsButton_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        _viewModel?.ShowSettings();
    }

    private void QuitButton_Click(object sender, RoutedEventArgs e)
    {
        Application.Current.Shutdown();
    }
}
