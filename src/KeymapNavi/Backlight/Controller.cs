using System.Buffers.Binary;
using System.IO;

namespace KeymapNavi.Backlight;

internal record Lighting(int Effect, int Brightness, int Speed, int Hue, int Saturation,
                         int? Timeout, int Sleep);

internal sealed class Controller
{
    const int Rgb = 3, White = 5, Misc = 0xA7;
    readonly Func<int[], byte[]> exchange;
    readonly int channel;
    readonly bool timer;
    public bool IsRgb => channel == Rgb;

    public Controller(Func<int[], byte[]> exchange)
    {
        this.exchange = exchange;
        // 製品IDだけでは判別せず、VIA が受け付けるチャンネルを調べる。
        channel = DetectRgb(exchange) ? Rgb : White;
        var info = exchange([Misc, 1]);
        timer = info[1] == Misc && info[2] == 1 && info[3] == 0 && (info[6] & 0x10) != 0;
    }

    internal static bool DetectRgb(Func<int[], byte[]> exchange)
    {
        var reply = exchange([8, Rgb, 2]);
        int expected = reply[1] == 0xff ? White : Rgb;
        if (expected == White) reply = exchange([8, White, 2]);
        if (reply[1] != 8 || reply[2] != expected || reply[3] != 2)
            throw new IOException("バックライトの種類を確認できません。");
        return reply[2] == Rgb;
    }

    byte[] Request(params int[] command)
    {
        var reply = exchange(command);
        if (reply[1] != command[0] || reply[2] != command[1] ||
            (command[0] == Misc ? reply[3] != 0 : command.Length > 2 && reply[3] != command[2]))
            throw new IOException("バックライト設定の応答を確認できません。");
        return reply;
    }

    public Lighting Read()
    {
        int Get(int id) => Request(8, channel, id)[4];
        var color = IsRgb ? Request(8, channel, 4) : null;
        var times = timer ? Request(Misc, 11) : null;
        int Seconds(int offset) => BinaryPrimitives.ReadUInt16LittleEndian(times.AsSpan(offset));
        return new(Get(2), Get(1), Get(3), color?[4] ?? 0, color?[5] ?? 0,
                   timer ? Seconds(4) : null, timer ? Seconds(6) : 0);
    }

    public void Validate(Lighting before, Lighting next)
    {
        if (new[] { next.Effect, next.Brightness, next.Speed, next.Hue, next.Saturation }.Any(v => v is < 0 or > 255)
            || (!IsRgb && (next.Hue != 0 || next.Saturation != 0)) || next.Sleep != before.Sleep)
            throw new IOException("バックライトの設定値が不正です。");
        if (next.Timeout != before.Timeout && (!timer || next.Timeout is null or < 5 or > 65535 ||
                                               before.Sleep < 60 || next.Timeout > before.Sleep))
            throw new IOException("自動消灯時間が設定範囲外です。");
    }

    public void Save(Lighting before, Lighting next)
    {
        Validate(before, next);
        if (Read() != before) throw new IOException("本体の設定が変わりました。画面を開き直してください。");

        // RGB のファームウェアは項目ごとに保存コマンドが必要。
        void Set(int id, params int[] values)
        {
            Request([7, channel, id, .. values]);
            Request(9, channel);
        }
        if (next.Effect != before.Effect && next.Effect != 0) Set(2, next.Effect);
        if (next.Brightness != before.Brightness) Set(1, next.Brightness);
        if (next.Speed != before.Speed) Set(3, next.Speed);
        if (IsRgb && (next.Hue != before.Hue || next.Saturation != before.Saturation))
            Set(4, next.Hue, next.Saturation);
        if (next.Effect == 0 && before.Effect != 0) Set(2, 0);
        if (next.Timeout is int seconds && seconds != before.Timeout)
            Request(Misc, 12, seconds & 255, seconds >> 8, before.Sleep & 255, before.Sleep >> 8);
        if (Read() != next) throw new IOException("本体から読み直した値が指定した設定と一致しません。");
    }
}
