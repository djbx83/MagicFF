using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace MagicFF.App.Services;

/// <summary>A top-level window that can be captured.</summary>
public sealed record CapturableWindow(long Handle, string Title, string ProcessName);

/// <summary>A monitor, in the order Windows enumerates them (the index gfxcapture expects).</summary>
public sealed record MonitorInfo(int Index, int Width, int Height, bool IsPrimary);

/// <summary>Lists windows (as in Alt+Tab) and monitors. Windows only; empty elsewhere.</summary>
public static class WindowEnumerator
{
    private const int GwOwner = 4;
    private const int GwlExStyle = -20;
    private const long WsExToolWindow = 0x80;
    private const int DwmwaCloaked = 14;
    private const uint MonitorInfoFPrimary = 1;

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    private delegate bool MonitorEnumProc(IntPtr monitor, IntPtr hdc, ref Rect rect, IntPtr data);

    public static IReadOnlyList<CapturableWindow> ListWindows()
    {
        var result = new List<CapturableWindow>();
        if (!OperatingSystem.IsWindows())
        {
            return result;
        }

        var ownProcess = Environment.ProcessId;
        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd) || GetWindow(hwnd, GwOwner) != IntPtr.Zero
                || (GetWindowLongPtr(hwnd, GwlExStyle).ToInt64() & WsExToolWindow) != 0
                || IsCloaked(hwnd))
            {
                return true;
            }

            var length = GetWindowTextLength(hwnd);
            if (length == 0)
            {
                return true;
            }

            var text = new StringBuilder(length + 1);
            GetWindowText(hwnd, text, text.Capacity);
            GetWindowThreadProcessId(hwnd, out var pid);
            if (pid == ownProcess)
            {
                return true;
            }

            string processName;
            try
            {
                using var process = Process.GetProcessById((int)pid);
                processName = process.ProcessName;
            }
            catch (ArgumentException)
            {
                processName = string.Empty;
            }

            result.Add(new CapturableWindow(hwnd.ToInt64(), text.ToString(), processName));
            return true;
        }, IntPtr.Zero);
        return result;
    }

    public static IReadOnlyList<MonitorInfo> ListMonitors()
    {
        var result = new List<MonitorInfo>();
        if (!OperatingSystem.IsWindows())
        {
            return result;
        }

        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr monitor, IntPtr _, ref Rect rect, IntPtr _) =>
        {
            var info = new MonitorInfoEx { Size = Marshal.SizeOf<MonitorInfoEx>() };
            var primary = GetMonitorInfo(monitor, ref info) && (info.Flags & MonitorInfoFPrimary) != 0;
            result.Add(new MonitorInfo(result.Count, rect.Right - rect.Left, rect.Bottom - rect.Top, primary));
            return true;
        }, IntPtr.Zero);
        return result;
    }

    private static bool IsCloaked(IntPtr hwnd) =>
        DwmGetWindowAttribute(hwnd, DwmwaCloaked, out var cloaked, sizeof(int)) == 0 && cloaked != 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfoEx
    {
        public int Size;
        public Rect Monitor;
        public Rect Work;
        public uint Flags;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string Device;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hwnd, int cmd);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "GetWindowTextLengthW")]
    private static extern int GetWindowTextLength(IntPtr hwnd);

    [DllImport("user32.dll", EntryPoint = "GetWindowTextW", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int maxCount);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc callback, IntPtr data);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfoEx info);
}
