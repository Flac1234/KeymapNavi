using System.Text;
using KeymapNavi.Keymap;

namespace KeymapNavi.Macro;

internal record Step(string Label, byte[] Data)
{
    public override string ToString() => Label;
    public static readonly string[] Actions = ["単押し", "押す", "離す", "待機"];
    public static Step Key(int action, byte code, string? source = null) =>
        new($"{Actions[action-1]} {Keys.Describe(code)}" + (source == null ? "" : $"（{source}）"), [1, (byte)action, code]);

    public static bool TrySeconds(string value, out int ms)
    {
        ms = 0;
        if (!decimal.TryParse(value.Trim(), System.Globalization.NumberStyles.AllowDecimalPoint,
            System.Globalization.CultureInfo.InvariantCulture, out decimal seconds)
            || seconds is < 0.001m or > 9.999m || seconds * 1000 % 1 != 0) return false;
        ms = (int)(seconds * 1000);
        return true;
    }

    public static Step Delay(int ms) =>
        new($"待機 {ms / 1000m:0.###} 秒", [1, 4, .. Encoding.ASCII.GetBytes($"{ms}|")]);

    public static IEnumerable<Step> Decode(byte[] data)
    {
        int i = 0;
        while (i < data.Length)
        {
            int start = i;
            byte b = data[i++];
            if (b != 1)
            {
                yield return new(b is >= 33 and <= 126 ? $"文字 {(char)b}" : $"文字コード {b}", [b]);
                continue;
            }
            if (i+1 < data.Length && data[i] is >= 1 and <= 3)
            {
                yield return Key(data[i], data[i+1]);
                i += 2;
                continue;
            }
            if (i < data.Length && data[i++] == 4)
            {
                int end = Array.IndexOf(data, (byte)'|', i);
                if (end-i is >= 1 and <= 4 && int.TryParse(Encoding.ASCII.GetString(data, i, end-i), out int ms))
                {
                    i = end+1;
                    yield return new(Delay(ms).Label, data[start..i]);
                    continue;
                }
            }
            yield return new("未対応のデータ（編集不可）", data[start..]);
            yield break;
        }
    }

    public static byte[] Encode(IEnumerable<Step> steps)
    {
        HashSet<byte> held = [];
        foreach (var step in steps)
        {
            if (step.Label.StartsWith("未対応")) throw new FormatException("未対応のデータを含むため保存できません。");
            if (step.Data is [1, var action, var code] && (action switch
            {
                1 => held.Contains(code),
                2 => !held.Add(code),
                3 => !held.Remove(code),
                _ => false
            })) throw new FormatException($"操作の順序を確認してください。{step}");
        }
        if (held.Count > 0) throw new FormatException($"{Keys.Describe(held.First())} を離す操作を追加してください。");
        return steps.SelectMany(s => s.Data).ToArray();
    }
}
