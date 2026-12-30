using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using KeymapNavi.Keymap;

namespace KeymapNavi.Macro;

internal sealed class InputWindow : Window
{
    readonly InputRecording recording = new();
    public IReadOnlyList<Step> Recorded => recording.Steps;
    readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 16, 0, 0) };

    readonly Func<Position[]> pressedKeys;
    readonly LayerInput layer;
    readonly DispatcherTimer poll = new() { Interval = TimeSpan.FromMilliseconds(15) };

    public InputWindow(Via connection) : this(connection.PressedKeys,
        new LayerInput(connection.BaseLayer(), connection.Read)) { }

    internal InputWindow(Func<Position[]> pressedKeys, LayerInput layer)
    {
        this.pressedKeys = pressedKeys;
        this.layer = layer;
        Title = "キー操作してください";
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Width = 460;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        FontSize = 16;
        var guide = new TextBlock
        {
            Text = "Fn＋E や Alt＋Home などのキー操作を記録します。Esc を押しながら Enter で追加します。Alt＋F4 で取り消します。",
            TextWrapping = TextWrapping.Wrap, Focusable = true
        };
        AutomationProperties.SetName(guide, guide.Text);
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        Content = new StackPanel { Margin = new Thickness(22), Children = { guide, status } };
        InputMethod.SetIsInputMethodEnabled(this, false);
        Loaded += (_, _) => guide.Focus();
        AddHandler(PreviewKeyDownEvent, new KeyEventHandler(OnInput), true);
        AddHandler(PreviewKeyUpEvent, new KeyEventHandler(OnInput), true);
        poll.Tick += (_, _) => CheckLayer();
        Activated += (_, _) => poll.Start();
        Deactivated += (_, _) =>
        {
            poll.Stop();
            layer.Update([], recording, Announce);
            recording.ReleaseAll();
        };
        Closed += (_, _) => poll.Stop();
    }

    void Finish()
    {
        poll.Stop();
        recording.Finish();
        DialogResult = true;
    }

    bool CheckLayer()
    {
        if (!IsActive) return false;
        try
        {
            var down = pressedKeys();
            // Also recognize the physical chord if Windows misses a key event.
            if (down.Any(k => k.Name == "Escape") && down.Any(k => k.Name == "Enter"))
            {
                Finish();
                return true;
            }
            return layer.Update(down, recording, Announce);
        }
        catch (Exception ex) when (MacroWindow.Failed(ex))
        {
            poll.Stop();
            MessageBox.Show(this, $"キーの読み取りを中止しました。{ex.Message}", Title);
            DialogResult = false;
            return true;
        }
    }

    void Announce(string text)
    {
        status.Text = text;
        UIElementAutomationPeer.CreatePeerForElement(status)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    void OnInput(object sender, KeyEventArgs e)
    {
        Key key = e.Key switch
        {
            Key.System => e.SystemKey,
            Key.ImeProcessed => e.ImeProcessedKey,
            _ => e.Key
        };
        e.Handled = true;
        bool down = e.RoutedEvent == PreviewKeyDownEvent;
        byte code = ToCode(key);
        if (down && (recording.CompletesChord(code)
            || (key == Key.Enter && e.KeyboardDevice.IsKeyDown(Key.Escape))
            || (key == Key.Escape && e.KeyboardDevice.IsKeyDown(Key.Enter))))
        {
            Finish();
            return;
        }
        if (down && key == Key.F4 && e.KeyboardDevice.Modifiers.HasFlag(ModifierKeys.Alt))
        {
            DialogResult = false;
            return;
        }
        if (down && (e.IsRepeat || CheckLayer())) return;
        if (layer.Owns(code)) return;
        if (code == 0)
        {
            if (!down) return;
            Announce($"このキーは記録できません。{key}");
        }
        else if (down)
        {
            recording.Press(code);
            Announce(Keys.Describe(code));
        }
        else
        {
            recording.Release(code);
            if (Recorded.Count == 0) return;
            Announce($"{Recorded.Count} 操作、{Recorded[^1]}");
        }
    }

    // Windows virtual keys on a Japanese keyboard to the basic key codes used by Step.
    static byte ToCode(Key key) => (byte)(key switch
    {
        >= Key.A and <= Key.Z => 4 + (key - Key.A),
        >= Key.D1 and <= Key.D9 => 30 + (key - Key.D1),
        >= Key.F1 and <= Key.F12 => 58 + (key - Key.F1),
        >= Key.NumPad1 and <= Key.NumPad9 => 89 + (key - Key.NumPad1),
        Key.D0 => 39, Key.Enter => 40, Key.Escape => 41, Key.Back => 42, Key.Tab => 43,
        Key.Space => 44, Key.OemMinus => 45, Key.Oem7 => 46, Key.Oem3 => 47,
        Key.Oem4 => 48, Key.Oem6 => 49, Key.OemPlus => 51, Key.Oem1 => 52,
        Key.OemComma => 54, Key.OemPeriod => 55, Key.Oem2 => 56, Key.CapsLock => 57,
        Key.PrintScreen => 70, Key.Scroll => 71, Key.Pause => 72, Key.Insert => 73,
        Key.Home => 74, Key.PageUp => 75, Key.Delete => 76, Key.End => 77, Key.PageDown => 78,
        Key.Right => 79, Key.Left => 80, Key.Down => 81, Key.Up => 82,
        Key.NumLock => 83, Key.Divide => 84, Key.Multiply => 85, Key.Subtract => 86,
        Key.Add => 87, Key.NumPad0 => 98, Key.Decimal => 99, Key.Apps => 101,
        Key.Oem102 => 135, Key.KanaMode => 136, Key.Oem5 => 137,
        Key.ImeConvert => 138, Key.ImeNonConvert => 139,
        Key.LeftCtrl => 224, Key.LeftShift => 225, Key.LeftAlt => 226, Key.LWin => 227,
        Key.RightCtrl => 228, Key.RightShift => 229, Key.RightAlt => 230, Key.RWin => 231,
        _ => 0
    });
}
