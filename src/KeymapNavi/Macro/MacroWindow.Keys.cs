using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Threading;
using KeymapNavi.Keymap;

namespace KeymapNavi.Macro;

public partial class MacroWindow
{
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(15) };
    Assignments assignments = null!;
    Via connection = null!;
    BindingKey? pending;
    bool ready, loaded;
    int layer;
    readonly HashSet<Position> chord = [];

    void InitializeKeys(Via via, string device)
    {
        connection = via;
        assignments = new(device, via.Read, via.Save, Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KeymapNavi", "macro-keys.json"));
        Pages.SelectionChanged += (_, e) =>
        {
            if (e.OriginalSource != Pages || Pages.SelectedIndex != 1) return;
            TargetSlot.ItemsSource = Enumerable.Range(0, bank.Slots.Length).Select(NameFor).ToArray();
            TargetSlot.SelectedIndex = current;
            RefreshAssignments();
        };
        TargetSlot.SelectionChanged += (_, _) => ShowAssignment();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && Pages.SelectedIndex == 1 && !TargetSlot.IsDropDownOpen)
            {
                e.Handled = true;
                Close();
            }
        };
        Shortcut.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is Key.Tab or Key.Escape || e.SystemKey == Key.F4) return;
            e.Handled = true;
            if (loaded && !e.IsRepeat) CaptureKey();
        };
        Shortcut.GotKeyboardFocus += (_, _) =>
        {
            ready = false;
            chord.Clear();
            if (loaded) timer.Start();
        };
        Shortcut.LostKeyboardFocus += (_, _) => timer.Stop();
        Deactivated += (_, _) => { ready = false; chord.Clear(); };
        Closed += (_, _) => timer.Stop();
        timer.Tick += (_, _) => CaptureKey();
    }

    void RefreshAssignments()
    {
        loaded = false;
        try
        {
            layer = connection.BaseLayer();
            assignments.Reload();
            loaded = true;
        }
        catch (Exception ex) when (Failed(ex) || ex is JsonException)
        {
            MessageBox.Show(this, $"キー割り当てを取得できません。{ex.Message}", Title);
        }
        ShowAssignment();
    }

    void DisplayKey(string value)
    {
        Shortcut.Text = value;
        UIElementAutomationPeer.CreatePeerForElement(Shortcut)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    void ShowAssignment()
    {
        pending = null;
        ApplyKey.IsEnabled = ClearKey.IsEnabled = false;
        if (!loaded || TargetSlot.SelectedIndex < 0) { DisplayKey("未取得"); return; }
        var keys = assignments.Find(TargetSlot.SelectedIndex);
        ClearKey.IsEnabled = keys.Length > 0;
        DisplayKey(keys.Length == 0 ? "未設定" : string.Join("。", keys.Select(k => k.ToString())));
    }

    void CaptureKey()
    {
        if (!IsActive || !Shortcut.IsKeyboardFocused) return;
        try
        {
            var down = connection.PressedKeys();
            if (down.Length == 0)
            {
                ready = true;
                chord.Clear();
                return;
            }
            if (!ready || System.Windows.Input.Keyboard.IsKeyDown(Key.Tab)) return;
            int count = chord.Count;
            chord.UnionWith(down);
            if (count == chord.Count) return;
            pending = assignments.Capture(layer, chord);
            ApplyKey.IsEnabled = pending != null;
            DisplayKey(pending?.ToString() ?? "単独のキーまたは Fn とキーを押してください。");
        }
        catch (Exception ex) when (Failed(ex))
        {
            timer.Stop();
            loaded = false;
            ShowAssignment();
            MessageBox.Show(this, ex.Message, Title);
        }
    }

    void Assign(object sender, RoutedEventArgs e)
    {
        if (pending != null) ChangeAssignment(pending);
    }

    void Unassign(object sender, RoutedEventArgs e) => ChangeAssignment(null);

    void ChangeAssignment(BindingKey? target)
    {
        int slot = TargetSlot.SelectedIndex;
        string changes = assignments.DescribeChange(slot, target);
        if (changes.Length == 0) { ShowAssignment(); return; }
        string action = target == null ? "解除" : "設定";
        if (!Confirm($"マクロ {slot} のキー割り当てを{action}しますか？\n{changes}")) return;
        try
        {
            if (connection.BaseLayer() != layer) throw new IOException("OSスイッチが変更されました。");
            assignments.Apply(slot, target);
            ShowAssignment();
            MessageBox.Show(this, $"マクロ {slot} のキー割り当てを{action}しました。\n{changes}", Title);
        }
        catch (Exception ex) when (Failed(ex))
        {
            MessageBox.Show(this, $"処理が完了しませんでした。本体の設定を再確認してください。\n{ex.Message}\n変更予定の内容\n{changes}", Title);
            RefreshAssignments();
        }
        TargetSlot.Focus();
    }
}
