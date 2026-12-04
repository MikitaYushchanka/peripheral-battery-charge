// PeripheralBatteryCharge - battery levels of wireless peripherals on the taskbar.
// This file: Logitech mice (Unifying / Lightspeed / Bolt receiver) via HID++ 2.0, plus Program entry point.
// Bluetooth devices: Bluetooth.cs. Taskbar label: Overlay.cs.
// No dependencies: build with the csc.exe that ships with Windows (see build.ps1).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32.SafeHandles;

// Load every P/Invoke DLL (hid.dll, setupapi.dll, ...) from System32 only, never from the exe's folder:
// hid.dll is not a KnownDLL, so otherwise a planted hid.dll next to the exe would be loaded.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

// Version: bump for every release (release.ps1 reads AssemblyInformationalVersion and refuses an existing one).
[assembly: System.Reflection.AssemblyTitle("PeripheralBatteryCharge")]
[assembly: System.Reflection.AssemblyProduct("PeripheralBatteryCharge")]
[assembly: System.Reflection.AssemblyDescription("Battery level of peripheral devices on the Windows taskbar")]
[assembly: System.Reflection.AssemblyVersion("1.0.2.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.0.2.0")]
[assembly: System.Reflection.AssemblyInformationalVersion("1.0.2")]

static class Hid
{
    const uint DIGCF_PRESENT = 0x02, DIGCF_DEVICEINTERFACE = 0x10;
    const uint GENERIC_READ = 0x80000000, GENERIC_WRITE = 0x40000000;
    const uint FILE_SHARE_READ = 1, FILE_SHARE_WRITE = 2, OPEN_EXISTING = 3, FILE_FLAG_OVERLAPPED = 0x40000000;

    [StructLayout(LayoutKind.Sequential)]
    struct SP_DEVICE_INTERFACE_DATA { public int cbSize; public Guid InterfaceClassGuid; public int Flags; public IntPtr Reserved; }

    [StructLayout(LayoutKind.Sequential)]
    public struct HIDP_CAPS
    {
        public ushort Usage, UsagePage, InputReportByteLength, OutputReportByteLength, FeatureReportByteLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)] public ushort[] Reserved;
        public ushort NumberLinkCollectionNodes, NumberInputButtonCaps, NumberInputValueCaps, NumberInputDataIndices,
            NumberOutputButtonCaps, NumberOutputValueCaps, NumberOutputDataIndices,
            NumberFeatureButtonCaps, NumberFeatureValueCaps, NumberFeatureDataIndices;
    }

    [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid g);
    [DllImport("hid.dll")] static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr data);
    [DllImport("hid.dll")] static extern bool HidD_FreePreparsedData(IntPtr data);
    [DllImport("hid.dll")] static extern int HidP_GetCaps(IntPtr data, ref HIDP_CAPS caps);
    [DllImport("setupapi.dll", SetLastError = true)] static extern IntPtr SetupDiGetClassDevs(ref Guid g, IntPtr e, IntPtr p, uint f);
    [DllImport("setupapi.dll", SetLastError = true)] static extern bool SetupDiEnumDeviceInterfaces(IntPtr s, IntPtr d, ref Guid g, int i, ref SP_DEVICE_INTERFACE_DATA did);
    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr s, ref SP_DEVICE_INTERFACE_DATA did, IntPtr detail, int size, out int req, IntPtr dev);
    [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr s);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    public static extern SafeFileHandle CreateFile(string n, uint a, uint s, IntPtr sa, uint c, uint f, IntPtr t);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool ReadFile(SafeFileHandle h, IntPtr buf, int len, IntPtr read, IntPtr ov);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool WriteFile(SafeFileHandle h, IntPtr buf, int len, IntPtr written, IntPtr ov);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetOverlappedResult(SafeFileHandle h, IntPtr ov, out int n, bool wait);
    [DllImport("kernel32.dll")] static extern bool CancelIo(SafeFileHandle h);

    public static List<string> DevicePaths()
    {
        var res = new List<string>();
        Guid g; HidD_GetHidGuid(out g);
        IntPtr set = SetupDiGetClassDevs(ref g, IntPtr.Zero, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
        try
        {
            var did = new SP_DEVICE_INTERFACE_DATA(); did.cbSize = Marshal.SizeOf(did);
            for (int i = 0; SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref g, i, ref did); i++)
            {
                int req; SetupDiGetDeviceInterfaceDetail(set, ref did, IntPtr.Zero, 0, out req, IntPtr.Zero);
                if (req < 8 || req > 64 * 1024) continue; // cbSize + at least one char; sanity upper bound
                IntPtr buf = Marshal.AllocHGlobal(req);
                try
                {
                    Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6);
                    if (SetupDiGetDeviceInterfaceDetail(set, ref did, buf, req, out req, IntPtr.Zero))
                        res.Add(Marshal.PtrToStringUni(buf + 4));
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
        return res;
    }

    public static SafeFileHandle Open(string path, out HIDP_CAPS caps)
    {
        caps = new HIDP_CAPS();
        var h = CreateFile(path, GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, IntPtr.Zero);
        if (h.IsInvalid) return null;
        IntPtr pd;
        if (HidD_GetPreparsedData(h, out pd)) { HidP_GetCaps(pd, ref caps); HidD_FreePreparsedData(pd); }
        return h;
    }

    // Overlapped I/O so reads can time out.
    static bool Io(SafeFileHandle h, byte[] data, bool write, int timeoutMs, out int n)
    {
        n = 0;
        using (var ev = new ManualResetEvent(false))
        {
            IntPtr buf = Marshal.AllocHGlobal(data.Length);
            IntPtr ov = Marshal.AllocHGlobal(IntPtr.Size == 8 ? 32 : 20);
            try
            {
                for (int i = 0; i < (IntPtr.Size == 8 ? 32 : 20); i++) Marshal.WriteByte(ov, i, 0);
                Marshal.WriteIntPtr(ov, IntPtr.Size == 8 ? 24 : 16, ev.SafeWaitHandle.DangerousGetHandle());
                if (write) Marshal.Copy(data, 0, buf, data.Length);
                bool ok = write ? WriteFile(h, buf, data.Length, IntPtr.Zero, ov) : ReadFile(h, buf, data.Length, IntPtr.Zero, ov);
                if (!ok && Marshal.GetLastWin32Error() != 997) return false; // 997 = IO pending
                if (!ev.WaitOne(timeoutMs)) { CancelIo(h); GetOverlappedResult(h, ov, out n, true); return false; }
                if (!GetOverlappedResult(h, ov, out n, false)) return false;
                if (!write) Marshal.Copy(buf, data, 0, Math.Min(n, data.Length));
                return true;
            }
            finally { Marshal.FreeHGlobal(buf); Marshal.FreeHGlobal(ov); }
        }
    }

    public static bool Write(SafeFileHandle h, byte[] d) { int n; return Io(h, d, true, 1000, out n); }
    public static bool Read(SafeFileHandle h, byte[] d, int timeoutMs) { int n; return Io(h, d, false, timeoutMs, out n); }
}

class BatteryInfo
{
    public int Percent = -1;      // -1 = unknown
    public bool Charging;
    public string Source = "";    // which HID++ feature answered
    public int DeviceIndex;
    public string Error;
    public string Name;           // model name, e.g. "PRO X SUPERLIGHT"
    public string Key = "logitech"; // stable id for the show/hide setting
    public string Glyph = ""; // Segoe Fluent Icons glyph
}

static class HidPP
{
    const byte LONG = 0x11, SW_ID = 0x0A;

    // Sends a long HID++ 2.0 request, returns the 16 param bytes of the answer or null.
    static byte[] Call(SafeFileHandle h, int reportLen, byte dev, byte feat, byte func, params byte[] args)
    {
        var req = new byte[reportLen];
        req[0] = LONG; req[1] = dev; req[2] = feat; req[3] = (byte)((func << 4) | SW_ID);
        Array.Copy(args, 0, req, 4, Math.Min(args.Length, reportLen - 4));
        if (!Hid.Write(h, req)) return null;
        var deadline = DateTime.UtcNow.AddMilliseconds(1500);
        var resp = new byte[reportLen];
        while (DateTime.UtcNow < deadline)
        {
            int left = (int)(deadline - DateTime.UtcNow).TotalMilliseconds;
            if (left <= 0 || !Hid.Read(h, resp, left)) return null;
            if (resp[0] != LONG || resp[1] != dev) continue;
            if (resp[2] == 0xFF && resp[3] == feat && resp[4] == req[3]) return null; // HID++ 2.0 error
            if (resp[2] == feat && resp[3] == req[3])
            {
                var p = new byte[reportLen - 4]; Array.Copy(resp, 4, p, 0, p.Length); return p;
            }
        }
        return null;
    }

    static int FeatureIndex(SafeFileHandle h, int len, byte dev, ushort featureId)
    {
        var r = Call(h, len, dev, 0x00, 0x00, (byte)(featureId >> 8), (byte)featureId);
        return (r == null || r[0] == 0) ? -1 : r[0];
    }

    // Li-ion discharge curve, same approximation Solaar uses for feature 0x1001.
    static readonly int[,] Curve = { { 4186, 100 }, { 4067, 90 }, { 3989, 80 }, { 3922, 70 }, { 3859, 60 }, { 3811, 50 },
        { 3778, 40 }, { 3751, 30 }, { 3717, 20 }, { 3671, 10 }, { 3646, 5 }, { 3579, 2 }, { 3500, 0 } };
    static int VoltageToPercent(int mv)
    {
        if (mv >= Curve[0, 0]) return 100;
        for (int i = 1; i < Curve.GetLength(0); i++)
            if (mv >= Curve[i, 0])
                return Curve[i, 1] + (mv - Curve[i, 0]) * (Curve[i - 1, 1] - Curve[i, 1]) / (Curve[i - 1, 0] - Curve[i, 0]);
        return 0;
    }

    static BatteryInfo QueryDevice(SafeFileHandle h, int len, byte dev)
    {
        int fi;
        if ((fi = FeatureIndex(h, len, dev, 0x1004)) > 0) // Unified Battery: GetStatus = func 1
        {
            var r = Call(h, len, dev, (byte)fi, 1);
            if (r != null && r[0] <= 100) return new BatteryInfo { Percent = r[0], Charging = r[2] == 1 || r[2] == 2, Source = "0x1004", DeviceIndex = dev };
        }
        if ((fi = FeatureIndex(h, len, dev, 0x1000)) > 0) // Battery Level Status: func 0
        {
            var r = Call(h, len, dev, (byte)fi, 0);
            if (r != null && r[0] <= 100) return new BatteryInfo { Percent = r[0], Charging = r[2] >= 1 && r[2] <= 3, Source = "0x1000", DeviceIndex = dev };
        }
        if ((fi = FeatureIndex(h, len, dev, 0x1001)) > 0) // Battery Voltage: func 0
        {
            var r = Call(h, len, dev, (byte)fi, 0);
            if (r != null)
            {
                int mv = (r[0] << 8) | r[1];
                return new BatteryInfo { Percent = VoltageToPercent(mv), Charging = (r[2] & 0x80) != 0, Source = "0x1001 (" + mv + " mV)", DeviceIndex = dev };
            }
        }
        return null;
    }

    static readonly Dictionary<string, string> names = new Dictionary<string, string>();

    // Feature 0x0005 Device Name: func 0 = name length, func 1(offset) = up to 16 chars.
    static string DeviceName(SafeFileHandle h, int len, byte dev)
    {
        int fi = FeatureIndex(h, len, dev, 0x0005);
        if (fi <= 0) return null;
        var r = Call(h, len, dev, (byte)fi, 0);
        if (r == null || r[0] == 0) return null;
        int total = r[0];
        var bytes = new List<byte>();
        while (bytes.Count < total)
        {
            var part = Call(h, len, dev, (byte)fi, 1, (byte)bytes.Count);
            if (part == null || part.Length == 0) break; // no progress possible: stop instead of looping forever
            int take = Math.Min(part.Length, total - bytes.Count);
            for (int i = 0; i < take; i++) bytes.Add(part[i]);
        }
        var s = System.Text.Encoding.UTF8.GetString(bytes.ToArray()).TrimEnd('\0', ' ');
        return s.Length > 0 ? s : null;
    }

    public static BatteryInfo Query(Action<string> log)
    {
        string lastErr = "Logitech receiver not found";
        foreach (var path in Hid.DevicePaths())
        {
            if (path.IndexOf("vid_046d", StringComparison.OrdinalIgnoreCase) < 0) continue;
            Hid.HIDP_CAPS caps;
            using (var h = Hid.Open(path, out caps))
            {
                if (h == null) continue;
                if (caps.UsagePage != 0xFF00 || caps.Usage != 0x0002) continue; // HID++ long-report collection
                // HID++ long reports are 20 bytes; anything shorter than a header + 3 params is not a real receiver.
                if (caps.OutputReportByteLength < 7 || caps.InputReportByteLength < 7 || caps.OutputReportByteLength > 64) continue;
                if (log != null) log("HID++ interface: " + path + " (out " + caps.OutputReportByteLength + ")");
                lastErr = "mouse did not answer (asleep or off?)";
                for (byte dev = 1; dev <= 6; dev++)
                {
                    var info = QueryDevice(h, caps.OutputReportByteLength, dev);
                    if (log != null) log("  device " + dev + ": " + (info == null ? "no answer" : info.Percent + "% via " + info.Source));
                    if (info != null)
                    {
                        string name;
                        if (!names.TryGetValue(path + "#" + dev, out name))
                        {
                            name = DeviceName(h, caps.OutputReportByteLength, dev);
                            if (name != null) names[path + "#" + dev] = name;
                        }
                        info.Name = name;
                        if (log != null) log("  name: " + (name ?? "?"));
                        return info;
                    }
                }
            }
        }
        return new BatteryInfo { Error = lastErr };
    }
}

static class Program
{
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr ctx);

    [STAThread]
    static void Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "--probe")
        {
            var info = HidPP.Query(Console.WriteLine);
            Console.WriteLine(info.Percent >= 0 ? "Battery: " + info.Percent + "%" + (info.Charging ? " charging" : "") + " via " + info.Source : "Error: " + info.Error);
            Console.WriteLine("Paired Bluetooth devices:");
            BluetoothBattery.Dump(Console.WriteLine);
            foreach (var d in BluetoothBattery.Query())
                Console.WriteLine("Bluetooth: " + d.Name + ": " + d.Percent + "% (" + d.Source + ")");
            return;
        }
        bool created;
        using (new Mutex(true, "PeripheralBatteryCharge_SingleInstance", out created))
        {
            if (!created) return;
            SetProcessDpiAwarenessContext(new IntPtr(-4)); // per-monitor v2: real pixel coordinates, crisp text
            Application.EnableVisualStyles();
            Application.Run(new Overlay());
        }
    }
}
