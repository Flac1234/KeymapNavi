using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using KeymapNavi.Backlight;
using KeymapNavi.Keymap;
using KeymapNavi.Macro;

namespace KeymapNavi.Setting;

internal record Snapshot(string Format, int ProductId, bool Rgb, ushort[][] Layers,
                         byte[][] Macros, Lighting Backlight)
{
    public const string Current = "KeymapNavi-K1Max-JIS-1";
    record Backup(Snapshot Settings, string Sha256);
    static readonly JsonSerializerOptions Options = new()
    {
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        WriteIndented = true
    };

    string Checksum() => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(this)));

    public void Write(string path)
    {
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(new Backup(this, Checksum()), Options));
            File.Move(temp, path, true);
        }
        finally { File.Delete(temp); }
    }

    public static Snapshot Load(string path)
    {
        using var file = File.OpenRead(path);
        if (file.Length > 512 * 1024) throw new IOException("設定ファイルが大きすぎます。");
        var backup = JsonSerializer.Deserialize<Backup>(file, Options);
        if (backup?.Settings is not { Format: Current } data || data.Checksum() != backup.Sha256)
            throw new IOException("設定の形式または内容を確認できません。KeymapNavi で保存したファイルを選んでください。");
        return data;
    }
}

internal sealed class Session
{
    // 保存形式のキー順は画面上の並びに依存させない。
    static readonly Position[] Positions = Keys.Physical.OrderBy(p => p.Row).ThenBy(p => p.Column).ToArray();
    readonly Via via;
    readonly Bank bank;
    readonly Controller light;
    public Snapshot Original { get; }

    public Session(Via via)
    {
        this.via = via;
        via.BaseLayer();
        bank = new Bank(via.Query, Bank.Count(via));
        light = new Controller(via.Exchange);
        var layers = Enumerable.Range(0, Keys.LayerNames.Length)
            .Select(layer => Positions.Select(key => checked((ushort)via.Read(layer, key))).ToArray()).ToArray();
        Original = new(Snapshot.Current, via.ProductId, light.IsRgb, layers, bank.Slots.ToArray(), light.Read());
    }

    public Action? Prepare(Snapshot next, out string summary)
    {
        if (next.ProductId != Original.ProductId || next.Rgb != Original.Rgb ||
            next.Layers.Length != Original.Layers.Length || next.Layers.Any(l => l?.Length != Positions.Length))
            throw new IOException("機種、バックライトの種類、またはキー配列が一致しません。");
        bank.Pack(next.Macros);
        var lighting = next.Backlight with { Sleep = Original.Backlight.Sleep };
        light.Validate(Original.Backlight, lighting);

        var keys = (from layer in Enumerable.Range(0, next.Layers.Length)
                    from i in Enumerable.Range(0, Positions.Length)
                    where next.Layers[layer][i] != Original.Layers[layer][i]
                    select (layer, i)).ToArray();
        int macros = next.Macros.Where((slot, i) => !slot.SequenceEqual(Original.Macros[i])).Count();
        bool changeLight = lighting != Original.Backlight;
        summary = $"キー割り当て {keys.Length} 件、マクロ {macros} 件、バックライト変更{(changeLight ? "あり" : "なし")}";
        if (keys.Length == 0 && macros == 0 && !changeLight) return null;

        return () =>
        {
            if (macros > 0) bank.SaveAll(next.Macros);
            foreach (var (layer, i) in keys)
                via.Save(layer, Positions[i], Original.Layers[layer][i], next.Layers[layer][i]);
            if (changeLight) light.Save(Original.Backlight, lighting);
        };
    }
}
