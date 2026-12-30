using System.IO;
using System.Windows;
using System.Windows.Controls;
using KeymapNavi.Keymap;

namespace KeymapNavi.Macro;

public partial class MacroWindow : Window
{
    readonly Bank bank;
    int current;
    bool dirty;

    internal static bool Failed(Exception e) => e is IOException or TimeoutException or UnauthorizedAccessException or InvalidOperationException;

    internal static void Open(Window owner, Keyboard keyboard)
    {
        try
        {
            using var via = new Via(keyboard.Id);
            via.BaseLayer();
            new MacroWindow(via, keyboard.Id, new Bank(via.Query, Bank.Count(via)))
                { Owner = owner, Title = $"マクロ - {keyboard.Name}" }.ShowDialog();
        }
        catch (Exception e) when (Failed(e)) { MessageBox.Show(owner, e.Message, "マクロを開けません"); }
    }

    MacroWindow(Via via, string device, Bank bank)
    {
        InitializeComponent();
        this.bank = bank;
        Mode.ItemsSource = Step.Actions;
        Mode.SelectedIndex = 0;
        Mode.SelectionChanged += (_, _) =>
        {
            bool wait = Mode.SelectedIndex == 3;
            ModifiersBox.Visibility = Mode.SelectedIndex == 0 ? Visibility.Visible : Visibility.Collapsed;
            Delay.Visibility = wait ? Visibility.Visible : Visibility.Collapsed;
            KeyList.Visibility = wait ? Visibility.Collapsed : Visibility.Visible;
        };
        KeyList.ItemsSource = Keys.Basic.Where(k => k.Code is >= 4 and <= 255).Cast<object>()
            .Concat(Keys.Physical.Select(k => new FnChoice(k))).ToArray();
        KeyList.SelectedIndex = 0;
        for (int i = 0; i < bank.Slots.Length; i++) Slot.Items.Add(NameFor(i));
        Slot.SelectionChanged += (_, _) =>
        {
            if (Slot.SelectedIndex < 0 || Slot.SelectedIndex == current) return;
            if (dirty && !Confirm("未保存の変更を破棄して移動しますか？"))
                Slot.SelectedIndex = current;
            else LoadSlot(Slot.SelectedIndex);
        };
        Slot.SelectedIndex = 0;
        LoadSlot(0);
        InitializeKeys(via, device);
        Loaded += (_, _) => ((TabItem)Pages.Items[0]).Focus();
        Closing += (_, e) => e.Cancel = dirty && !Confirm("未保存の変更を破棄して閉じますか？");
    }

    string NameFor(int i) => $"マクロ {i}、{(bank.Slots[i].Length == 0 ? "空き" : "登録済み")}";
    bool Confirm(string prompt) => MessageBox.Show(this, prompt, Title, MessageBoxButton.YesNo,
        MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

    void LoadSlot(int index)
    {
        current = index;
        Steps.Items.Clear();
        foreach (var step in Step.Decode(bank.Slots[index])) Steps.Items.Add(step);
        Steps.SelectedIndex = Steps.Items.Count-1;
        dirty = false;
    }

    void Append(object sender, RoutedEventArgs e)
    {
        if (Mode.SelectedIndex == 3)
        {
            if (!Step.TrySeconds(Delay.Text, out int ms))
            {
                MessageBox.Show(this, "待機時間は 0.001～9.999 秒の範囲で小数第3位までで入力してください。");
                Delay.Focus();
                return;
            }
            AppendSteps([Step.Delay(ms)]);
        }
        else
        {
            try
            {
                var fn = KeyList.SelectedItem as FnChoice;
                byte[] codes = fn == null ? [(byte)((Choice)KeyList.SelectedItem).Code]
                    : new LayerInput(connection.BaseLayer(), connection.Read).Resolve(fn.Key);
                var boxes = Modifiers.Children.Cast<CheckBox>().ToArray();
                if (Mode.SelectedIndex == 0)
                    codes = boxes.Select((box, i) => (box, i)).Where(p => p.box.IsChecked == true)
                        .Select(p => (byte)(224 + p.i)).Concat(codes).Distinct().ToArray();
                AppendSteps(LayerInput.Expand(fn?.ToString(), codes, Mode.SelectedIndex + 1).ToArray());
                foreach (var box in boxes) box.IsChecked = false;
            }
            catch (Exception ex) when (Failed(ex) || ex is FormatException)
            {
                MessageBox.Show(this, ex.Message, Title);
                return;
            }
        }
        Mode.Focus();
    }

    void RecordInput(object sender, RoutedEventArgs e)
    {
        InputWindow dialog;
        try { dialog = new InputWindow(connection) { Owner = this }; }
        catch (Exception ex) when (Failed(ex)) { MessageBox.Show(this, ex.Message, Title); return; }
        if (dialog.ShowDialog() != true || dialog.Recorded.Count == 0) return;
        AppendSteps(dialog.Recorded);
        Steps.Focus();
    }

    void AppendSteps(IReadOnlyList<Step> added)
    {
        foreach (var step in added) Steps.Items.Add(step);
        Steps.SelectedIndex = Steps.Items.Count - 1;
        Steps.ScrollIntoView(Steps.SelectedItem);
        dirty = true;
    }

    void Move(object sender, RoutedEventArgs e)
    {
        int i = Steps.SelectedIndex;
        int delta = int.Parse((string)((Button)sender).Tag);
        int target = i+delta;
        if (i < 0 || target < 0 || target >= Steps.Items.Count) return;
        var step = Steps.Items[i];
        Steps.Items.RemoveAt(i);
        if (delta != 0) Steps.Items.Insert(target, step);
        Steps.SelectedIndex = Math.Min(target, Steps.Items.Count-1);
        dirty = true;
        Steps.Focus();
    }

    void Save(object sender, RoutedEventArgs e)
    {
        try { Write(Step.Encode(Steps.Items.Cast<Step>())); }
        catch (FormatException ex) { MessageBox.Show(this, ex.Message, Title); }
    }

    void Delete(object sender, RoutedEventArgs e) => Write([]);

    void Write(byte[] data)
    {
        string action = data.Length == 0 ? "削除" : $"保存（{Steps.Items.Count} 操作）";
        if (!Confirm($"本体のマクロ {current} を{action}しますか？\n完了までUSBを抜かないでください。")) return;
        try
        {
            bank.Save(current, data);
            LoadSlot(current);
            Slot.Items[current] = NameFor(current);
            Slot.SelectedIndex = current;
            MessageBox.Show(this, $"マクロ {current} を{action}しました。", Title);
            Slot.Focus();
        }
        catch (Exception ex) when (Failed(ex))
        {
            MessageBox.Show(this, $"保存を確認できません。{ex.Message}\n通信が中断した場合はマクロ全体が無効になることがあります。", Title);
        }
    }
}
