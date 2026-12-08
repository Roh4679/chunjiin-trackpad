using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ChunjiinPad
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            Application.SetHighDpiMode(HighDpiMode.SystemAware);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using (var form = new PadForm())
                Application.Run(new ApplicationContext());
        }
    }

    class TouchDevice
    {
        public IntPtr Preparsed;
        public List<ushort> Links = new List<ushort>(); // 손가락(접점)별 링크 컬렉션
        public int MinX, MaxX, MinY, MaxY;
        public bool HasCount;
        public ushort CountLink;
    }

    class PadForm : Form
    {
        const int HOTKEY_ID = 1;
        const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_NOREPEAT = 0x4000, VK_SPACE = 0x20;

        // 3열 x 4행 배치
        static readonly string[] Labels =
        {
            "ㅣ", "ㆍ", "ㅡ",
            "ㄱㅋ", "ㄴㄹ", "ㄷㅌ",
            "ㅂㅍ", "ㅅㅎ", "ㅈㅊ",
            "", "ㅇㅁ", "띄어쓰기",
        };
        // 칸 → 자음 키 번호 (-1: 자음 아님)
        static readonly int[] ConsKey = { -1, -1, -1, 0, 1, 2, 3, 4, 5, -1, 6, -1 };

        readonly CheonjiinEngine engine = new CheonjiinEngine();
        readonly Typer typer = new Typer();
        readonly Dictionary<IntPtr, TouchDevice> devices = new Dictionary<IntPtr, TouchDevice>();
        readonly Native.LowLevelMouseProc hookProc;
        readonly NotifyIcon tray;
        readonly Timer flashTimer;
        IntPtr hook;
        bool active;
        int flashCell = -1;

        // 탭 판정 상태
        bool touching, moved;
        // 트랙패드 왼쪽 이 비율만큼은 키패드, 나머지 오른쪽은 마우스
        const double KeypadFraction = 2.0 / 3.0;
        bool touchInKeypad;
        DateTime keypadLiftTime = DateTime.MinValue;
        DateTime downTime;
        int downX, downY, maxContacts;
        string debugInfo = "";

        public PadForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.FromArgb(28, 28, 32);
            Opacity = 0.88;
            DoubleBuffered = true;
            AutoScaleMode = AutoScaleMode.None;
            var wa = Screen.PrimaryScreen.WorkingArea;
            Size = new Size(450, 380);
            Location = new Point(wa.Right - Width - 24, wa.Bottom - Height - 24);

            hookProc = MouseHook;

            var menu = new ContextMenuStrip();
            menu.Items.Add("천지인 켜기/끄기 (Ctrl+Alt+Space)", null, (s, e) => SetActive(!active));
            menu.Items.Add("종료", null, (s, e) => { SetActive(false); tray.Visible = false; Application.Exit(); });
            tray = new NotifyIcon
            {
                Icon = SystemIcons.Application,
                Text = "천지인 트랙패드 (꺼짐)",
                ContextMenuStrip = menu,
                Visible = true,
            };
            tray.DoubleClick += (s, e) => SetActive(!active);

            flashTimer = new Timer { Interval = 150 };
            flashTimer.Tick += (s, e) => { flashTimer.Stop(); flashCell = -1; Invalidate(); };

            _ = Handle; // 숨긴 상태로 창 핸들 생성 (Raw Input 수신용)
        }

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                // TOOLWINDOW | TRANSPARENT(클릭 통과) | NOACTIVATE | TOPMOST
                cp.ExStyle |= 0x80 | 0x20 | 0x08000000 | 0x8;
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            var rid = new[]
            {
                // Digitizer(0x0D) / Touch Pad(0x05) = 정밀 터치패드
                new Native.RAWINPUTDEVICE { usUsagePage = 0x0D, usUsage = 0x05, dwFlags = Native.RIDEV_INPUTSINK, hwndTarget = Handle }
            };
            if (!Native.RegisterRawInputDevices(rid, 1, (uint)Marshal.SizeOf<Native.RAWINPUTDEVICE>()))
                MessageBox.Show("터치패드 입력을 등록하지 못했어요.", "천지인 트랙패드");

            if (!Native.RegisterHotKey(Handle, HOTKEY_ID, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, VK_SPACE))
                MessageBox.Show("Ctrl+Alt+Space 단축키를 다른 프로그램이 쓰고 있어요.\n트레이 아이콘을 더블클릭해서 켜고 끌 수 있어요.", "천지인 트랙패드");
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_INPUT) HandleRawInput(m.LParam);
            else if (m.Msg == Native.WM_HOTKEY && m.WParam == (IntPtr)HOTKEY_ID) SetActive(!active);
            base.WndProc(ref m);
        }

        void SetActive(bool on)
        {
            if (on == active) return;
            active = on;
            touching = false;
            if (on)
            {
                // 켜져 있는 동안 커서 이동·클릭·스크롤을 막음
                hook = Native.SetWindowsHookEx(Native.WH_MOUSE_LL, hookProc, Native.GetModuleHandle(null), 0);
                Show();
            }
            else
            {
                engine.Clear();
                typer.Commit();
                if (hook != IntPtr.Zero) { Native.UnhookWindowsHookEx(hook); hook = IntPtr.Zero; }
                Hide();
            }
            tray.Text = on ? "천지인 트랙패드 (켜짐)" : "천지인 트랙패드 (꺼짐)";
            Invalidate();
        }

        IntPtr MouseHook(int nCode, IntPtr wParam, IntPtr lParam)
        {
            // 키패드 영역을 만지는 동안(+손 뗀 직후 탭 클릭)만 마우스를 막음
            if (nCode >= 0 && active &&
                ((touching && touchInKeypad) || (DateTime.Now - keypadLiftTime).TotalMilliseconds < 400))
                return (IntPtr)1;
            return Native.CallNextHookEx(hook, nCode, wParam, lParam);
        }

        // ---------------- Raw Input ----------------

        void HandleRawInput(IntPtr lParam)
        {
            int headerSize = Marshal.SizeOf<Native.RAWINPUTHEADER>();
            uint size = 0;
            Native.GetRawInputData(lParam, Native.RID_INPUT, IntPtr.Zero, ref size, (uint)headerSize);
            if (size == 0) return;
            IntPtr buf = Marshal.AllocHGlobal((int)size);
            try
            {
                if (Native.GetRawInputData(lParam, Native.RID_INPUT, buf, ref size, (uint)headerSize) != size) return;
                var header = Marshal.PtrToStructure<Native.RAWINPUTHEADER>(buf);
                if (header.dwType != Native.RIM_TYPEHID) return;
                var dev = GetDevice(header.hDevice);
                if (dev == null) return;

                int sizeHid = Marshal.ReadInt32(buf, headerSize);
                int count = Marshal.ReadInt32(buf, headerSize + 4);
                for (int k = 0; k < count; k++)
                {
                    var report = new byte[sizeHid];
                    Marshal.Copy(buf + headerSize + 8 + k * sizeHid, report, 0, sizeHid);
                    ProcessReport(dev, report);
                }
            }
            finally { Marshal.FreeHGlobal(buf); }
        }

        TouchDevice GetDevice(IntPtr h)
        {
            if (devices.TryGetValue(h, out var cached)) return cached;
            TouchDevice dev = null;
            try
            {
                uint sz = 0;
                Native.GetRawInputDeviceInfo(h, Native.RIDI_PREPARSEDDATA, IntPtr.Zero, ref sz);
                if (sz == 0) return null;
                IntPtr pp = Marshal.AllocHGlobal((int)sz);
                Native.GetRawInputDeviceInfo(h, Native.RIDI_PREPARSEDDATA, pp, ref sz);

                var caps = new byte[64];
                if (Native.HidP_GetCaps(pp, caps) != Native.HIDP_STATUS_SUCCESS) return null;
                ushort nVal = BitConverter.ToUInt16(caps, 48); // NumberInputValueCaps
                var vc = new byte[72 * nVal];
                ushort len = nVal;
                if (Native.HidP_GetValueCaps(Native.HIDP_INPUT, vc, ref len, pp) != Native.HIDP_STATUS_SUCCESS) return null;

                dev = new TouchDevice { Preparsed = pp, MinX = int.MaxValue };
                for (int i = 0; i < len; i++)
                {
                    int o = i * 72;
                    ushort page = BitConverter.ToUInt16(vc, o);
                    ushort link = BitConverter.ToUInt16(vc, o + 6);
                    ushort usage = BitConverter.ToUInt16(vc, o + 56);
                    int lmin = BitConverter.ToInt32(vc, o + 40);
                    int lmax = BitConverter.ToInt32(vc, o + 44);
                    if (page == 0x01 && usage == 0x30)
                    {
                        if (!dev.Links.Contains(link)) dev.Links.Add(link);
                        if (dev.MinX == int.MaxValue) { dev.MinX = lmin; dev.MaxX = lmax; }
                    }
                    else if (page == 0x01 && usage == 0x31 && dev.MaxY == 0)
                    {
                        dev.MinY = lmin; dev.MaxY = lmax;
                    }
                    else if (page == 0x0D && usage == 0x54)
                    {
                        dev.HasCount = true; dev.CountLink = link;
                    }
                }
                dev.Links.Sort();
                if (dev.Links.Count == 0 || dev.MaxX <= dev.MinX || dev.MaxY <= dev.MinY) dev = null;
            }
            finally { devices[h] = dev; }
            return dev;
        }

        bool Tip(TouchDevice d, ushort link, byte[] r)
        {
            var usages = new ushort[32];
            uint n = (uint)usages.Length;
            if (Native.HidP_GetUsages(Native.HIDP_INPUT, 0x0D, link, usages, ref n, d.Preparsed, r, (uint)r.Length)
                != Native.HIDP_STATUS_SUCCESS) return false;
            for (int i = 0; i < n; i++) if (usages[i] == 0x42) return true; // Tip Switch
            return false;
        }

        void ProcessReport(TouchDevice d, byte[] r)
        {
            if (!active) return;
            uint len = (uint)r.Length;

            int contacts = 1;
            if (d.HasCount && Native.HidP_GetUsageValue(Native.HIDP_INPUT, 0x0D, d.CountLink, 0x54, out uint c,
                    d.Preparsed, r, len) == Native.HIDP_STATUS_SUCCESS)
            {
                contacts = (int)c;
                if (contacts == 0) return; // 하이브리드 모드의 이어지는 보고서
            }

            ushort first = d.Links[0];
            if (Native.HidP_GetUsageValue(Native.HIDP_INPUT, 0x01, first, 0x30, out uint x, d.Preparsed, r, len) != Native.HIDP_STATUS_SUCCESS) return;
            Native.HidP_GetUsageValue(Native.HIDP_INPUT, 0x01, first, 0x31, out uint y, d.Preparsed, r, len);

            bool anyTip = false;
            for (int i = 0; i < Math.Min(contacts, d.Links.Count); i++)
                if (Tip(d, d.Links[i], r)) { anyTip = true; break; }

            debugInfo = $"좌표 {x},{y}  범위 X {d.MinX}~{d.MaxX}, Y {d.MinY}~{d.MaxY}  손가락 {contacts}";
            Invalidate();

            var now = DateTime.Now;
            if (anyTip)
            {
                if (!touching)
                {
                    touching = true; moved = false;
                    downTime = now; downX = (int)x; downY = (int)y; maxContacts = contacts;
                    touchInKeypad = downX - d.MinX < (d.MaxX - d.MinX) * KeypadFraction;
                }
                else
                {
                    maxContacts = Math.Max(maxContacts, contacts);
                    if (maxContacts == 1 &&
                        (Math.Abs((int)x - downX) > (d.MaxX - d.MinX) * 0.07 ||
                         Math.Abs((int)y - downY) > (d.MaxY - d.MinY) * 0.07))
                        moved = true;
                }
            }
            else if (touching)
            {
                touching = false;
                if (!touchInKeypad) return; // 마우스 영역
                keypadLiftTime = now;
                if (!moved && (now - downTime).TotalMilliseconds < 450)
                {
                    if (maxContacts >= 2) PressEnter();
                    else
                    {
                        int col = (int)((downX - d.MinX) * 3 / ((d.MaxX - d.MinX + 1) * KeypadFraction));
                        int row = (downY - d.MinY) * 4 / (d.MaxY - d.MinY + 1);
                        col = Math.Max(0, Math.Min(2, col));
                        row = Math.Max(0, Math.Min(3, row));
                        Press(row * 3 + col);
                    }
                }
            }
        }

        // ---------------- 입력 처리 ----------------

        void Press(int cell)
        {
            var now = DateTime.Now;
            switch (cell)
            {
                case 0: engine.AddStroke('i'); typer.Show(engine.Text()); break;
                case 1: engine.AddStroke('.'); typer.Show(engine.Text()); break;
                case 2: engine.AddStroke('-'); typer.Show(engine.Text()); break;
                case 9: // 빈 칸
                    return;
                case 11: // 띄어쓰기
                    engine.Clear(); typer.Commit(); typer.Text(" ");
                    break;
                default:
                    engine.AddConsonant(ConsKey[cell], now);
                    typer.Show(engine.Text());
                    break;
            }
            flashCell = cell;
            flashTimer.Stop(); flashTimer.Start();
            Invalidate();
        }

        void PressEnter()
        {
            engine.Clear(); typer.Commit(); typer.Key(Native.VK_RETURN);
            Invalidate();
        }

        // ---------------- 화면 ----------------

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            const int top = 44;
            int padW = (int)(ClientSize.Width * KeypadFraction);
            int cw = padW / 3, ch = (ClientSize.Height - top) / 4;

            using (var small = new Font("Malgun Gothic", 9f))
            using (var big = new Font("Malgun Gothic", 18f, FontStyle.Bold))
            using (var mid = new Font("Malgun Gothic", 11f, FontStyle.Bold))
            using (var grid = new Pen(Color.FromArgb(80, 80, 90)))
            using (var hi = new SolidBrush(Color.FromArgb(70, 120, 220)))
            {
                string comp = engine.Text();
                g.DrawString("천지인  ·  두 손가락 탭 = Enter  ·  Ctrl+Alt+Space 끄기", small, Brushes.Gray, 8, 4);
                g.DrawString(comp.Length > 0 ? "조합 중: " + comp : debugInfo, comp.Length > 0 ? mid : small, comp.Length > 0 ? Brushes.White : Brushes.Orange, 8, 22);

                var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                for (int i = 0; i < 12; i++)
                {
                    var rc = new Rectangle((i % 3) * cw, top + (i / 3) * ch, cw, ch);
                    if (i == flashCell) g.FillRectangle(hi, rc);
                    g.DrawRectangle(grid, rc);
                    g.DrawString(Labels[i], Labels[i].Length > 2 ? mid : big, Brushes.White, rc, fmt);
                }
                var mouseRc = new Rectangle(padW, top, ClientSize.Width - padW - 1, ch * 4);
                using (var mb = new SolidBrush(Color.FromArgb(45, 45, 52))) g.FillRectangle(mb, mouseRc);
                g.DrawRectangle(grid, mouseRc);
                g.DrawString("마우스", mid, Brushes.Gray, mouseRc, fmt);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (hook != IntPtr.Zero) Native.UnhookWindowsHookEx(hook);
                if (IsHandleCreated) Native.UnregisterHotKey(Handle, HOTKEY_ID);
                tray.Dispose();
                flashTimer.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
