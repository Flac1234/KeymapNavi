using KeymapNavi.Keymap;

namespace KeymapNavi.Macro;

internal record FnChoice(Position Key)
{
    public override string ToString() => $"Fn＋{Key}";
}

internal sealed class LayerInput(int layer, Func<int, Position, int> read)
{
    readonly Dictionary<Position, int> basic = [];
    readonly Dictionary<Position, byte[]> active = [];
    Position[] previous = [];

    int BaseCode(Position key)
    {
        if (!basic.TryGetValue(key, out int code)) basic[key] = code = read(layer, key);
        return code;
    }

    public byte[] Resolve(Position key)
    {
        int code = read(layer + 1, key);
        if (code == 1) code = BaseCode(key);
        if (code is >= 4 and <= 255) return [(byte)code];
        // QMK modified keys store the modifier mask above the basic key code.
        if (code is >= 0x100 and < 0x2000 && (code & 255) >= 4)
        {
            int start = (code & 0x1000) == 0 ? 224 : 228;
            return [.. Enumerable.Range(0, 4).Where(i => (code & (256 << i)) != 0)
                .Select(i => (byte)(start + i)), (byte)code];
        }
        throw new FormatException($"Fn＋{key} の割り当て「{Keys.Describe(code)}」は本体のマクロに記録できません。");
    }

    public static IEnumerable<Step> Expand(string? source, byte[] codes, int action)
    {
        Step Make(int mode, byte code) => Step.Key(mode, code, source);
        if (action != 3)
            foreach (byte mod in codes.SkipLast(1)) yield return Make(2, mod);
        yield return Make(action, codes[^1]);
        if (action != 2)
            foreach (byte mod in codes.SkipLast(1).Reverse()) yield return Make(3, mod);
    }

    public bool Update(Position[] down, InputRecording recording, Action<string> announce)
    {
        bool fn = down.Any(k => BaseCode(k) == Keys.FnFor(layer));
        foreach (var key in active.Keys.Except(down).ToArray())
        {
            var codes = active[key];
            active.Remove(key);
            foreach (byte code in codes.Reverse())
                if (!Owns(code)) recording.Release(code);
        }
        if (fn)
        {
            foreach (var key in down.Except(previous).Where(k => BaseCode(k) != Keys.FnFor(layer)))
            {
                try
                {
                    var codes = Resolve(key);
                    active[key] = codes;
                    foreach (byte code in codes) recording.Press(code, $"Fn＋{key}");
                    announce($"Fn＋{key}、{string.Join("＋", codes.Select(c => Keys.Describe(c)))}");
                }
                catch (FormatException ex)
                {
                    active[key] = [];
                    announce(ex.Message);
                }
            }
        }
        previous = down;
        return fn;
    }

    public bool Owns(byte code) => active.Values.Any(keys => keys.Contains(code));
}
