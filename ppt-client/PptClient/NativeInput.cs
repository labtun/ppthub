using System.Runtime.InteropServices;
using System.Text;

namespace PptClient;

public static class NativeInput
{
    private const uint KeyUp = 0x0002;
    private const int SwRestore = 9;
    private const uint GwOwner = 4;
    private const int HwndTopMost = -1;
    private const int HwndNoTopMost = -2;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpShowWindow = 0x0040;
    private const byte VkMenu = 0x12; // Alt

    public const ushort VkPrior = 0x21; // PageUp
    public const ushort VkNext = 0x22;  // PageDown
    public const ushort VkF5 = 0x74;

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool BringWindowToTop(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out Rect rect);

    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder className, int maxCount);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
        public int Width => Right - Left;
        public int Height => Bottom - Top;
    }

    public static void SendKey(ushort vk)
    {
        keybd_event((byte)vk, 0, 0, UIntPtr.Zero);
        Thread.Sleep(30);
        keybd_event((byte)vk, 0, KeyUp, UIntPtr.Zero);
    }

    public static bool Activate(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return false;
        ShowWindow(hwnd, SwRestore);
        // 先把窗口临时置顶一次再取消置顶，让它浮到 z 序顶部；随后切到前台。
        SetWindowPos(hwnd, (IntPtr)HwndTopMost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpShowWindow);
        SetWindowPos(hwnd, (IntPtr)HwndNoTopMost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpShowWindow);
        var ok = SetForegroundWindow(hwnd);
        if (!ok || GetForegroundWindow() != hwnd)
        {
            // 某些情况下前台锁会阻止切换，附加到前台/目标线程并模拟一次 Alt 键后再试。
            var fg = GetForegroundWindow();
            var fgThread = fg != IntPtr.Zero ? GetWindowThreadProcessId(fg, out _) : 0;
            var targetThread = GetWindowThreadProcessId(hwnd, out _);
            var currentThread = GetCurrentThreadId();
            var attachedTarget = targetThread != 0 && targetThread != currentThread
                                 && AttachThreadInput(currentThread, targetThread, true);
            var attachedFg = fgThread != 0 && fgThread != currentThread && fgThread != targetThread
                             && AttachThreadInput(currentThread, fgThread, true);
            keybd_event(VkMenu, 0, 0, UIntPtr.Zero);
            keybd_event(VkMenu, 0, KeyUp, UIntPtr.Zero);
            BringWindowToTop(hwnd);
            ok = SetForegroundWindow(hwnd);
            if (attachedFg) AttachThreadInput(currentThread, fgThread, false);
            if (attachedTarget) AttachThreadInput(currentThread, targetThread, false);
        }
        Thread.Sleep(100);
        return ok || GetForegroundWindow() == hwnd;
    }

    public static IntPtr FindSlideshowWindow(int pid)
    {
        IntPtr best = IntPtr.Zero;
        long bestArea = -1;
        EnumWindows((hwnd, _) =>
        {
            GetWindowThreadProcessId(hwnd, out var winPid);
            if (winPid != (uint)pid) return true;
            if (!IsWindowVisible(hwnd)) return true;
            GetWindowRect(hwnd, out var rect);
            var area = (long)Math.Max(0, rect.Width) * Math.Max(0, rect.Height);
            var sb = new StringBuilder(256);
            GetClassName(hwnd, sb, sb.Capacity);
            var cls = sb.ToString();
            var isSlideshow = cls.Equals("screenClass", StringComparison.OrdinalIgnoreCase)
                              || cls.Contains("WPS", StringComparison.OrdinalIgnoreCase);
            if (isSlideshow) area += 1_000_000_000L;
            if (area > bestArea)
            {
                bestArea = area;
                best = hwnd;
            }
            return true;
        }, IntPtr.Zero);
        return best;
    }

    public static bool HasSlideshowWindow(int pid)
    {
        var found = false;
        EnumWindows((hwnd, _) =>
        {
            GetWindowThreadProcessId(hwnd, out var winPid);
            if (winPid != (uint)pid) return true;
            if (!IsWindowVisible(hwnd)) return true;
            var sb = new StringBuilder(256);
            GetClassName(hwnd, sb, sb.Capacity);
            var cls = sb.ToString();
            if (cls.Equals("screenClass", StringComparison.OrdinalIgnoreCase)
                || cls.Contains("WPS", StringComparison.OrdinalIgnoreCase))
            {
                found = true;
                return false;
            }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    public static IntPtr ForegroundWindow => GetForegroundWindow();
}
