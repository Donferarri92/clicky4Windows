using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Clicky.Helpers;

namespace Clicky.Services;

internal sealed class GlobalHotkeyService : IDisposable
{
    public event Action? PushToTalkStarted;
    public event Action? PushToTalkStopped;

    private IntPtr _hookId = IntPtr.Zero;
    private Win32Interop.LowLevelKeyboardProc? _hookProc;

    private bool _ctrlHeld;
    private bool _altHeld;
    private bool _pushToTalkActive;

    public void Install()
    {
        if (_hookId != IntPtr.Zero) return;

        // Must keep delegate alive to prevent GC
        _hookProc = HookCallback;

        using var currentProcess = Process.GetCurrentProcess();
        using var currentModule = currentProcess.MainModule!;
        _hookId = Win32Interop.SetWindowsHookEx(
            Win32Interop.WH_KEYBOARD_LL,
            _hookProc,
            Win32Interop.GetModuleHandle(currentModule.ModuleName),
            0);

        if (_hookId == IntPtr.Zero)
        {
            throw new InvalidOperationException(
                $"Failed to install keyboard hook. Error: {Marshal.GetLastWin32Error()}");
        }
    }

    public void Uninstall()
    {
        if (_hookId != IntPtr.Zero)
        {
            Win32Interop.UnhookWindowsHookEx(_hookId);
            _hookId = IntPtr.Zero;
        }
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            var hookStruct = Marshal.PtrToStructure<Win32Interop.KBDLLHOOKSTRUCT>(lParam);
            int message = wParam.ToInt32();

            bool isKeyDown = message == Win32Interop.WM_KEYDOWN || message == Win32Interop.WM_SYSKEYDOWN;
            bool isKeyUp = message == Win32Interop.WM_KEYUP || message == Win32Interop.WM_SYSKEYUP;

            if (isKeyDown || isKeyUp)
            {
                bool isCtrl = hookStruct.vkCode == Win32Interop.VK_LCONTROL
                           || hookStruct.vkCode == Win32Interop.VK_RCONTROL;
                bool isAlt = hookStruct.vkCode == Win32Interop.VK_LMENU
                          || hookStruct.vkCode == Win32Interop.VK_RMENU;

                if (isCtrl) _ctrlHeld = isKeyDown;
                if (isAlt) _altHeld = isKeyDown;

                bool bothHeld = _ctrlHeld && _altHeld;

                if (bothHeld && !_pushToTalkActive)
                {
                    _pushToTalkActive = true;
                    PushToTalkStarted?.Invoke();
                }
                else if (!bothHeld && _pushToTalkActive)
                {
                    _pushToTalkActive = false;
                    PushToTalkStopped?.Invoke();
                }
            }
        }

        return Win32Interop.CallNextHookEx(_hookId, nCode, wParam, lParam);
    }

    public void Dispose()
    {
        Uninstall();
    }
}
