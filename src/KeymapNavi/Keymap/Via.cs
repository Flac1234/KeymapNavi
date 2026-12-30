using HidSharp;
using System.IO;
using System.Buffers.Binary;

namespace KeymapNavi.Keymap;

internal sealed class Via : IDisposable
{
    readonly HidStream stream;
    public int ProductId { get; }
    internal static bool SupportsProduct(int id) => id is 0x0a12 or 0x0a15 or 0x0a17;

    public Via(string path, int readTimeout = 500)
    {
        var device = DeviceList.Local.GetHidDevices(0x3434).FirstOrDefault(d => d.DevicePath == path);
        if (device == null || !SupportsProduct(device.ProductID))
            throw new IOException("K1 Max 日本語配列をUSB有線で接続してください。");
        ProductId = device.ProductID;
        stream = device.Open();
        stream.ReadTimeout = readTimeout;
        stream.WriteTimeout = 500;
    }

    public void Dispose() => stream.Dispose();

    internal byte[] Query(params int[] data)
    {
        var reply = Exchange(data);
        for (int i = 0; i < data.Length; i++)
            if (reply[i+1] != data[i]) throw new IOException("キーボードの応答を確認できません。");
        return reply;
    }

    // Keychron の拡張コマンドでは送信データの先頭が応答ステータスに置き換わる。
    internal byte[] Exchange(params int[] data)
    {
        byte[] request = new byte[33];
        for (int i = 0; i < data.Length; i++) request[i+1] = checked((byte)data[i]);
        stream.Write(request);
        var reply = stream.Read();
        if (reply.Length != 33 || reply[0] != 0)
            throw new IOException("キーボードの応答を確認できません。");
        return reply;
    }

    public int BaseLayer()
    {
        if (BinaryPrimitives.ReadUInt16BigEndian(Query(1).AsSpan(2)) != 12 || Query(17)[2] != 4)
            throw new IOException("対応外のVIAバージョンまたはレイヤー構成です。");
        int layer = Query(0xa3)[2];
        return layer is 0 or 2 ? layer : throw new IOException("OSスイッチを確認できません。");
    }

    public int Read(int layer, Position key) =>
        BinaryPrimitives.ReadUInt16BigEndian(Query(4, layer, key.Row, key.Column).AsSpan(5));

    public void Save(int layer, Position key, int before, int after)
    {
        if (Read(layer, key) != before) throw new IOException("割り当てが変更されています。画面を開き直してください。");
        if (before == after) return;
        Query(5, layer, key.Row, key.Column, after >> 8, after & 255);
        if (Read(layer, key) != after) throw new IOException("保存結果が一致しません。");
    }

    public Position? Pressed() => PressedKeys().FirstOrDefault();

    public Position[] PressedKeys()
    {
        var state = Query(2, 3, 0);
        // Six rows of 17 switches, each stored in three big-endian bytes.
        return Keys.Physical.Where(p =>
            (state[6 + 3*p.Row - p.Column/8] & (1 << (p.Column%8))) != 0).ToArray();
    }
}

