using System.Runtime.InteropServices;

namespace ABAZoom;

/// <summary>Watches the keyboard and mouse in all apps. Nothing is recorded or stored.</summary>
sealed class Hooks : IDisposable
{
    readonly TriggerLogic logic;
    readonly Native.HookProc keyboard, mouse;
    readonly IntPtr keyboardHook, mouseHook;
    public bool Working => keyboardHook != IntPtr.Zero && mouseHook != IntPtr.Zero;

    public Hooks(TriggerLogic logic)
    {
        this.logic = logic;
        keyboard = Keyboard; mouse = Mouse;
        var module = Native.GetModuleHandle(null);
        keyboardHook = Native.SetWindowsHookEx(13, keyboard, module, 0);
        mouseHook = Native.SetWindowsHookEx(14, mouse, module, 0);
    }

    IntPtr Keyboard(int code, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (code >= 0)
            {
                int message = (int)wParam;
                bool down = message is 0x100 or 0x104, up = message is 0x101 or 0x105;
                if ((down || up) && logic.Handle(false, Marshal.PtrToStructure<Native.KeyData>(lParam).Vk, down, false)) return 1;
            }
        }
        catch (Exception e) { CrashLog.Write(e); }   // an error must never escape into Windows
        return Native.CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
    }

    IntPtr Mouse(int code, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            int message = (int)wParam;
            if (code >= 0 && message == 0x20A)
            {
                var wheel = Marshal.PtrToStructure<Native.MouseData>(lParam);
                if (logic.Scroll((short)(wheel.Data >> 16), OverOwnWindow(wheel.Pt))) return 1;
            }
            else if (code >= 0 && message is >= 0x201 and <= 0x20C && message is not (0x203 or 0x206 or 0x209))
            {
                var data = Marshal.PtrToStructure<Native.MouseData>(lParam);
                int button = message switch { 0x201 or 0x202 => 0, 0x204 or 0x205 => 1, 0x207 or 0x208 => 2, _ => (data.Data >> 16) == 1 ? 3 : 4 };
                bool down = message is 0x201 or 0x204 or 0x207 or 0x20B;
                if (logic.Handle(true, button, down, OverOwnWindow(data.Pt))) return 1;
            }
        }
        catch (Exception e) { CrashLog.Write(e); }
        return Native.CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
    }

    static bool OverOwnWindow(Native.Point p)
    {
        var window = Native.WindowFromPoint(p);
        if (window == IntPtr.Zero) return false;
        Native.GetWindowThreadProcessId(window, out var pid);
        return pid == Environment.ProcessId;
    }

    public void Dispose()
    {
        Native.UnhookWindowsHookEx(keyboardHook);
        Native.UnhookWindowsHookEx(mouseHook);
    }
}
