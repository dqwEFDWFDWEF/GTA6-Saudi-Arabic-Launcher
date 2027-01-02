using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace DaleelHub.Core;

/// <summary>
/// Global F4 hotkey delivered through a hidden native window so it fires while GTA VI has focus.
/// Owns the RegisterHotKey registration and releases it on Dispose.
/// </summary>
public sealed class GlobalHotkey : IDisposable
{
    public const int VkF4 = 0x73;
    private const int WmHotkey = 0x0312;
    private const int HotkeyId = 0x444C; // 'DL'
    private const int WsPopup = unchecked((int)0x80000000);

    private readonly HwndSource _source;
    private bool _disposed;

    public bool IsRegistered { get; }
    public event Action? F4Pressed;

    public GlobalHotkey()
    {
        var p = new HwndSourceParameters("DaleelHubHotkeySink", 1, 1)
        {
            WindowStyle = WsPopup,
            PositionX = -32000,
            PositionY = -32000,
        };
        _source = new HwndSource(p);
        ShowWindow(_source.Handle, 0);
        _source.AddHook(WndProc);
        IsRegistered = RegisterHotKey(_source.Handle, HotkeyId, 0, VkF4);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmHotkey && wParam.ToInt32() == HotkeyId)
        {
            handled = true;
            F4Pressed?.Invoke();
        }
        return IntPtr.Zero;
    }

    /// <summary>Focused HWND captured when the overlay opens, so closing can hand focus back to the game.</summary>
    public static IntPtr CaptureForeground()
    {
        IntPtr hwnd = GetForegroundWindow();
        return IsWindow(hwnd) ? hwnd : IntPtr.Zero;
    }

    public static void RestoreForeground(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !IsWindow(hwnd)) return;
        try
        {
            GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == (uint)Process.GetCurrentProcess().Id) return;
            SetForegroundWindow(hwnd);
        }
        catch { }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        F4Pressed = null;
        if (IsRegistered) UnregisterHotKey(_source.Handle, HotkeyId);
        _source.RemoveHook(WndProc);
        _source.Dispose();
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);
}
