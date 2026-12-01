// Battery levels of connected Bluetooth devices, both Bluetooth LE (controllers, mice, keyboards)
// and classic Bluetooth (headsets, headphones). Windows itself collects the battery level and stores
// it as a device property; this only reads device properties (no I/O to the devices).
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

static class BluetoothBattery
{
    const uint DIGCF_PRESENT = 0x02, DIGCF_ALLCLASSES = 0x04;

    [StructLayout(LayoutKind.Sequential)]
    struct SP_DEVINFO_DATA { public int cbSize; public Guid ClassGuid; public uint DevInst; public IntPtr Reserved; }
    [StructLayout(LayoutKind.Sequential)]
    struct DEVPROPKEY { public Guid fmtid; public uint pid; public DEVPROPKEY(string g, uint p) { fmtid = new Guid(g); pid = p; } }

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr SetupDiGetClassDevs(IntPtr guid, string enumerator, IntPtr parent, uint flags);
    [DllImport("setupapi.dll", SetLastError = true)]
    static extern bool SetupDiEnumDeviceInfo(IntPtr set, int index, ref SP_DEVINFO_DATA data);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool SetupDiGetDeviceInstanceId(IntPtr set, ref SP_DEVINFO_DATA data, StringBuilder id, int size, out int req);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool SetupDiGetDevicePropertyW(IntPtr set, ref SP_DEVINFO_DATA data, ref DEVPROPKEY key, out uint type, byte[] buf, int size, out int req, uint flags);
    [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

    static readonly DEVPROPKEY KeyBattery = new DEVPROPKEY("104EA319-6EE2-4701-BD47-8DDBF425BBE5", 2);   // DEVPKEY_Bluetooth_Battery (byte, %)
    static readonly DEVPROPKEY KeyConnected = new DEVPROPKEY("83DA6326-97A6-4088-9453-A1923F573B29", 15); // device is connected (bool)
    static readonly DEVPROPKEY KeyName = new DEVPROPKEY("a45c254e-df1c-4efd-8020-67d146a850e0", 14);      // DEVPKEY_Device_FriendlyName
    static readonly DEVPROPKEY KeyCategory = new DEVPROPKEY("78c34fc8-104a-4aca-9ea4-524d52996e57", 90);  // DEVPKEY_DeviceContainer_Category

    class Node
    {
        public string Id;      // upper-case instance id
        public int Battery = -1;
        public bool? Connected;
        public string Name, Category;
    }

    static byte[] Prop(IntPtr set, ref SP_DEVINFO_DATA d, DEVPROPKEY key)
    {
        uint type; int req; var buf = new byte[1024];
        if (!SetupDiGetDevicePropertyW(set, ref d, ref key, out type, buf, buf.Length, out req, 0)) return null;
        var v = new byte[req]; Array.Copy(buf, v, req); return v;
    }

    static string Str(byte[] b) { return b == null ? null : Encoding.Unicode.GetString(b).TrimEnd('\0').Replace('\0', ' '); }

    // All present device nodes of one enumerator ("BTHENUM", "BTHLE", "HID", ...).
    static List<Node> Nodes(string enumerator, bool withProps)
    {
        var res = new List<Node>();
        IntPtr set = SetupDiGetClassDevs(IntPtr.Zero, enumerator, IntPtr.Zero, DIGCF_PRESENT | DIGCF_ALLCLASSES);
        if (set == new IntPtr(-1)) return res;
        try
        {
            var d = new SP_DEVINFO_DATA(); d.cbSize = Marshal.SizeOf(d);
            for (int i = 0; SetupDiEnumDeviceInfo(set, i, ref d); i++)
            {
                var sb = new StringBuilder(512); int req;
                if (!SetupDiGetDeviceInstanceId(set, ref d, sb, sb.Capacity, out req)) continue;
                var n = new Node { Id = sb.ToString().ToUpperInvariant() };
                if (withProps)
                {
                    var bat = Prop(set, ref d, KeyBattery);
                    if (bat != null && bat.Length > 0 && bat[0] <= 100) n.Battery = bat[0];
                    var con = Prop(set, ref d, KeyConnected);
                    if (con != null && con.Length > 0) n.Connected = con[0] != 0;
                    n.Name = Str(Prop(set, ref d, KeyName));
                    n.Category = Str(Prop(set, ref d, KeyCategory));
                }
                res.Add(n);
            }
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
        return res;
    }

    // Icon by Windows device category (falls back to the name). Glyphs are from Segoe Fluent Icons / MDL2 Assets.
    public static string Glyph(string category, string name)
    {
        string s = ((category ?? "") + " " + (name ?? "")).ToLowerInvariant();
        if (s.Contains("gaming") || s.Contains("gamepad") || s.Contains("joystick") || s.Contains("controller")) return "";
        if (s.Contains("mouse")) return "";
        if (s.Contains("keyboard")) return "";
        if (s.Contains("headset") || s.Contains("headphone") || s.Contains("earbud") || s.Contains("buds") || s.Contains("airdots")) return "";
        if (s.Contains("speaker")) return "";
        if (s.Contains("pen") || s.Contains("stylus")) return "";
        if (s.Contains("phone")) return "";
        if (s.Contains("watch") || s.Contains("wearable")) return "";
        return ""; // bluetooth
    }

    static readonly string[] Roots = { @"BTHENUM\DEV_", @"BTHLE\DEV_" };

    public static List<BatteryInfo> Query()
    {
        var all = new List<Node>();
        all.AddRange(Nodes("BTHENUM", true));
        all.AddRange(Nodes("BTHLE", true));
        all.AddRange(Nodes("BTHLEDEVICE", true));
        var hid = Nodes("HID", false);

        var list = new List<BatteryInfo>();
        var seen = new HashSet<string>();
        foreach (var root in all)
        {
            string prefix = Array.Find(Roots, r => root.Id.StartsWith(r));
            if (prefix == null) continue;
            string addr = root.Id.Substring(prefix.Length).Split('\\')[0];   // 12 hex digits, e.g. 001A7DDA7113
            if (addr.Length != 12 || !seen.Add(addr)) continue;

            // Battery may sit on the device node itself or on one of its service nodes (e.g. hands-free profile).
            int battery = root.Battery;
            if (battery < 0)
                foreach (var n in all)
                    if (n.Battery >= 0 && n.Id.Contains(addr)) { battery = n.Battery; break; }
            if (battery < 0) continue;

            bool connected = root.Connected ?? hid.Exists(h => h.Id.Contains(addr));
            if (!connected) continue;

            string name = root.Name ?? "Bluetooth device";
            list.Add(new BatteryInfo
            {
                Percent = battery, Name = name, Glyph = Glyph(root.Category, name),
                Source = (prefix.StartsWith("BTHLE") ? "BLE " : "BT ") + addr, Key = "bt:" + addr
            });
        }
        return list;
    }

    // Diagnostics for --probe: every paired Bluetooth device, battery or not.
    public static void Dump(Action<string> log)
    {
        var all = new List<Node>();
        all.AddRange(Nodes("BTHENUM", true));
        all.AddRange(Nodes("BTHLE", true));
        foreach (var n in all)
            if (Array.Exists(Roots, r => n.Id.StartsWith(r)))
                log("  " + (n.Name ?? "?") + " | connected=" + (n.Connected.HasValue ? n.Connected.ToString() : "?") +
                    " | battery=" + (n.Battery >= 0 ? n.Battery + "%" : "-") + " | " + (n.Category ?? "-"));
    }
}
