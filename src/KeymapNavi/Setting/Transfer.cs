using System.IO;
using System.Text.Json;
using System.Windows;
using Microsoft.Win32;
using KeymapNavi.Keymap;

namespace KeymapNavi.Setting;

internal static class Transfer
{
    public static void Run(Window owner, Keyboard device, bool import)
    {
        string title = import ? "設定のインポート" : "設定のエクスポート";
        FileDialog dialog = import ? new OpenFileDialog() : new SaveFileDialog
        {
            FileName = $"KeymapNavi-{DateTime.Now:yyyyMMdd-HHmmss}.json"
        };
        dialog.Title = $"{title} - {device.Name}";
        dialog.Filter = "KeymapNavi 設定ファイル (*.json)|*.json";
        dialog.DefaultExt = ".json";
        bool writing = false;
        try
        {
            if (dialog.ShowDialog(owner) != true) return;
            string path = dialog.FileName;
            var data = import ? Snapshot.Load(path) : null;
            using var via = new Via(device.Id);
            var session = new Session(via);
            if (data == null)
            {
                session.Original.Write(path);
                MessageBox.Show(owner, $"全4レイヤー、マクロ、バックライトを保存しました。\n{path}\nマクロの入力内容を含むため、ファイルの取り扱いにご注意ください。", title);
                return;
            }

            var apply = session.Prepare(data, out string summary);
            if (apply == null)
            {
                MessageBox.Show(owner, "本体と同じ設定です。変更はありません。", title);
                return;
            }
            string prompt = $"{device.Name}\n{path}\n{summary}\n信頼できるファイルだけを使用してください。完了までUSBケーブルを抜かないでください。\n本体の設定を上書きしますか？";
            if (MessageBox.Show(owner, prompt, title, MessageBoxButton.YesNo, MessageBoxImage.Warning,
                                MessageBoxResult.No) != MessageBoxResult.Yes) return;
            writing = true;
            apply();
            MessageBox.Show(owner, $"本体に保存し、変更内容を読み直して確認しました。\n{summary}", title);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TimeoutException
                                   or InvalidOperationException or JsonException or ArgumentException)
        {
            string reason = ex is JsonException ? "設定ファイルの形式が正しくありません。" : ex.Message;
            if (writing) reason += "\n一部が変更された可能性があります。本体の設定を確認してください。";
            MessageBox.Show(owner, reason, title + "に失敗しました", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
