using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Windows.Input;

namespace KeymapNavi.Keymap;

public partial class KeymapWindow : Window
{
    readonly Via via;
    int basicLayer, capsCode, menuCode, currentCode;
    bool switching;

    static bool CommunicationError(Exception ex) =>
        ex is IOException or TimeoutException or UnauthorizedAccessException or InvalidOperationException;

    internal static void Open(Window owner, Keyboard keyboard)
    {
        try
        {
            using var connection = new Via(keyboard.Id);
            new KeymapWindow(connection) { Owner = owner, Title = $"キー割り当て - {keyboard.Name}" }.ShowDialog();
        }
        catch (Exception ex) when (CommunicationError(ex))
        {
            MessageBox.Show(owner, ex.Message, "キー割り当てを開けません");
        }
    }

    KeymapWindow(Via connection)
    {
        InitializeComponent();
        via = connection;
        Layers.ItemsSource = Keys.LayerNames;
        SourceKey.ItemsSource = Keys.Physical;
        SourceKey.SelectedIndex = 0;
        IEnumerable<Choice>[] lists = [Keys.Basic, Keys.Media, Keys.Functions];
        foreach (TabItem tab in Categories.Items)
        {
            var combo = new ComboBox { ItemsSource = lists[Categories.Items.IndexOf(tab)], SelectedIndex = 0 };
            AutomationProperties.SetName(combo, $"変更先キー、{tab.Header}");
            tab.Content = combo;
        }
        LoadBasic();
        Pages.SelectionChanged += ChangePage;
        Layers.SelectionChanged += (_, _) => RefreshKey();
        SourceKey.SelectionChanged += (_, _) => RefreshKey();
        Closing += (_, e) =>
        {
            if (Pages.SelectedIndex == 0 && !Attempt(SaveBasic))
                e.Cancel = MessageBox.Show(this, "未保存の変更を破棄して閉じますか？", Title,
                    MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes;
        };
        Loaded += (_, _) => ((TabItem)Pages.Items[0]).Focus();
    }

    bool Attempt(Action action)
    {
        try { action(); return true; }
        catch (Exception ex) when (CommunicationError(ex))
        {
            MessageBox.Show(this, $"処理を確認できません。USB接続と本体の設定をご確認ください。\n{ex.Message}", Title);
            return false;
        }
    }

    void LoadBasic()
    {
        int layer = via.BaseLayer();
        int caps = via.Read(layer, Keys.Caps), menu = via.Read(layer+1, Keys.RightWin);
        basicLayer = layer;
        capsCode = caps;
        menuCode = menu;
        SystemName.Text = $"{Layers.Items[layer]} と Fn レイヤーの設定";
        Caps.IsChecked = caps == Keys.FnFor(layer);
        MenuKey.IsChecked = menu == Keys.Menu;
    }

    void SaveBasic()
    {
        void Apply(CheckBox box, int layer, Position key, ref int previous, int on, int off)
        {
            bool enabled = box.IsChecked == true;
            if (enabled == (previous == on)) return;
            int next = enabled ? on : off;
            via.Save(layer, key, previous, next);
            previous = next;
        }
        Apply(Caps, basicLayer, Keys.Caps, ref capsCode, Keys.FnFor(basicLayer), 57);
        Apply(MenuKey, basicLayer+1, Keys.RightWin, ref menuCode, Keys.Menu, 1);
    }

    void ChangePage(object sender, SelectionChangedEventArgs e)
    {
        if (switching || e.OriginalSource != Pages) return;
        switching = true;
        try
        {
            if (!Attempt(() =>
            {
                if (Pages.SelectedIndex == 0) LoadBasic();
                else
                {
                    SaveBasic();
                    Layers.SelectedIndex = via.BaseLayer();
                }
            })) Pages.SelectedIndex = 1 - Pages.SelectedIndex;
        }
        finally { switching = false; }
        RefreshKey();
    }

    Position SelectedKey => (Position)SourceKey.SelectedItem;

    void RefreshKey()
    {
        if (switching || Pages.SelectedIndex != 1) return;
        SaveButton.IsEnabled = false;
        Current.Text = "現在の割り当てを取得できません";
        AutomationProperties.SetHelpText(SourceKey, Current.Text);
        if (!Attempt(() => currentCode = via.Read(Layers.SelectedIndex, SelectedKey))) return;
        Current.Text = $"現在の割り当て、{Keys.Describe(currentCode)}";
        AutomationProperties.SetHelpText(SourceKey, Current.Text);
        UIElementAutomationPeer.CreatePeerForElement(Current)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        SaveButton.IsEnabled = true;
    }

    void Save(object sender, RoutedEventArgs e)
    {
        var combo = (ComboBox)((TabItem)Categories.SelectedItem).Content;
        var choice = (Choice)combo.SelectedItem;
        int layer = Layers.SelectedIndex;
        int code = choice.Code == Keys.Fn ? Keys.FnFor(layer) : choice.Code;
        string change = $"{Layers.SelectedItem}、{SelectedKey}。{Current.Text}。変更先、{choice}。";
        if (MessageBox.Show(this, change + "\nキーボードに保存しますか？", Title,
            MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        if (Attempt(() => via.Save(layer, SelectedKey, currentCode, code)))
            MessageBox.Show(this, "キーボードに保存しました。", Title);
        RefreshKey();
    }

    void Capture(object sender, RoutedEventArgs e)
    {
        var cancel = new Button { Content = "キャンセル", Margin = new Thickness(20), Padding = new Thickness(8) };
        var prompt = new Window
        {
            Owner = this, Title = "変更するキーを押してください", FontSize = 16,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.NoResize,
            Content = new StackPanel { Children = {
                new TextBlock { Text = "変更するキーを押してください（30 秒以内）", Margin = new Thickness(20) }, cancel } }
        };
        cancel.Click += (_, _) => prompt.Close();
        prompt.PreviewKeyDown += (_, args) =>
        {
            if (args.SystemKey == Key.F4 && System.Windows.Input.Keyboard.Modifiers == ModifierKeys.Alt) return;
            args.Handled = true;
        };
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15) };
        var deadline = DateTime.UtcNow.AddSeconds(30);
        bool ready = false;
        Position? key = null;
        timer.Tick += (_, _) =>
        {
            if (DateTime.UtcNow >= deadline)
            {
                prompt.Close();
                MessageBox.Show(this, "キーを検出できませんでした。変更元の一覧からも選択できます。", Title);
                return;
            }
            try
            {
                var down = via.Pressed();
                if (down == null) ready = true;
                else if (ready) { key = down; prompt.Close(); }
            }
            catch (Exception ex) when (CommunicationError(ex))
            {
                prompt.Close();
                MessageBox.Show(this, ex.Message, "キーを検出できません");
            }
        };
        prompt.Loaded += (_, _) => timer.Start();
        prompt.Closed += (_, _) => timer.Stop();
        prompt.ShowDialog();
        if (key != null) SourceKey.SelectedItem = key;
        SourceKey.Focus();
    }
}
