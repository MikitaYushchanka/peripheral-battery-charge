// Small transparent label "<mouse> 74%  <gamepad> 86%" drawn on the taskbar, just left of the tray area.
// It is a normal topmost window of this program; nothing is injected into Explorer.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

class Overlay : Form
{
    // ---- Win32 ----
    const int WS_EX_LAYERED = 0x80000, WS_EX_TOOLWINDOW = 0x80, WS_EX_TOPMOST = 0x8, WS_EX_NOACTIVATE = 0x08000000;
    const uint SWP_NOSIZE = 1, SWP_NOMOVE = 2, SWP_NOACTIVATE = 0x10;
    const uint EVENT_SYSTEM_FOREGROUND = 3, WINEVENT_OUTOFCONTEXT = 0;
    static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);

    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct SIZE { public int W, H; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] struct BLENDFUNCTION { public byte Op, Flags, Alpha, Format; }
    delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int obj, int child, uint thread, uint time);

    [DllImport("user32.dll")] static extern IntPtr FindWindow(string cls, string name);
    [DllImport("user32.dll")] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string name);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint f);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr h, IntPtr dst, ref POINT pDst, ref SIZE size, IntPtr src, ref POINT pSrc, int key, ref BLENDFUNCTION blend, int flags);
    [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, WinEventProc proc, uint pid, uint tid, uint flags);
    [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr h);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
    [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);

    class Segment { public string Glyph, Text; public bool Dim; }

    // ---- state ----
    readonly System.Windows.Forms.Timer mouseTimer = new System.Windows.Forms.Timer();  // Logitech HID++, every 5 min
    readonly System.Windows.Forms.Timer btTimer = new System.Windows.Forms.Timer();     // Bluetooth properties, every 15 s
    readonly System.Windows.Forms.Timer placeTimer = new System.Windows.Forms.Timer();  // position / z-order, every 1 s
    readonly ContextMenuStrip menu = new ContextMenuStrip();
    readonly ToolTip tip = new ToolTip();
    readonly WinEventProc fgProc;
    IntPtr fgHook;
    BatteryInfo mouse;            // last successful mouse reading
    DateTime mouseOk;
    bool mouseStale = true;
    string mouseError;
    List<BatteryInfo> bt = new List<BatteryInfo>();
    int mouseBusy, btBusy;
    string renderedKey;
    readonly Settings settings = Settings.Load();
    const string MouseKey = "logitech";

    public Overlay()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        Location = new Point(-10000, -10000);
        Size = new Size(1, 1);

        BuildMenu();
        menu.Opening += (s, e) => BuildMenu();

        mouseTimer.Interval = 5 * 60 * 1000;
        mouseTimer.Tick += (s, e) => PollMouse();
        btTimer.Interval = 15 * 1000;
        btTimer.Tick += (s, e) => PollBluetooth();
        placeTimer.Interval = 1000;
        placeTimer.Tick += (s, e) => Place();

        fgProc = (h, ev, hwnd, o, c, t, tm) => Place();
        SystemEvents.UserPreferenceChanged += OnPrefsChanged;
        SystemEvents.DisplaySettingsChanged += OnPrefsChanged;
    }

    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; cp.ExStyle |= WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_TOPMOST | WS_EX_NOACTIVATE; return cp; }
    }
    protected override bool ShowWithoutActivation { get { return true; } }

    // ---- instant reaction to device connect / disconnect ----
    // Windows sends WM_DEVICECHANGE when devices appear or disappear; we additionally subscribe to HID
    // interface arrival/removal (a BLE controller's HID node comes and goes with its connection).
    const int WM_DEVICECHANGE = 0x0219, DBT_DEVNODES_CHANGED = 0x0007, DBT_DEVICEARRIVAL = 0x8000, DBT_DEVICEREMOVECOMPLETE = 0x8004;
    [StructLayout(LayoutKind.Sequential)]
    struct DEV_BROADCAST_DEVICEINTERFACE { public int Size, DeviceType, Reserved; public Guid ClassGuid; public short Name; }
    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr RegisterDeviceNotification(IntPtr h, ref DEV_BROADCAST_DEVICEINTERFACE filter, int flags);
    [DllImport("user32.dll")] static extern bool UnregisterDeviceNotification(IntPtr h);
    [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid g);
    IntPtr devNotify;
    readonly System.Windows.Forms.Timer devDebounce = new System.Windows.Forms.Timer { Interval = 500 };
    readonly System.Windows.Forms.Timer devFollowUp = new System.Windows.Forms.Timer { Interval = 3000 };

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_DEVICECHANGE)
        {
            int ev = m.WParam.ToInt32();
            if (ev == DBT_DEVNODES_CHANGED || ev == DBT_DEVICEARRIVAL || ev == DBT_DEVICEREMOVECOMPLETE)
            {
                devDebounce.Stop(); devDebounce.Start(); // events come in bursts: wait until they settle
            }
        }
        base.WndProc(ref m);
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        Guid hid; HidD_GetHidGuid(out hid);
        var filter = new DEV_BROADCAST_DEVICEINTERFACE { DeviceType = 5 /* DBT_DEVTYP_DEVICEINTERFACE */, ClassGuid = hid };
        filter.Size = Marshal.SizeOf(filter);
        devNotify = RegisterDeviceNotification(Handle, ref filter, 0 /* DEVICE_NOTIFY_WINDOW_HANDLE */);
        devDebounce.Tick += (s, ev) => { devDebounce.Stop(); PollBluetooth(); devFollowUp.Stop(); devFollowUp.Start(); };
        devFollowUp.Tick += (s, ev) => { devFollowUp.Stop(); PollBluetooth(); }; // battery value may arrive a bit after connect
        fgHook = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, fgProc, 0, 0, WINEVENT_OUTOFCONTEXT);
        mouseTimer.Start(); btTimer.Start(); placeTimer.Start();
        PollMouse();
        PollBluetooth();
        Place();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        if (fgHook != IntPtr.Zero) UnhookWinEvent(fgHook);
        if (devNotify != IntPtr.Zero) UnregisterDeviceNotification(devNotify);
        SystemEvents.UserPreferenceChanged -= OnPrefsChanged;
        SystemEvents.DisplaySettingsChanged -= OnPrefsChanged;
        base.OnFormClosed(e);
    }

    void OnPrefsChanged(object s, EventArgs e) { renderedKey = null; Place(); }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Right) { SetForegroundWindow(Handle); menu.Show(Cursor.Position); }
    }
    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (e.Button == MouseButtons.Left) { PollMouse(); PollBluetooth(); }
    }

    // ---- polling (background threads) ----
    void RunAsync<T>(ref int busy, Func<T> work, Action<T> done)
    {
        if (Interlocked.Exchange(ref busy, 1) == 1) return;
        var ui = SynchronizationContext.Current;
        ThreadPool.QueueUserWorkItem(_ =>
        {
            T result = default(T);
            try { result = work(); } catch { }
            ui.Post(__ => done(result), null);
        });
    }

    // ---- right-click menu: one checkable item per device, then Refresh / Exit ----
    void BuildMenu()
    {
        menu.Items.Clear();
        bool any = false;
        if (mouse != null || mouseError != null || settings.IsHidden(MouseKey))
        {
            string name = mouse != null && mouse.Name != null ? mouse.Name
                : settings.IsHidden(MouseKey) ? settings.Hidden[MouseKey] : "Мышь Logitech";
            AddDeviceItem(MouseKey, name, mouse != null ? mouse.Percent + "%" : null);
            any = true;
        }
        foreach (var d in bt) { AddDeviceItem(d.Key, d.Name, d.Percent + "%"); any = true; }
        if (!any) menu.Items.Add(new ToolStripMenuItem("Устройства не найдены") { Enabled = false });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Обновить", null, (s, e) => { PollMouse(); PollBluetooth(); });
        menu.Items.Add("Выход", null, (s, e) => Close());
    }

    void AddDeviceItem(string key, string name, string percent)
    {
        bool visible = !settings.IsHidden(key);
        var item = new ToolStripMenuItem(name + (visible && percent != null ? "  —  " + percent : "")) { Checked = visible };
        item.Click += (s, e) => Toggle(key, name);
        menu.Items.Add(item);
    }

    void Toggle(string key, string name)
    {
        if (settings.IsHidden(key)) settings.Hidden.Remove(key); else settings.Hidden[key] = name;
        settings.Save();
        if (key == MouseKey && !settings.IsHidden(key)) PollMouse();
        Changed();
    }

    void PollMouse()
    {
        if (settings.IsHidden(MouseKey)) return; // hidden: don't talk to the mouse at all
        RunAsync(ref mouseBusy, () => HidPP.Query(null), info =>
        {
            mouseBusy = 0;
            if (info != null && info.Percent >= 0) { mouse = info; mouseOk = DateTime.Now; mouseStale = false; mouseError = null; }
            else { mouseStale = true; mouseError = info != null ? info.Error : "ошибка опроса"; }
            Changed();
        });
    }

    void PollBluetooth()
    {
        RunAsync(ref btBusy, () => BluetoothBattery.Query(), list =>
        {
            btBusy = 0;
            if (list != null) bt = list;
            Changed();
        });
    }

    void Changed()
    {
        var lines = new List<string>();
        bool mouseShown = !settings.IsHidden(MouseKey);
        if (mouseShown && mouse != null)
        {
            string line = (mouse.Name ?? "Мышь Logitech") + ": " + mouse.Percent + "%" + (mouse.Charging ? ", заряжается" : "");
            if (mouseStale) line += " (в " + mouseOk.ToString("HH:mm") + ", сейчас не отвечает)";
            lines.Add(line);
        }
        else if (mouseShown && mouseError != null) lines.Add("Мышь: " + mouseError);
        foreach (var d in bt) if (!settings.IsHidden(d.Key)) lines.Add(d.Name + ": " + d.Percent + "%");
        if (lines.Count == 0) lines.Add("Все устройства скрыты (правый клик — выбрать)");
        tip.SetToolTip(this, string.Join("\n", lines));
        renderedKey = null;
        Place();
    }

    List<Segment> Segments()
    {
        var segs = new List<Segment>();
        if (mouse != null && !settings.IsHidden(MouseKey))
            segs.Add(new Segment { Glyph = mouse.Glyph + (mouse.Charging ? "" : ""), Text = mouse.Percent + "%", Dim = mouseStale });
        foreach (var d in bt)
            if (!settings.IsHidden(d.Key)) segs.Add(new Segment { Glyph = d.Glyph, Text = d.Percent + "%" });
        if (segs.Count == 0)
            segs.Add(new Segment { Glyph = "", Text = "—", Dim = true });
        return segs;
    }

    // ---- placement ----
    static bool LightTaskbar()
    {
        try
        {
            using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                return k != null && Convert.ToInt32(k.GetValue("SystemUsesLightTheme", 0)) == 1;
        }
        catch { return false; }
    }

    static bool FullscreenAppActive()
    {
        int st;
        if (SHQueryUserNotificationState(out st) != 0) return false;
        return st == 2 || st == 3 || st == 4; // busy (fullscreen app) / D3D fullscreen / presentation mode
    }

    void Place()
    {
        if (!IsHandleCreated) return;
        IntPtr tb = FindWindow("Shell_TrayWnd", null);
        RECT r, n;
        if (tb == IntPtr.Zero || !GetWindowRect(tb, out r)) { HideLabel(); return; }
        IntPtr tray = FindWindowEx(tb, IntPtr.Zero, "TrayNotifyWnd", null);
        if (tray == IntPtr.Zero || !GetWindowRect(tray, out n)) { HideLabel(); return; }

        var screen = Screen.FromHandle(tb).Bounds;
        bool horizontal = (r.R - r.L) > (r.B - r.T);
        bool autoHidden = r.T >= screen.Bottom - 4 || r.B <= screen.Top + 4;
        if (!horizontal || autoHidden || FullscreenAppActive()) { HideLabel(); return; }

        float scale = GetDpiForWindow(tb) / 96f;
        bool light = LightTaskbar();
        var segs = Segments();
        int height = r.B - r.T;
        var key = new System.Text.StringBuilder();
        foreach (var s in segs) key.Append(s.Glyph).Append(s.Text).Append(s.Dim).Append('|');
        key.Append(light).Append('|').Append(scale).Append('|').Append(n.L).Append('|').Append(r.T).Append('|').Append(height);

        if (key.ToString() != renderedKey)
        {
            Render(segs, light, scale, n.L, r.T, height);
            renderedKey = key.ToString();
        }
        if (!Visible) ShowWindow(Handle, 4 /* SW_SHOWNOACTIVATE */);
        SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    void HideLabel()
    {
        if (Visible) ShowWindow(Handle, 0 /* SW_HIDE */);
    }

    static Font PickFont(string[] names, float px)
    {
        foreach (var nm in names)
        {
            var f = new Font(nm, px, FontStyle.Regular, GraphicsUnit.Pixel);
            if (string.Equals(f.Name, nm, StringComparison.OrdinalIgnoreCase)) return f;
            f.Dispose();
        }
        return new Font(FontFamily.GenericSansSerif, px, FontStyle.Regular, GraphicsUnit.Pixel);
    }

    void Render(List<Segment> segs, bool light, float scale, int trayLeft, int top, int height)
    {
        using (var iconFont = PickFont(new[] { "Segoe Fluent Icons", "Segoe MDL2 Assets" }, 14f * scale))
        using (var textFont = PickFont(new[] { "Segoe UI Variable Text", "Segoe UI" }, 12f * scale))
        using (var sf = new StringFormat(StringFormat.GenericTypographic))
        {
            sf.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces;
            int pad = (int)(6 * scale), gap = (int)(4 * scale), between = (int)(12 * scale);
            var gs = new SizeF[segs.Count]; var ts = new SizeF[segs.Count];
            float w = pad * 2 + between * (segs.Count - 1);
            using (var tmp = new Bitmap(1, 1))
            using (var g = Graphics.FromImage(tmp))
                for (int i = 0; i < segs.Count; i++)
                {
                    gs[i] = g.MeasureString(segs[i].Glyph, iconFont, PointF.Empty, sf);
                    ts[i] = g.MeasureString(segs[i].Text, textFont, PointF.Empty, sf);
                    w += gs[i].Width + gap + ts[i].Width;
                }
            int width = (int)Math.Ceiling(w);

            using (var bmp = new Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.FromArgb(1, 0, 0, 0)); // alpha 1: invisible but clickable
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                float x = pad;
                for (int i = 0; i < segs.Count; i++)
                {
                    int alpha = segs[i].Dim ? 130 : 255;
                    using (var b = new SolidBrush(light ? Color.FromArgb(alpha, 0, 0, 0) : Color.FromArgb(alpha, 255, 255, 255)))
                    {
                        g.DrawString(segs[i].Glyph, iconFont, b, x, (height - gs[i].Height) / 2f, sf);
                        x += gs[i].Width + gap;
                        g.DrawString(segs[i].Text, textFont, b, x, (height - ts[i].Height) / 2f, sf);
                        x += ts[i].Width + between;
                    }
                }
                PushBitmap(bmp, new POINT { X = trayLeft - width, Y = top });
            }
        }
    }

    void PushBitmap(Bitmap bmp, POINT pos)
    {
        IntPtr screenDc = GetDC(IntPtr.Zero), memDc = CreateCompatibleDC(screenDc);
        IntPtr hBmp = bmp.GetHbitmap(Color.FromArgb(0)), old = SelectObject(memDc, hBmp);
        try
        {
            var size = new SIZE { W = bmp.Width, H = bmp.Height };
            var src = new POINT();
            var blend = new BLENDFUNCTION { Op = 0, Flags = 0, Alpha = 255, Format = 1 /* AC_SRC_ALPHA */ };
            UpdateLayeredWindow(Handle, screenDc, ref pos, ref size, memDc, ref src, 0, ref blend, 2 /* ULW_ALPHA */);
        }
        finally
        {
            SelectObject(memDc, old); DeleteObject(hBmp); DeleteDC(memDc); ReleaseDC(IntPtr.Zero, screenDc);
        }
    }
}
