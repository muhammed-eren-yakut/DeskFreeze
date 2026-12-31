using System.Runtime.InteropServices;
using System.Text;
using DeskFreeze.Models;

namespace DeskFreeze.Services;

internal static class NativeWindowInterop
{
    internal const int GWL_EXSTYLE = -20;
    internal const int WS_EX_TOOLWINDOW = 0x00000080;
    internal const int DWMWA_CLOAKED = 14;
    internal const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    internal const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    internal const int DWMWCP_ROUND = 2;
    internal const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    internal const uint PROCESS_QUERY_INFORMATION = 0x0400;
    internal const uint PROCESS_VM_READ = 0x0010;

    internal const int SW_SHOWNORMAL = 1;
    internal const int SW_SHOWMINIMIZED = 2;
    internal const int SW_SHOWMAXIMIZED = 3;
    internal const int SW_SHOWMINNOACTIVE = 7;
    internal const int SW_RESTORE = 9;

    internal const uint SWP_NOSIZE = 0x0001;
    internal const uint SWP_NOMOVE = 0x0002;
    internal const uint SWP_NOZORDER = 0x0004;
    internal const uint SWP_NOACTIVATE = 0x0010;
    internal static readonly IntPtr HWND_TOP = IntPtr.Zero;

    internal const int WM_CLOSE = 0x0010;
    internal const int WM_HOTKEY = 0x0312;
    internal const uint MOD_ALT = 0x0001;
    internal const uint MOD_CONTROL = 0x0002;
    internal const uint MOD_SHIFT = 0x0004;
    internal const uint MOD_NOREPEAT = 0x4000;

    internal delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    internal struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct WINDOWPLACEMENT
    {
        public int Length;
        public int Flags;
        public int ShowCmd;
        public POINT MinPosition;
        public POINT MaxPosition;
        public RECT NormalPosition;
    }

    [DllImport("user32.dll")]
    internal static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    internal static extern bool EnumChildWindows(IntPtr hWndParent, EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    internal static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    internal static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    internal static extern int GetWindowTextLength(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    internal static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    internal static extern bool GetWindowPlacement(IntPtr hWnd, ref WINDOWPLACEMENT lpwndpl);

    [DllImport("user32.dll")]
    internal static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    internal static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll", EntryPoint = "GetWindowLong")]
    internal static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    internal static extern bool SetWindowPos(
        IntPtr hWnd,
        IntPtr hWndInsertAfter,
        int x,
        int y,
        int cx,
        int cy,
        uint uFlags);

    [DllImport("user32.dll")]
    internal static extern bool BringWindowToTop(IntPtr hWnd);

    [DllImport("user32.dll")]
    internal static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    internal static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    internal static bool RequestGentleClose(IntPtr hWnd)
    {
        if (hWnd == IntPtr.Zero || !IsWindow(hWnd))
        {
            return false;
        }

        return PostMessage(hWnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
    }

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("dwmapi.dll")]
    internal static extern int DwmGetWindowAttribute(
        IntPtr hwnd,
        int dwAttribute,
        out int pvAttribute,
        int cbAttribute);

    [DllImport("dwmapi.dll")]
    internal static extern int DwmSetWindowAttribute(
        IntPtr hwnd,
        int dwAttribute,
        ref int pvAttribute,
        int cbAttribute);

    internal static void ApplyDarkTitleBar(IntPtr hWnd, bool isDark = true)
    {
        if (hWnd == IntPtr.Zero)
        {
            return;
        }

        try
        {
            var dark = isDark ? 1 : 0;
            _ = DwmSetWindowAttribute(hWnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, Marshal.SizeOf<int>());

            var round = DWMWCP_ROUND;
            _ = DwmSetWindowAttribute(hWnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, Marshal.SizeOf<int>());
        }
        catch
        {
            // Eski Windows sürümlerinde sessizce atla.
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    internal static extern bool QueryFullProcessImageName(
        IntPtr hProcess,
        uint dwFlags,
        StringBuilder lpExeName,
        ref uint lpdwSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern bool CloseHandle(IntPtr hObject);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool ReadProcessMemory(
        IntPtr hProcess,
        IntPtr lpBaseAddress,
        [Out] byte[] lpBuffer,
        int dwSize,
        out IntPtr lpNumberOfBytesRead);

    [DllImport("ntdll.dll")]
    private static extern int NtQueryInformationProcess(
        IntPtr processHandle,
        int processInformationClass,
        ref PROCESS_BASIC_INFORMATION processInformation,
        int processInformationLength,
        out int returnLength);

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_BASIC_INFORMATION
    {
        public IntPtr Reserved1;
        public IntPtr PebBaseAddress;
        public IntPtr Reserved2_0;
        public IntPtr Reserved2_1;
        public IntPtr UniqueProcessId;
        public IntPtr Reserved3;
    }

    internal static string? TryGetProcessCommandLine(uint processId)
    {
        if (!Environment.Is64BitProcess)
        {
            return null;
        }

        var handle = OpenProcess(PROCESS_QUERY_INFORMATION | PROCESS_VM_READ, bInheritHandle: false, processId);
        if (handle == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var pbi = new PROCESS_BASIC_INFORMATION();
            var status = NtQueryInformationProcess(handle, 0, ref pbi, Marshal.SizeOf<PROCESS_BASIC_INFORMATION>(), out _);
            if (status != 0 || pbi.PebBaseAddress == IntPtr.Zero)
            {
                return null;
            }

            // 64-bit PEB: ProcessParameters pointer at offset 0x20
            var ptrBuf = new byte[8];
            if (!ReadProcessMemory(handle, IntPtr.Add(pbi.PebBaseAddress, 0x20), ptrBuf, 8, out _))
            {
                return null;
            }

            var processParams = new IntPtr(BitConverter.ToInt64(ptrBuf, 0));
            if (processParams == IntPtr.Zero)
            {
                return null;
            }

            // 64-bit RTL_USER_PROCESS_PARAMETERS: CommandLine UNICODE_STRING at offset 0x70
            // Layout: ushort Length (0), ushort MaximumLength (2), 4 bytes pad, IntPtr Buffer (8)
            var unicodeStrBuf = new byte[16];
            if (!ReadProcessMemory(handle, IntPtr.Add(processParams, 0x70), unicodeStrBuf, 16, out _))
            {
                return null;
            }

            var byteLen = BitConverter.ToUInt16(unicodeStrBuf, 0);
            var cmdBufferPtr = new IntPtr(BitConverter.ToInt64(unicodeStrBuf, 8));
            if (byteLen == 0 || byteLen > 32768 || cmdBufferPtr == IntPtr.Zero)
            {
                return null;
            }

            var cmdBytes = new byte[byteLen];
            if (!ReadProcessMemory(handle, cmdBufferPtr, cmdBytes, byteLen, out _))
            {
                return null;
            }

            return Encoding.Unicode.GetString(cmdBytes).Trim();
        }
        catch
        {
            return null;
        }
        finally
        {
            _ = CloseHandle(handle);
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessWorkingSetSize(
        IntPtr hProcess,
        IntPtr dwMinimumWorkingSetSize,
        IntPtr dwMaximumWorkingSetSize);

    internal static void TrimWorkingSet()
    {
        try
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Optimized, blocking: false);
            using var proc = System.Diagnostics.Process.GetCurrentProcess();
            _ = SetProcessWorkingSetSize(proc.Handle, new IntPtr(-1), new IntPtr(-1));
        }
        catch
        {
            // Bellek sıkıştırma hatası uygulamayı etkilememeli.
        }
    }

    internal static string GetWindowClassName(IntPtr hWnd)
    {
        var sb = new StringBuilder(256);
        var len = GetClassName(hWnd, sb, sb.Capacity);
        return len > 0 ? sb.ToString(0, len) : string.Empty;
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath(
        [MarshalAs(UnmanagedType.LPStruct)] Guid rfid,
        uint dwFlags,
        IntPtr hToken,
        out IntPtr ppszPath);

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct PROPERTYKEY
    {
        public Guid fmtid;
        public uint pid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROPVARIANT
    {
        public ushort vt;
        public ushort wReserved1;
        public ushort wReserved2;
        public ushort wReserved3;
        public IntPtr ptr;
        public IntPtr ptr2;
    }

    [ComImport]
    [Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        int GetCount(out uint cProps);
        int GetAt(uint iProp, out PROPERTYKEY pkey);
        int GetValue(ref PROPERTYKEY key, out PROPVARIANT pv);
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetPropertyStoreForWindow(
        IntPtr hwnd,
        ref Guid riid,
        out IPropertyStore ppv);

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PROPVARIANT pvar);

    private static readonly Guid PropertyStoreIid = new("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99");
    private static readonly Guid AppUserModelFmtId = new("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3");

    internal static string? TryGetWindowAppUserModelId(IntPtr hWnd)
    {
        if (hWnd == IntPtr.Zero)
        {
            return null;
        }

        IPropertyStore? store = null;
        try
        {
            var iid = PropertyStoreIid;
            if (SHGetPropertyStoreForWindow(hWnd, ref iid, out store) != 0 || store is null)
            {
                return null;
            }

            var key = new PROPERTYKEY { fmtid = AppUserModelFmtId, pid = 5 };
            if (store.GetValue(ref key, out var pv) != 0)
            {
                return null;
            }

            try
            {
                // VT_LPWSTR == 31
                if (pv.vt == 31 && pv.ptr != IntPtr.Zero)
                {
                    return Marshal.PtrToStringUni(pv.ptr)?.Trim();
                }

                return null;
            }
            finally
            {
                _ = PropVariantClear(ref pv);
            }
        }
        catch
        {
            return null;
        }
        finally
        {
            if (store is not null && Marshal.IsComObject(store))
            {
                try
                {
                    Marshal.ReleaseComObject(store);
                }
                catch
                {
                    // Yoksay.
                }
            }
        }
    }

    internal static string? TryGetKnownFolderPath(Guid folderId)
    {
        var ptr = IntPtr.Zero;
        try
        {
            if (SHGetKnownFolderPath(folderId, 0, IntPtr.Zero, out ptr) == 0 && ptr != IntPtr.Zero)
            {
                return Marshal.PtrToStringUni(ptr);
            }

            return null;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (ptr != IntPtr.Zero)
            {
                Marshal.FreeCoTaskMem(ptr);
            }
        }
    }

    internal static bool IsCloaked(IntPtr hWnd)
    {
        return DwmGetWindowAttribute(hWnd, DWMWA_CLOAKED, out var cloaked, Marshal.SizeOf<int>()) == 0 &&
               cloaked != 0;
    }

    internal static string GetTitle(IntPtr hWnd)
    {
        var length = GetWindowTextLength(hWnd);
        if (length <= 0)
        {
            return string.Empty;
        }

        var sb = new StringBuilder(length + 1);
        _ = GetWindowText(hWnd, sb, sb.Capacity);
        return sb.ToString().Trim();
    }

    internal static string? TryGetProcessImagePath(uint processId)
    {
        var handle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, bInheritHandle: false, processId);
        if (handle == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var capacity = 1024u;
            var sb = new StringBuilder((int)capacity);
            if (QueryFullProcessImageName(handle, 0, sb, ref capacity) && capacity > 0)
            {
                return sb.ToString();
            }

            return null;
        }
        finally
        {
            _ = CloseHandle(handle);
        }
    }

    internal static bool TryGetWindowGeometry(
        IntPtr hWnd,
        out int x,
        out int y,
        out int width,
        out int height,
        out SavedWindowState state)
    {
        x = y = width = height = 0;
        state = SavedWindowState.Normal;

        if (hWnd == IntPtr.Zero || !IsWindow(hWnd))
        {
            return false;
        }

        var placement = new WINDOWPLACEMENT
        {
            Length = Marshal.SizeOf<WINDOWPLACEMENT>()
        };

        if (!GetWindowPlacement(hWnd, ref placement))
        {
            return false;
        }

        state = placement.ShowCmd switch
        {
            SW_SHOWMAXIMIZED => SavedWindowState.Maximized,
            SW_SHOWMINIMIZED or SW_SHOWMINNOACTIVE => SavedWindowState.Minimized,
            _ => SavedWindowState.Normal
        };

        RECT rect;
        if (state == SavedWindowState.Normal && GetWindowRect(hWnd, out var liveRect))
        {
            rect = liveRect;
        }
        else
        {
            rect = placement.NormalPosition;
        }

        x = rect.Left;
        y = rect.Top;
        width = rect.Right - rect.Left;
        height = rect.Bottom - rect.Top;
        return width > 0 && height > 0;
    }

    internal static void ApplyWindowPlacement(
        IntPtr hWnd,
        int x,
        int y,
        int width,
        int height,
        SavedWindowState state)
    {
        if (hWnd == IntPtr.Zero || !IsWindow(hWnd))
        {
            return;
        }

        var placement = new WINDOWPLACEMENT
        {
            Length = Marshal.SizeOf<WINDOWPLACEMENT>()
        };
        var hasPlacement = GetWindowPlacement(hWnd, ref placement);
        var isMinimized = hasPlacement && placement.ShowCmd is SW_SHOWMINIMIZED or SW_SHOWMINNOACTIVE;
        var isMaximized = hasPlacement && placement.ShowCmd == SW_SHOWMAXIMIZED;

        if ((isMinimized && state != SavedWindowState.Minimized) ||
            (isMaximized && state == SavedWindowState.Normal))
        {
            _ = ShowWindow(hWnd, SW_RESTORE);
            isMinimized = false;
            isMaximized = false;
        }

        if (!isMaximized && width > 0 && height > 0)
        {
            var workAreas = Screen.AllScreens.Select(s => s.WorkingArea).ToArray();
            var (cx, cy, cw, ch) = ClampToVisibleWorkArea(x, y, width, height, workAreas);
            _ = SetWindowPos(hWnd, IntPtr.Zero, cx, cy, cw, ch, SWP_NOZORDER | SWP_NOACTIVATE);
        }

        switch (state)
        {
            case SavedWindowState.Maximized when !isMaximized:
                _ = ShowWindow(hWnd, SW_SHOWMAXIMIZED);
                break;
            case SavedWindowState.Minimized when !isMinimized:
                _ = ShowWindow(hWnd, SW_SHOWMINNOACTIVE);
                break;
        }
    }

    internal static (int X, int Y, int Width, int Height) ClampToVisibleWorkArea(
        int x,
        int y,
        int width,
        int height,
        IReadOnlyList<Rectangle> workAreas)
    {
        if (workAreas is null || workAreas.Count == 0 || width <= 0 || height <= 0)
        {
            return (x, y, width, height);
        }

        var target = new Rectangle(x, y, width, height);
        foreach (var area in workAreas)
        {
            var overlap = Rectangle.Intersect(target, area);
            if (overlap.Width >= Math.Min(100, width) && overlap.Height >= Math.Min(50, height))
            {
                return (x, y, width, height);
            }
        }

        // Bağlantısı kesilmiş monitör veya ekran dışı koordinat: en yakın çalışma alanına çek
        var targetCenterX = x + (width / 2L);
        var targetCenterY = y + (height / 2L);
        var bestArea = workAreas[0];
        var bestDistSq = long.MaxValue;

        foreach (var area in workAreas)
        {
            var cx = Math.Clamp(targetCenterX, area.Left, area.Right);
            var cy = Math.Clamp(targetCenterY, area.Top, area.Bottom);
            var dx = targetCenterX - cx;
            var dy = targetCenterY - cy;
            var distSq = (dx * dx) + (dy * dy);
            if (distSq < bestDistSq)
            {
                bestDistSq = distSq;
                bestArea = area;
            }
        }

        var clampedWidth = Math.Min(width, bestArea.Width);
        var clampedHeight = Math.Min(height, bestArea.Height);
        var clampedX = Math.Clamp(x, bestArea.Left, bestArea.Right - clampedWidth);
        var clampedY = Math.Clamp(y, bestArea.Top, bestArea.Bottom - clampedHeight);
        return (clampedX, clampedY, clampedWidth, clampedHeight);
    }

    internal static Dictionary<IntPtr, int> CaptureTopLevelZOrderMap()
    {
        var map = new Dictionary<IntPtr, int>();
        var ownPid = (uint)Environment.ProcessId;
        var rank = 0;

        try
        {
            EnumWindows((hWnd, _) =>
            {
                if (!IsWindowVisible(hWnd) || IsCloaked(hWnd))
                {
                    return true;
                }

                var exStyle = GetWindowLong(hWnd, GWL_EXSTYLE);
                if ((exStyle & WS_EX_TOOLWINDOW) != 0)
                {
                    return true;
                }

                GetWindowThreadProcessId(hWnd, out var pid);
                if (pid == 0 || pid == ownPid)
                {
                    return true;
                }

                map[hWnd] = rank++;
                return true;
            }, IntPtr.Zero);
        }
        catch
        {
            // Yoksay.
        }

        return map;
    }

    internal static List<IntPtr> OrderHandlesFrontToBack(
        IEnumerable<(IntPtr Handle, int? ZOrder, SavedWindowState State)> items)
    {
        var result = new List<IntPtr>();
        var seen = new HashSet<IntPtr>();

        var ordered = items
            .Select((item, idx) => (item.Handle, item.ZOrder, item.State, Index: idx))
            .Where(x => x.Handle != IntPtr.Zero && x.State != SavedWindowState.Minimized)
            .OrderBy(x => x.ZOrder.HasValue ? 0 : 1)
            .ThenBy(x => x.ZOrder ?? int.MaxValue)
            .ThenBy(x => x.Index);

        foreach (var entry in ordered)
        {
            if (seen.Add(entry.Handle))
            {
                result.Add(entry.Handle);
            }
        }

        return result;
    }

    internal static void ApplyZOrderStack(IReadOnlyList<IntPtr> orderedFrontToBack)
    {
        var valid = new List<IntPtr>(orderedFrontToBack.Count);
        foreach (var h in orderedFrontToBack)
        {
            if (h != IntPtr.Zero && IsWindow(h) && IsWindowVisible(h))
            {
                valid.Add(h);
            }
        }

        if (valid.Count == 0)
        {
            return;
        }

        var front = valid[0];
        _ = SetWindowPos(front, HWND_TOP, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        _ = BringWindowToTop(front);
        _ = SetForegroundWindow(front);

        for (var i = 1; i < valid.Count; i++)
        {
            _ = SetWindowPos(valid[i], valid[i - 1], 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        }
    }
}
