using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace ChunjiinPad
{
    static class Native
    {
        public const int WM_INPUT = 0x00FF;
        public const int WM_HOTKEY = 0x0312;
        public const uint RID_INPUT = 0x10000003;
        public const uint RIDI_PREPARSEDDATA = 0x20000005;
        public const uint RIM_TYPEHID = 2;
        public const uint RIDEV_INPUTSINK = 0x00000100;
        public const int HIDP_INPUT = 0;
        public const int HIDP_STATUS_SUCCESS = 0x00110000;
        public const int WH_MOUSE_LL = 14;

        [StructLayout(LayoutKind.Sequential)]
        public struct RAWINPUTDEVICE
        {
            public ushort usUsagePage;
            public ushort usUsage;
            public uint dwFlags;
            public IntPtr hwndTarget;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct RAWINPUTHEADER
        {
            public uint dwType;
            public uint dwSize;
            public IntPtr hDevice;
            public IntPtr wParam;
        }

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] devices, uint count, uint size);

        [DllImport("user32.dll")]
        public static extern uint GetRawInputData(IntPtr hRawInput, uint command, IntPtr data, ref uint size, uint headerSize);

        [DllImport("user32.dll", EntryPoint = "GetRawInputDeviceInfoW")]
        public static extern uint GetRawInputDeviceInfo(IntPtr hDevice, uint command, IntPtr data, ref uint size);

        [DllImport("hid.dll")]
        public static extern int HidP_GetCaps(IntPtr preparsed, byte[] caps);

        [DllImport("hid.dll")]
        public static extern int HidP_GetValueCaps(int reportType, byte[] valueCaps, ref ushort length, IntPtr preparsed);

        [DllImport("hid.dll")]
        public static extern int HidP_GetUsageValue(int reportType, ushort usagePage, ushort linkCollection, ushort usage,
            out uint value, IntPtr preparsed, byte[] report, uint reportLength);

        [DllImport("hid.dll")]
        public static extern int HidP_GetUsages(int reportType, ushort usagePage, ushort linkCollection, ushort[] usageList,
            ref uint usageLength, IntPtr preparsed, byte[] report, uint reportLength);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint vk);

        [DllImport("user32.dll")]
        public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        public delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc fn, IntPtr hMod, uint threadId);

        [DllImport("user32.dll")]
        public static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll")]
        public static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr GetModuleHandle(string name);

        // ---------- SendInput ----------
        [StructLayout(LayoutKind.Sequential)]
        struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr extra; }

        [StructLayout(LayoutKind.Sequential)]
        struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr extra; }

        [StructLayout(LayoutKind.Explicit)]
        struct InputUnion
        {
            [FieldOffset(0)] public MOUSEINPUT mi;
            [FieldOffset(0)] public KEYBDINPUT ki;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct INPUT { public uint type; public InputUnion u; }

        [DllImport("user32.dll", SetLastError = true)]
        static extern uint SendInput(uint n, INPUT[] inputs, int size);

        const uint INPUT_KEYBOARD = 1, KEYEVENTF_KEYUP = 2, KEYEVENTF_UNICODE = 4;
        public const ushort VK_BACK = 0x08, VK_RETURN = 0x0D;

        public class KeyBatch
        {
            readonly List<INPUT> list = new List<INPUT>();

            public KeyBatch Vk(ushort vk)
            {
                list.Add(Make(vk, 0, 0));
                list.Add(Make(vk, 0, KEYEVENTF_KEYUP));
                return this;
            }

            public KeyBatch Text(string s)
            {
                foreach (char c in s)
                {
                    list.Add(Make(0, c, KEYEVENTF_UNICODE));
                    list.Add(Make(0, c, KEYEVENTF_UNICODE | KEYEVENTF_KEYUP));
                }
                return this;
            }

            public void Send()
            {
                if (list.Count == 0) return;
                SendInput((uint)list.Count, list.ToArray(), Marshal.SizeOf<INPUT>());
                list.Clear();
            }

            static INPUT Make(ushort vk, ushort scan, uint flags) => new INPUT
            {
                type = INPUT_KEYBOARD,
                u = new InputUnion { ki = new KEYBDINPUT { wVk = vk, wScan = scan, dwFlags = flags } }
            };
        }
    }

    /// <summary>조합 중인 글자를 화면에 반영(바뀐 부분만 지우고 다시 입력).</summary>
    class Typer
    {
        string shown = "";

        public void Show(string s)
        {
            int p = 0;
            while (p < shown.Length && p < s.Length && shown[p] == s[p]) p++;
            var b = new Native.KeyBatch();
            for (int k = 0; k < shown.Length - p; k++) b.Vk(Native.VK_BACK);
            b.Text(s.Substring(p)).Send();
            shown = s;
        }

        public void Commit() => shown = "";
        public void Key(ushort vk) => new Native.KeyBatch().Vk(vk).Send();
        public void Text(string t) => new Native.KeyBatch().Text(t).Send();
    }
}
