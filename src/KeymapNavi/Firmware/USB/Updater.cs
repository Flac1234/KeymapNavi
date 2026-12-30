using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Automation.Peers;

namespace KeymapNavi.Firmware.USB;

internal static class Updater
{
    const string Title = "ファームウェアアップデート";
    internal static bool Supports(Keyboard? device) => device is { CanConfigure: true } &&
        Keymap.Via.SupportsProduct(device.ProductId);

    internal static bool Warn(Window owner, Keyboard device) => Supports(device) && MessageBox.Show(owner,
        $"{device.Name}\nファームウェア更新で設定が消えたり、本体が使用できなくなったりする場合があります。" +
        "更新に伴う損害について、KeymapNavi の開発者は一切の責任を負いません。自己責任でご利用ください。\n" +
        "事前に設定をエクスポートしてください。書き込み中は電源を切ったりUSBケーブルを抜いたりしないでください。\n\n" +
        "了承して Keychron 公式サイトで最新版を検索するには「OK」を選んでください。",
        Title + "の警告", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) == MessageBoxResult.OK;

    internal record Board(int Product, bool Rgb, Version Current);

    internal static Board Read(Keyboard device)
    {
        var live = KeyboardScanner.Scan().SingleOrDefault(k => k.Id == device.DevicePath);
        if (live == null || !Supports(live)) throw new IOException("選択した機器のUSB有線接続を確認してください。");
        if (!Version.TryParse(live.Firmware.TrimStart('v', 'V'), out var version) ||
            version.Build < 0 || version.Revision >= 0)
            throw new IOException("本体のバージョンを取得できないため更新できません。");
        using var via = new Keymap.Via(live.Id);
        return new(via.ProductId, Backlight.Controller.DetectRgb(via.Exchange), version);
    }

    internal static void Run(Window owner, Keyboard device)
    {
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(16) };
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Assertive);
        var stop = new Button { Content = "キャンセル", IsCancel = true, Margin = new Thickness(16), Padding = new Thickness(8) };
        var dialog = new Window
        {
            Owner = owner, Title = Title, Width = 480, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, FontSize = 16,
            Content = new StackPanel { Children = { status, stop } }
        };
        using var cancel = new CancellationTokenSource();
        bool done = false, writing = false;
        dialog.Closing += (_, e) =>
        {
            if (done) return;
            e.Cancel = true;
            if (!writing) cancel.Cancel();
        };
        void Announce(string message)
        {
            status.Text = message;
            UIElementAutomationPeer.CreatePeerForElement(status)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
        dialog.Loaded += async (_, _) =>
        {
            stop.Focus();
            try
            {
                Announce("USB機器と Keychron 公式サイトの最新版を確認中です。");
                var board = await Task.Run(() => Read(device));
                cancel.Token.ThrowIfCancellationRequested();
                var release = await Release.LatestAsync(board.Rgb).WaitAsync(cancel.Token);
                async Task CheckDeviceAsync()
                {
                    if (await Task.Run(() => Read(device)) != board) throw new IOException("対象の機器が変わりました。");
                    cancel.Token.ThrowIfCancellationRequested();
                }
                string summary = $"{device.Name} 日本語配列、{(board.Rgb ? "RGB" : "白色")}バックライト\n" +
                    $"現在のバージョン {board.Current}\n公式の最新バージョン {release.Version}\n\n";
                if (!release.IsNewerThan(board.Current))
                {
                    MessageBox.Show(dialog, summary + "新しいバージョンはありません。", Title);
                    return;
                }
                Announce("公式ファイルの機種と製品IDを確認中です。");
                byte[] image = await release.DownloadAsync(board.Product).WaitAsync(cancel.Token);
                await CheckDeviceAsync();
                if (MessageBox.Show(dialog, summary + "更新しますか？\n更新モードに入ると、このキーボードは一時的に操作できません。" +
                    "予備のキーボードを用意してください。次の案内に従って接続し直すと自動的に書き込みます。",
                    Title, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
                string port = await Dfu.PrepareAsync(board.Product);
                await CheckDeviceAsync();
                Announce("更新モードを2分間待ちます。対象のUSBケーブルを抜き、スペースキーのキーキャップを外します。" +
                    "スイッチ左側のリセットボタンを押しながら同じUSBポートに接続してください。検出すると自動で書き込みます。");
                cancel.CancelAfter(TimeSpan.FromMinutes(2));
                await Dfu.WriteAsync(port, image, message =>
                {
                    writing = true;
                    stop.IsEnabled = false;
                    Announce(message);
                }, cancel.Token);
                Announce("本体の再起動とバージョンを確認しています。");
                for (int attempt = 0; attempt < 12; attempt++)
                {
                    await Task.Delay(1000);
                    try
                    {
                        if (await Task.Run(() => Read(device)) != (board with { Current = release.Version })) continue;
                        MessageBox.Show(dialog, $"更新が完了しました。本体のバージョンは {release.Version} です。", Title);
                        return;
                    }
                    catch (Exception ex) when (ex is IOException or TimeoutException) { }
                }
                throw new IOException("書き込み後のバージョンを確認できません。一覧の「更新」で確認してください。");
            }
            catch (OperationCanceledException) { MessageBox.Show(dialog, "キャンセルまたは時間切れで処理を中止しました。", Title); }
            catch (Exception ex) { MessageBox.Show(dialog, ex.Message, Title, MessageBoxButton.OK, MessageBoxImage.Error); }
            finally { done = true; dialog.Close(); }
        };
        dialog.ShowDialog();
    }
}
