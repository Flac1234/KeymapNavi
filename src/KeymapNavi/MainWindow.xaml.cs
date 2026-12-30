using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace KeymapNavi;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        Title += $" - {typeof(MainWindow).Assembly.GetName().Version!.ToString(3)}";
    }

    private void Announce(string message)
    {
        Status.Text = message;
        UIElementAutomationPeer.CreatePeerForElement(Status)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private async void ActionClick(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is Button button && Selected is { CanConfigure: true } device)
        {
            if (button == FirmwareButton)
            {
                if (!Firmware.USB.Updater.Warn(this, device)) return;
                Firmware.USB.Updater.Run(this, device);
                await RefreshAsync();
                return;
            }
            if (button == ResetButton)
            {
                Reset.ResetWindow.Run(this, device);
                return;
            }
            if (button == ExportButton || button == ImportButton)
            {
                Setting.Transfer.Run(this, device, button == ImportButton);
                return;
            }
            if (button == BacklightButton)
            {
                Backlight.BacklightWindow.Open(this, device);
                return;
            }
            if (button == MacroButton)
            {
                Macro.MacroWindow.Open(this, device);
                return;
            }
            if (button == MapButton)
            {
                Keymap.KeymapWindow.Open(this, device);
                return;
            }
            MessageBox.Show(this, $"{device.Name} の「{button.Content}」は未実装です。", "KeymapNavi");
        }
    }
}


