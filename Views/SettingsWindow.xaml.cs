using System.Windows;
using System.Windows.Controls;
using Clicky.Services;

namespace Clicky.Views;

public partial class SettingsWindow : Window
{
    private readonly SettingsService _settingsService;

    public bool WasSaved { get; private set; }

    public SettingsWindow(SettingsService settingsService, bool isCancellable = true)
    {
        InitializeComponent();
        _settingsService = settingsService;

        AbskKeyInput.Text = _settingsService.Current.BedrockAbskKey;

        foreach (ComboBoxItem item in RegionComboBox.Items)
        {
            if (item.Content?.ToString() == _settingsService.Current.BedrockRegion)
            {
                RegionComboBox.SelectedItem = item;
                break;
            }
        }

        if (!isCancellable)
        {
            CancelButton.Visibility = Visibility.Collapsed;
        }

        // Allow dragging the borderless window
        MouseLeftButtonDown += (_, _) => DragMove();
    }

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        var abskKey = AbskKeyInput.Text.Trim();
        if (string.IsNullOrWhiteSpace(abskKey))
        {
            ShowError("Bedrock ABSK key is required.");
            return;
        }

        if (!abskKey.StartsWith("ABSK"))
        {
            ShowError("Key should start with 'ABSK'. Check your key and try again.");
            return;
        }

        var region = (RegionComboBox.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "ap-south-1";

        _settingsService.Save(new ClickySettings
        {
            BedrockAbskKey = abskKey,
            BedrockRegion = region
        });

        WasSaved = true;
        Close();
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        WasSaved = false;
        Close();
    }

    private void ShowError(string message)
    {
        ErrorLabel.Text = message;
        ErrorLabel.Visibility = Visibility.Visible;
    }
}
