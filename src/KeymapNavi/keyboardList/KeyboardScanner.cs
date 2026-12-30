using System.Buffers.Binary;
using System.IO;
using System.Text;
using HidSharp;
using HidSharp.Reports;

namespace KeymapNavi;

internal record Keyboard(string Id, string Name, string Connection = "未接続",
    string Battery = "-", string Firmware = "不明", bool Via = false)
{
    public int ProductId { get; init; }
    public string DevicePath { get; init; } = Id;
    public const string Receiver = "2.4GHzレシーバー";
    public bool IsLink => Connection == Receiver && Id.Contains("vid_3434&pid_d030", StringComparison.OrdinalIgnoreCase);
    public bool CanConfigure => Via && Connection == "USB有線";
    public override string ToString() => $"{Name}、{Connection}、バッテリー残量 {Battery}、ファームウェア {Firmware}";
}

internal static class KeyboardScanner
{
    // QMK Raw HID, keyboard and Battery System Relative State of Charge.
    const uint Raw = 0xFF600061, Keys = 0x00010006, Charge = 0x00850064;

    public static List<Keyboard> Scan()
    {
        var result = new List<Keyboard>();
        foreach (var device in DeviceList.Local.GetHidDevices())
        {
            try
            {
                var descriptor = device.GetReportDescriptor();
                bool Has(uint usage) => descriptor.DeviceItems.Any(i => i.Usages.ContainsValue(usage));
                bool raw = Has(Raw);
                if (!raw && !Has(Keys)) continue;
                // Keychron Link exposes several HID collections. Count its Raw HID interface once.
                if (device.VendorID == 0x3434 && device.ProductID == 0xD030)
                {
                    if (raw) result.Add(new(device.DevicePath, "Keychron Link", Keyboard.Receiver, "不明"));
                    continue;
                }
                string name = device.GetProductName();
                if (string.IsNullOrWhiteSpace(name)) name = $"HID {device.VendorID:X4}:{device.ProductID:X4}";
                bool HasName(string part) => name.Contains(part, StringComparison.OrdinalIgnoreCase);
                string path = device.DevicePath;
                string connection = path.Contains("BTH", StringComparison.OrdinalIgnoreCase) ||
                    path.Contains("00001812", StringComparison.OrdinalIgnoreCase) || HasName("Bluetooth")
                    ? "Bluetooth" : HasName("Receiver") || HasName("Dongle") || HasName("2.4G")
                    ? Keyboard.Receiver : "USB有線";
                if (!raw && (connection == "USB有線" || !(HasName("Keychron") || HasName("QMK") || HasName("VIA ")))) continue;

                var info = raw ? ReadVia(device) : (false, "不明");
                if (!info.Item1 && !HasName("QMK") && !HasName("Keychron") && !HasName("VIA ")) continue;
                var battery = ReadBattery(device, descriptor);
                if (battery == "不明" && connection == "USB有線" && device.VendorID == 0x3434 && device.ProductID == 0x0A17)
                    battery = "USB取得不可";
                result.Add(new(path, name, connection, battery, info.Item2, info.Item1)
                { ProductId = device.VendorID == 0x3434 ? device.ProductID : 0 });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
            {
                // A HID interface can be inaccessible or disappear during enumeration.
            }
        }
        return result;
    }

    static (bool, string) ReadVia(HidDevice device)
    {
        if (device.GetMaxInputReportLength() != 33 || device.GetMaxOutputReportLength() != 33 ||
            !device.TryOpen(out var stream)) return (false, "不明");
        using (stream)
        {
            stream.ReadTimeout = stream.WriteTimeout = 400;
            byte[] Query(byte command, byte key = 0)
            {
                var report = new byte[33];
                report[1] = command;
                report[2] = key;
                stream.Write(report);
                return stream.Read();
            }
            bool supported = false;
            try
            {
                var protocol = Query(1);
                if (protocol.Length < 4 || protocol[1] != 1 || protocol[2] != 0 || protocol[3] is 0 or 255)
                    return (false, "不明");
                supported = true;
                // Keychron returns a NUL-terminated version and build timestamp.
                if (device.VendorID == 0x3434)
                {
                    try
                    {
                        var reply = Query(0xA1);
                        if (reply.Length > 2 && reply[1] == 0xA1)
                        {
                            string version = Encoding.ASCII.GetString(reply, 2, reply.Length - 2)
                                .Split('\0', ' ')[0];
                            if (Version.TryParse(version.TrimStart('v', 'V'), out _))
                                return (true, version);
                        }
                    }
                    catch (TimeoutException) { } // Older models may only support VIA.
                }
                var response = Query(2, 4);
                if (response.Length >= 7 && response[1] == 2 && response[2] == 4)
                {
                    uint version = BinaryPrimitives.ReadUInt32BigEndian(response.AsSpan(3));
                    if (version != 0) return (true, $"0x{version:X8}");
                }
            }
            catch (Exception ex) when (ex is TimeoutException or IOException) { }
            return (supported, "不明");
        }
    }

    static string ReadBattery(HidDevice device, ReportDescriptor descriptor)
    {
        var report = descriptor.FeatureReports.FirstOrDefault(r => r.DataItems.Any(d => d.Usages.ContainsValue(Charge)));
        string level = "不明";
        if (report == null || !device.TryOpen(out var stream)) return level;
        using (stream)
        {
            var data = new byte[device.GetMaxFeatureReportLength()];
            data[0] = report.ReportID;
            try
            {
                stream.GetFeature(data);
                report.Read(data, 0, value =>
                {
                    if (value.IsValid && value.Usages.Contains(Charge) && value.GetLogicalValue() is >= 0 and <= 100)
                        level = $"{value.GetLogicalValue()}%";
                });
            }
            catch (IOException) { }
        }
        return level;
    }
}
