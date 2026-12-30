using System.IO;
using System.Windows;
using KeymapNavi.Keymap;
using KeymapNavi.Macro;

namespace KeymapNavi.Reset;

public partial class ResetWindow : Window
{
    bool full;

    public ResetWindow() => InitializeComponent();

    void Choose(object sender, RoutedEventArgs e)
    {
        full = sender == Full;
        DialogResult = true;
    }

    internal static void Run(Window owner, Keyboard device)
    {
        var dialog = new ResetWindow { Owner = owner };
        dialog.Title += $" - {device.Name}";
        if (dialog.ShowDialog() != true) return;

        bool manual = dialog.full;
        string title = manual ? "本体全体の初期化" : "キー割り当てとマクロの初期化";
        string scope = manual
            ? "キーボード本体の設定が出荷時の状態に戻ります。キー割り当てやバックライトの変更は失われ、マクロはすべて消去されます。"
            : "全4レイヤーのキー割り当てが出荷時の状態に戻り、マクロはすべて消去されます。バックライトは変更しません。";
        string question = manual ? "本体での操作手順を表示しますか？" : "初期化を実行しますか？";
        string prompt = $"{device.Name}\n{scope}\n現在のキー割り当て、マクロ、バックライトを残すには、先に設定をエクスポートしてください。\n完了までUSBケーブルを抜かないでください。\n{question}";
        if (MessageBox.Show(owner, prompt, title, MessageBoxButton.YesNo, MessageBoxImage.Warning,
                            MessageBoxResult.No) != MessageBoxResult.Yes) return;

        bool started = false;
        try
        {
            if (manual)
            {
                // 本体の再起動に備えて、操作前の接続は一度閉じる。
                using (var check = new Via(device.Id)) check.BaseLayer();
                string steps = $"{device.Name} の Fn、J、Z を同時に4秒間押し続けてから、すべて離してください。\n" +
                    "その後、数秒待って Enter を押すと設定を読み取ります。\nEsc で確認を終了できます。本体で実行した初期化は取り消せません。";
                if (MessageBox.Show(owner, steps, title, MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
                started = true;
            }

            // 全レイヤーやマクロ領域の書き換えは通常の読み取りより時間がかかる。
            using var via = new Via(device.Id, readTimeout: 5000);
            via.BaseLayer();
            if (!manual)
            {
                started = true;
                ResetKeysAndMacros(via.Query);
            }
            var bank = new Bank(via.Query, Bank.Count(via));
            MessageBox.Show(owner, Check(via.Read, bank.Slots), title + "の確認結果");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TimeoutException
                                   or InvalidOperationException or ArgumentException)
        {
            string status = started
                ? "初期化の結果を確認できません。一部だけ変更された可能性があります。USB接続と本体の設定を確認してください。"
                : "初期化を開始できませんでした。";
            MessageBox.Show(owner, $"{status}\n{ex.Message}", title, MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    internal static void ResetKeysAndMacros(Func<int[], byte[]> query)
    {
        query([0x06]); // VIA dynamic_keymap_reset
        query([0x10]); // VIA dynamic_keymap_macro_reset
    }

    internal static string Check(Func<int, Position, int> read, byte[][] macros)
    {
        int used = macros.Count(slot => slot.Length != 0);
        var different = new List<string>();
        if (read(0, Keys.Caps) != 0x39) different.Add("Mac 基本の CapsLock");
        if (read(2, Keys.Caps) != 0x39) different.Add("Windows 基本の CapsLock");
        if (read(2, Keys.RightWin) != 0xe7) different.Add("Windows 基本の右 Windows キー");
        string keys = different.Count == 0
            ? "Mac と Windows の基本レイヤーの CapsLock、Windows 基本の右 Windows キーは出荷時の割り当てです。"
            : $"出荷時の割り当てと異なるキーがあります。{string.Join("、", different)}。";
        return keys + "\n" + (used == 0 ? "マクロはすべて空です。" : $"登録済みのマクロが {used} 件残っています。");
    }
}
