using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;

namespace KeymapNavi.Firmware.USB;

internal static class Dfu
{
    static readonly string Tool = Path.Combine(AppContext.BaseDirectory, "dfu-util.exe");
    const string Loader = "0483:DF11";

    static async Task<string> Execute(string exe, params string[] args)
    {
        var start = new ProcessStartInfo(exe)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (string arg in args) start.ArgumentList.Add(arg);
        using var process = Process.Start(start) ?? throw new IOException("外部ツールを起動できません。");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        if (process.ExitCode != 0)
            throw new IOException($"{Path.GetFileName(exe)} が失敗しました。USBドライバーと接続を確認してください。\n{await error}");
        return await output;
    }

    static async Task<string> Devices(string id) =>
        await Execute(Path.Combine(Environment.SystemDirectory, "pnputil.exe"), "/enum-devices",
            "/connected", "/deviceid", @"USB\VID_" + id.Replace(":", "&PID_"), "/properties");

    internal static string? Port(string output)
    {
        var paths = Regex.Matches(output, @"(?im)^\s*(\S*USBROOT\(\d+\)(?:#USB\(\d+\))+)\s*$");
        if (paths.Count > 1) throw new IOException("同じ種類のUSB機器が複数あります。対象だけ接続してください。");
        return paths.Count == 1 ? paths[0].Groups[1].Value : null;
    }

    public static async Task<string> PrepareAsync(int product)
    {
        if (!File.Exists(Tool))
            throw new IOException("書き込みには dfu-util.exe と libusb-1.0.dll が必要です。KeymapNavi.exe と同じフォルダーに配置してください。");
        await Execute(Tool, "--version");
        if (Port(await Devices(Loader)) != null)
            throw new IOException("すでにDFUモードの機器があります。取り外してからやり直してください。");
        return Port(await Devices($"3434:{product:X4}")) ??
            throw new IOException("対象のUSBポートを特定できません。");
    }

    public static async Task WriteAsync(string port, byte[] image, Action<string> announce, CancellationToken cancel)
    {
        string file = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.bin");
        try
        {
            await File.WriteAllBytesAsync(file, image, cancel);
            using var stream = File.OpenRead(file);
            if (!File.ReadAllBytes(file).SequenceEqual(image)) throw new IOException("書き込みデータが変化しました。");
            while (true)
            {
                await Task.Delay(900, cancel);
                string devices = await Devices(Loader);
                if (Port(devices) is not string found) continue;
                if (found != port) throw new IOException("USBポートが異なるため中止しました。");
                var serial = Regex.Match(devices, @"(?im)USB\\VID_0483&PID_DF11\\([0-9A-F]{8,32})\s*$");
                if (!serial.Success) throw new IOException("DFU機器のシリアル番号を確認できません。");
                string number = serial.Groups[1].Value;
                var list = await Execute(Tool, "-d", Loader, "-S", number, "-l");
                if (!list.Contains("Internal Flash", StringComparison.OrdinalIgnoreCase))
                    throw new IOException("本体の内蔵フラッシュを確認できません。DFU用のWinUSBドライバーを確認してください。");
                cancel.ThrowIfCancellationRequested();
                announce("リセットボタンを離してください。書き込み中です。USBケーブルを抜かないでください。");
                await Execute(Tool, "-d", Loader, "-S", number, "-a", "0", "-s", "0x08000000:leave", "-D", file);
                return;
            }
        }
        finally { File.Delete(file); }
    }
}
