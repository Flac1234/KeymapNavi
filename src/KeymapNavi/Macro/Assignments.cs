using System.IO;
using System.Text.Json;
using KeymapNavi.Keymap;

namespace KeymapNavi.Macro;

internal record BindingKey(int Layer, Position Key)
{
    public override string ToString() =>
        $"レイヤー {Layer}（{Keys.LayerNames[Layer]}）、{(Layer % 2 == 1 ? "Fn＋" : "")}{Key}";
}

internal sealed class Assignments(string device, Func<int, Position, int> read,
    Action<int, Position, int, int> save, string path)
{
    readonly Dictionary<BindingKey, int> codes = [];
    Dictionary<string, int> previous = [];

    public void Reload()
    {
        codes.Clear();
        if (File.Exists(path))
            previous = JsonSerializer.Deserialize<Dictionary<string, int>>(File.ReadAllText(path)) ?? [];
        for (int layer = 0; layer < Keys.LayerNames.Length; layer++)
            foreach (var key in Keys.Physical)
                codes[new(layer, key)] = read(layer, key);
    }

    public BindingKey[] Find(int slot) =>
        codes.Where(p => p.Value == Bank.First + slot).Select(p => p.Key).ToArray();

    public BindingKey? Capture(int layer, IEnumerable<Position> pressed)
    {
        var keys = pressed.Where(k => codes[new(layer, k)] != Keys.FnFor(layer)).ToArray();
        if (keys.Length != 1) return null;
        return new(layer + (pressed.Count() > 1 ? 1 : 0), keys[0]);
    }

    string Id(BindingKey k, int code) => $"{device}|{k.Layer}|{k.Key.Row}|{k.Key.Column}|{code}";

    int Restore(BindingKey key) => previous.GetValueOrDefault(Id(key, codes[key]), key.Layer % 2 == 1 ? 1 : 0);

    public string DescribeChange(int slot, BindingKey? target)
    {
        var changes = Find(slot).Where(k => k != target)
            .Select(k => $"{k}。マクロ {slot} から「{Keys.Describe(Restore(k))}」へ。").ToList();
        if (target != null && codes[target] != Bank.First + slot)
        {
            int old = codes[target];
            string name = IsMacro(old) ? $"マクロ {old - Bank.First}" : Keys.Describe(old);
            changes.Add($"{target}。「{name}」からマクロ {slot} へ。");
        }
        return string.Join("\n", changes);
    }

    static bool IsMacro(int code) => code is >= Bank.First and < Bank.First + 128;

    public void Apply(int slot, BindingKey? target)
    {
        var old = Find(slot).Where(k => k != target).ToArray();
        int code = Bank.First + slot;
        if (target != null && codes[target] != code)
        {
            int before = codes[target];
            previous[Id(target, code)] = IsMacro(before) ? Restore(target) : before;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(previous));
            File.Move(path + ".tmp", path, true);
            save(target.Layer, target.Key, before, code);
            codes[target] = code;
        }
        foreach (var key in old)
        {
            int restored = Restore(key);
            save(key.Layer, key.Key, code, restored);
            codes[key] = restored;
        }
    }
}
