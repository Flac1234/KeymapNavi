using System.IO;
using System.Windows;
using KeymapNavi.Keymap;

namespace KeymapNavi.Backlight;

public partial class BacklightWindow : Window
{
    static readonly string[] WhiteEffects = [
        "常時点灯", "ゆっくり明滅", "風車状の光帯", "らせん状の光帯", "左右に移動", "上下に移動",
        "外側から中心へ", "二つの回転灯", "押したキーが光る", "打鍵で広く光る", "打鍵で交差する光",
        "打鍵で広がる波紋", "左右の波", "上下の波"];
    static readonly string[] RgbEffects = [
        "常時点灯", "ゆっくり明滅", "らせん状の光帯", "全体の色が変化", "左右に移動", "上下に移動",
        "虹色の山形", "外側から中心へ", "外側から二つの中心へ", "風車", "らせん", "二つの回転灯",
        "虹色の回転灯", "多色の雨粒", "光の雨", "打鍵頻度で色が変化", "デジタルレイン",
        "押したキーが光る", "打鍵で広く光る", "打鍵で交差する光", "打鍵で広がる虹色の波紋", "打鍵で広がる単色の波紋"];
    static readonly string[] Colors = ["赤", "橙", "黄", "黄緑", "緑", "青緑", "水色", "空色", "青", "紫", "赤紫", "桃色"];
    readonly Controller controller;
    readonly Lighting initial;
    readonly int[] modes;

    static bool Failed(Exception e) => e is IOException or TimeoutException or UnauthorizedAccessException or InvalidOperationException;

    internal static void Open(Window owner, Keyboard keyboard)
    {
        try
        {
            using var via = new Via(keyboard.Id);
            via.BaseLayer();
            new BacklightWindow(new Controller(via.Exchange))
                { Owner = owner, Title = $"バックライト - {keyboard.Name}" }.ShowDialog();
        }
        catch (Exception e) when (Failed(e)) { MessageBox.Show(owner, e.Message, "バックライトを開けません"); }
    }

    internal BacklightWindow(Controller controller)
    {
        this.controller = controller;
        initial = controller.Read();
        InitializeComponent();
        bool rgb = controller.IsRgb;
        Description.Text = rgb ? "RGB バックライト。エフェクトによっては色や速度が反映されません。"
            : "白色バックライト。カラーとサチュレーションは変更できません。";
        System.Windows.Automation.AutomationProperties.SetHelpText(Power, Description.Text);
        Power.IsChecked = initial.Effect != 0;
        var effects = rgb ? RgbEffects : WhiteEffects;
        modes = Enumerable.Range(1, effects.Length).ToArray();
        if (initial.Effect > effects.Length) modes = [.. modes, initial.Effect];
        EffectBox.ItemsSource = modes.Select(i => i <= effects.Length ? effects[i-1] : $"本体固有の効果 {i}").ToArray();
        EffectBox.SelectedIndex = initial.Effect == 0 ? 0 : Array.IndexOf(modes, initial.Effect);
        var levels = Enumerable.Range(0, 256).ToArray();
        Brightness.ItemsSource = Speed.ItemsSource = levels;
        Brightness.SelectedIndex = initial.Brightness;
        Speed.SelectedIndex = initial.Speed;
        Hue.IsEnabled = Saturation.IsEnabled = rgb;
        if (rgb)
        {
            Hue.ItemsSource = levels.Select(i => $"{i} {Colors[((i * 12 + 128) / 256) % 12]}").ToArray();
            Saturation.ItemsSource = levels;
            Hue.SelectedIndex = initial.Hue;
            Saturation.SelectedIndex = initial.Saturation;
        }
        else
        {
            Hue.Items.Add("非対応");
            Saturation.Items.Add("非対応");
            Hue.SelectedIndex = Saturation.SelectedIndex = 0;
        }
        Timer.IsEnabled = initial.Timeout.HasValue && initial.Sleep >= 60;
        Timer.Text = initial.Timeout?.ToString() ?? "非対応";
        Hint.Text = Timer.IsEnabled ? $"無線接続で操作しない時間を5～{initial.Sleep}秒で指定します。本体のスリープ時間は変わりません。"
            : "このファームウェアでは自動消灯時間を変更できません。";
        System.Windows.Automation.AutomationProperties.SetHelpText(Timer, Hint.Text);
    }

    void SaveClick(object sender, RoutedEventArgs e)
    {
        var next = initial;
        if (Timer.IsEnabled)
        {
            if (!int.TryParse(Timer.Text, out int seconds) || seconds < 5 ||
                (seconds > initial.Sleep && seconds != initial.Timeout))
            {
                MessageBox.Show(this, $"自動消灯は5～{initial.Sleep}秒の整数で入力してください。", "自動消灯");
                Timer.Focus();
                Timer.SelectAll();
                return;
            }
            next = next with { Timeout = seconds };
        }
        next = Power.IsChecked == true ? next with {
            Effect = modes[EffectBox.SelectedIndex], Brightness = Brightness.SelectedIndex, Speed = Speed.SelectedIndex,
            Hue = controller.IsRgb ? Hue.SelectedIndex : 0, Saturation = controller.IsRgb ? Saturation.SelectedIndex : 0
        } : next with { Effect = 0 };
        if (next == initial) { Close(); return; }
        string summary = next.Effect == 0 ? "オフ" :
            $"オン、{EffectBox.SelectedItem}、明るさ {next.Brightness}、速度 {next.Speed}";
        if (next.Effect != 0 && controller.IsRgb)
            summary += $"、カラー {Hue.SelectedItem}、彩度 {next.Saturation}";
        if (next.Timeout is int timeout) summary += $"\n無線時の自動消灯 {timeout}秒";
        if (MessageBox.Show(this, $"バックライト　{summary}\nキーボード本体に保存しますか？", Title,
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        try
        {
            controller.Save(initial, next);
            MessageBox.Show(this, "本体に保存し、設定値を確認しました。", Title);
            Close();
        }
        catch (Exception ex) when (Failed(ex))
        {
            MessageBox.Show(this, ex.Message + "\n一部の変更が反映されている可能性があります。画面を開き直して確認してください。", "保存を確認できません");
        }
    }
}

