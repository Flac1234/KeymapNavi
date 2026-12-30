namespace KeymapNavi.Keymap;

internal record Choice(string Name, int Code)
{
    public override string ToString() => Name;
}

internal record Position(string Name, int Row, int Column)
{
    public override string ToString() => Name;
}

internal static class Keys
{
    public static readonly string[] LayerNames = ["Mac 基本", "Mac Fn", "Windows 基本", "Windows Fn"];
    public const int Fn = 0x5220, Menu = 0x0243; // Shift + F10
    public static readonly Choice[] Media = [
        new("再生／一時停止", 0xae), new("停止", 0xad), new("次の曲", 0xab), new("前の曲", 0xac),
        new("画面を明るく", 0xbd), new("画面を暗く", 0xbe), new("音量を上げる", 0xa9),
        new("音量を下げる", 0xaa), new("ミュート", 0xa8), new("電卓", 0xb2),
        new("デフォルトのブラウザを開く", 0xb5)]; // KC_WWW_HOME
    public static readonly Choice[] Functions = [
        new("コピー", 0x106), new("貼り付け", 0x119), new("切り取り", 0x11b),
        new("元に戻す", 0x11d), new("やり直し", 0x11c), new("すべて選択", 0x104),
        new("検索", 0x109), new("保存", 0x116), new("アプリケーション（Shift + F10）", Menu)];
    public static readonly List<Choice> Basic = [];
    public static readonly List<Position> Physical = [];
    public static readonly Position Caps, RightWin;

    static Keys()
    {
        void Add(int code, string names)
        {
            foreach (var name in names.Split(' ')) Basic.Add(new(name, code++));
        }
        Add(4, string.Join(" ", "ABCDEFGHIJKLMNOPQRSTUVWXYZ".ToCharArray()));
        Add(30, "1 2 3 4 5 6 7 8 9 0 Enter Escape Backspace Tab スペース マイナス へ（^） アットマーク 左角括弧 右角括弧");
        Add(51, "セミコロン コロン 半角／全角 コンマ ピリオド スラッシュ CapsLock");
        Add(58, string.Join(" ", Enumerable.Range(1,12).Select(i => $"F{i}")));
        Add(70, "PrintScreen ScrollLock Pause Insert Home PageUp Delete End PageDown 右矢印 左矢印 下矢印 上矢印");
        Add(83, "NumLock テンキー割る テンキー掛ける テンキーマイナス テンキープラス テンキーEnter テンキー1 テンキー2 テンキー3 テンキー4 テンキー5 テンキー6 テンキー7 テンキー8 テンキー9 テンキー0 テンキー小数点");
        Add(101, "アプリケーション");
        Add(135, "ろ（バックスラッシュ） カタカナ／ひらがな 円記号 変換 無変換");
        Add(224, "左Ctrl 左Shift 左Alt 左Windows 右Ctrl 右Shift 右Alt 右Windows");
        Add(0x0c6b, "Copilot（Win＋Shift＋F23）");
        Add(Fn, "Fn");
        Add(1, "下位レイヤーを使用");
        Add(0, "無効");

        // K1 Max JIS matrix, in physical reading order. PageUp and Enter cross rows.
        void Row(int row, params int[] codes)
        {
            for (int col = 0; col < codes.Length; col++)
            {
                int code = codes[col];
                if (code < 0) continue;
                Physical.Add(new(Describe(code), row, col));
            }
        }
        Row(0, 41,-1,58,59,60,61,62,63,64,65,66,67,68,69,70,0x7e09,0x7805);
        Row(1, 53,30,31,32,33,34,35,36,37,38,39,45,46,137,42,73,74);
        Physical.Add(new(Describe(75),3,12));
        Row(2, 43,20,26,8,21,23,28,24,12,18,19,47,48,40,76,77,78);
        Row(3, 57,4,22,7,9,10,11,13,14,15,51,52,-1,49);
        Row(4, 225,-1,29,27,6,25,5,17,16,54,55,56,135,229,-1,82);
        Row(5, 224,227,226,139,-1,-1,44,-1,-1,138,230,231,Fn,228,80,81,79);
        Caps = Physical.Single(p => p.Row == 3 && p.Column == 0);
        RightWin = Physical.Single(p => p.Row == 5 && p.Column == 11);
    }

    public static int FnFor(int layer) => Fn + (layer | 1);
    public static string Describe(int code) => code switch
    {
        Fn+1 or Fn+3 => "Fn",
        0x7e09 => "音声アシスタント（Cortana）",
        0x7805 => "バックライト切り替え",
        _ => Basic.Concat(Media).Concat(Functions).FirstOrDefault(c => c.Code == code)?.Name ?? $"コード 0x{code:X4}"
    };
}
