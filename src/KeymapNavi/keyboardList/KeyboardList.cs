using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace KeymapNavi;

public partial class KeyboardGrid : DataGrid
{
    public KeyboardGrid() => InitializeComponent();

    internal void Select(Keyboard? item)
    {
        SelectedItem = item;
        if (item == null) return;
        ScrollIntoView(item);
        CurrentCell = new DataGridCellInfo(item, Columns[0]);
    }
}

public partial class AddKeyboard : Window
{
    internal Keyboard? Choice => Candidates.SelectedItem as Keyboard;

    internal AddKeyboard(List<Keyboard> options)
    {
        InitializeComponent();
        Candidates.ItemsSource = options;
        Candidates.Select(options.FirstOrDefault());
        Accept.IsEnabled = options.Count > 0;
        Hint.Text = Accept.IsEnabled ? "追加するキーボードを上下矢印キーで選び、Enter キーで追加します。"
            : "追加できる機器がありません。登録済みの機器は表示されません。USB 有線接続を確認してください。";
        if (!Accept.IsEnabled) Title = "機器追加 - 追加できる機器がありません";
        Loaded += (_, _) => { if (Accept.IsEnabled) Candidates.Focus(); };
        Candidates.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && Choice != null) { e.Handled = true; DialogResult = true; }
        };
    }

    private void Confirm(object sender, RoutedEventArgs e)
    {
        if (Choice != null) DialogResult = true;
    }
}

public partial class MainWindow
{
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KeymapNavi", "keyboards.json");
    private Dictionary<string, string> saved = new();
    private Keyboard? Selected => Devices.SelectedItem as Keyboard;

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            if (File.Exists(FilePath))
                saved = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(FilePath)) ?? new();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Tools.IsEnabled = false;
            Announce($"登録情報を読み込めませんでした。{ex.Message}");
            return;
        }
        await RefreshAsync();
    }

    private async void RefreshClick(object sender, RoutedEventArgs e) => await RefreshAsync();
    private async void AddClick(object sender, RoutedEventArgs e) => await RefreshAsync(true);

    private async Task RefreshAsync(bool adding = false)
    {
        Tools.IsEnabled = Actions.IsEnabled = Devices.IsEnabled = false;
        Announce("接続機器を確認中です。");
        try
        {
            var found = await Task.Run(KeyboardScanner.Scan);
            var id = Selected?.Id;
            if (adding)
            {
                var registered = Match(found).Values.Select(k => k.Id).ToHashSet();
                var dialog = new AddKeyboard(found.Where(k => !saved.ContainsKey(k.Id) && !registered.Contains(k.Id)).ToList()) { Owner = this };
                if (dialog.ShowDialog() == true && dialog.Choice is Keyboard choice &&
                    Save(new(saved) { [choice.Id] = choice.Name })) id = choice.Id;
            }
            Display(found, id);
        }
        catch (Exception ex)
        {
            Display([], Selected?.Id);
            Announce($"機器を確認できませんでした。{ex.Message}");
        }
        finally
        {
            Tools.IsEnabled = Devices.IsEnabled = true;
            UpdateControls();
            if (Selected != null) Devices.Focus();
            else Tools.Children[adding ? 1 : 0].Focus();
        }
    }

    // A different port or transport can change the HID path. Match by name only when unambiguous.
    private Dictionary<string, Keyboard> Match(List<Keyboard> found)
    {
        var matches = new Dictionary<string, Keyboard>();
        foreach (var (id, name) in saved)
        {
            var exact = found.FirstOrDefault(k => k.Id == id);
            if (exact != null) { matches[id] = exact; continue; }
            var candidates = found.Where(k => k.Name == name && !saved.ContainsKey(k.Id)).ToList();
            matches[id] = candidates.Count == 1 && saved.Values.Count(n => n == name) == 1
                ? candidates[0] : new Keyboard(id, name);
        }
        // Link reports its own identity, not the paired keyboard. Prefer direct matches.
        var links = found.Where(k => k.IsLink).ToList();
        var keyboards = saved.Where(p => p.Value.StartsWith("Keychron ", StringComparison.OrdinalIgnoreCase)).ToList();
        if (links.Count == 1 && keyboards.Count == 1 && keyboards[0].Value == "Keychron K1 Max"
            && matches[keyboards[0].Key].Connection == "未接続")
            matches[keyboards[0].Key] = links[0] with { Name = keyboards[0].Value };
        return matches;
    }

    private void Display(List<Keyboard> found, string? id)
    {
        var rows = Match(found).Select(pair => pair.Value with { Id = pair.Key }).ToList();
        Devices.ItemsSource = rows;
        Devices.Select(rows.FirstOrDefault(k => k.Id == id) ?? rows.FirstOrDefault());
        Announce(rows.Count == 0 ? "登録機器はありません。「機器追加」で登録してください。"
            : $"登録 {rows.Count} 台、検出 {rows.Count(k => k.Connection != "未接続")} 台。{Availability()}");
    }

    private void RemoveClick(object sender, RoutedEventArgs e)
    {
        if (Selected is not Keyboard device || MessageBox.Show(this,
            $"{device.Name} を一覧から削除しますか？ キーボード本体の設定は変わりません。",
            "機器削除", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        var next = new Dictionary<string, string>(saved);
        next.Remove(device.Id);
        if (!Save(next)) return;
        Display(Devices.Items.Cast<Keyboard>().ToList(), null);
        if (Selected != null) Devices.Focus();
        else Tools.Children[1].Focus();
    }

    private bool Save(Dictionary<string, string> entries)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath + ".tmp", JsonSerializer.Serialize(entries));
            File.Move(FilePath + ".tmp", FilePath, true);
            saved = entries;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, ex.Message, "登録情報を保存できませんでした");
            return false;
        }
    }

    private string Availability() => Selected?.Connection == Keyboard.Receiver
        ? "2.4GHzレシーバーを検出しました。本体との通信は未確認です。設定にはUSB有線接続が必要です。"
        : Selected?.CanConfigure == true ? $"USB 有線接続。キー割り当て、マクロ、バックライト、設定のエクスポート、設定のインポート、{(Firmware.USB.Updater.Supports(Selected) ? "ファームウェアアップデート、" : "")}初期化を選べます。"
        : "設定には VIA 通信が可能な USB 有線接続が必要です。";

    private void SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!Devices.IsEnabled) return;
        UpdateControls();
        if (Selected != null) Announce($"{Selected}。{Availability()}");
    }

    private void UpdateControls()
    {
        Remove.IsEnabled = Selected != null;
        Actions.IsEnabled = Selected?.CanConfigure == true;
        FirmwareButton.IsEnabled = Firmware.USB.Updater.Supports(Selected);
    }
}

