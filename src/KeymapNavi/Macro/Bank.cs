using System.Buffers.Binary;
using System.IO;
using KeymapNavi.Keymap;

namespace KeymapNavi.Macro;

internal sealed class Bank
{
    public const int First = 0x7700;
    public static int Count(Via via) => via.Query(12)[2] is > 0 and <= 128 and var n ? n : 0;

    readonly Func<int[], byte[]> query;
    byte[] original;
    public byte[][] Slots { get; }

    public Bank(Func<int[], byte[]> query, int count)
    {
        this.query = query;
        int size = BinaryPrimitives.ReadUInt16BigEndian(query([13]).AsSpan(2));
        if (count == 0 || size < count) throw new IOException("マクロ領域を利用できません。");
        original = Read(size);
        if (original[^1] != 0) throw new IOException("マクロ領域が未確定です。書き込みを中止しました。");
        Slots = new byte[count][];
        int start = 0;
        for (int i = 0; i < count; i++)
        {
            int end = Array.IndexOf(original, (byte)0, start);
            if (end < 0) throw new IOException("マクロの区切りが不足しています。");
            Slots[i] = original[start..end];
            start = end + 1;
        }
    }

    byte[] Read(int size)
    {
        var data = new byte[size];
        for (int i = 0; i < size; i += 28)
        {
            int length = Math.Min(28, size-i);
            query([14, i >> 8, i & 255, length]).AsSpan(5, length).CopyTo(data.AsSpan(i));
        }
        return data;
    }

    public void Save(int index, byte[] value)
    {
        var slots = Slots.ToArray();
        slots[index] = value;
        SaveAll(slots);
    }

    public byte[] Pack(byte[][] slots)
    {
        if (slots.Length != Slots.Length) throw new IOException("マクロの個数が一致しません。");
        var next = new byte[original.Length];
        int offset = 0;
        foreach (var bytes in slots)
        {
            if (bytes == null || bytes.Contains((byte)0)) throw new IOException("マクロのデータが不正です。");
            if (offset + bytes.Length >= next.Length) throw new IOException("本体のマクロ容量を超えています。");
            bytes.CopyTo(next, offset);
            offset += bytes.Length + 1;
        }
        return next;
    }

    public void SaveAll(byte[][] slots)
    {
        var next = Pack(slots);
        if (!Read(next.Length).SequenceEqual(original))
            throw new IOException("本体の内容が変わりました。画面を開き直してください。");

        // QMK disables playback while the last byte is nonzero.
        int last = next.Length - 1;
        void Mark(int flag) => query([15, last >> 8, last & 255, 1, flag]);
        Mark(255);
        for (int i = 0; i < last; i += 28)
        {
            int length = Math.Min(28, last-i);
            if (!original.AsSpan(i, length).SequenceEqual(next.AsSpan(i, length)))
                query([15, i >> 8, i & 255, length, .. next[i..(i+length)].Select(b => (int)b)]);
        }
        next[last] = 255;
        if (!Read(next.Length).SequenceEqual(next)) throw new IOException("書き込み内容が一致しません。マクロは無効です。");
        Mark(0);
        next[last] = 0;
        if (!Read(next.Length).SequenceEqual(next)) throw new IOException("保存結果が一致しません。");
        original = next;
        slots.CopyTo(Slots, 0);
    }
}
