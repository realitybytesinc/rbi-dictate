using System.Runtime.InteropServices;
using System.Windows.Threading;
using RbiDictate.App.Native;
using RbiDictate.Core.Settings;
using static RbiDictate.App.Native.NativeMethods;

namespace RbiDictate.App.Input;

/// <summary>
/// System-wide low-level keyboard hook that reports when the push-to-talk chord goes down and up,
/// and when Escape is pressed. Must be created on a thread with a message loop (the WPF UI thread).
/// Callbacks must return quickly: Windows silently removes hooks that take longer than ~1 s.
/// </summary>
internal sealed class KeyboardHook : IDisposable
{
    private const int VK_ESCAPE = 0x1B;
    // Unassigned virtual key. Tapping it while Win is held stops the Start menu opening when Win is released.
    private const ushort VK_MASK = 0xE8;

    private readonly LowLevelKeyboardProc _proc; // keep a reference so the GC doesn't collect the delegate
    private readonly HashSet<int> _down = [];
    private readonly Dispatcher _dispatcher;
    private IntPtr _hook;
    private HotkeyChord _chord;
    private bool _active;
    private bool _interrupted;

    public event Action? ChordPressed;
    public event Action? ChordReleased;
    public event Action? EscapePressed;
    /// <summary>Another key was pressed while the chord was held (e.g. Ctrl+Win+D), so it's a shortcut, not dictation.</summary>
    public event Action? ChordInterrupted;

    public KeyboardHook(HotkeyChord chord)
    {
        _chord = chord;
        _dispatcher = Dispatcher.CurrentDispatcher;
        _proc = HookCallback;
        _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(null), 0);
        if (_hook == IntPtr.Zero)
        {
            throw new InvalidOperationException($"Could not install keyboard hook (error {Marshal.GetLastWin32Error()}).");
        }
    }

    public void SetChord(HotkeyChord chord)
    {
        _chord = chord;
        _active = false;
        _interrupted = false;
        _down.Clear();
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode < 0)
        {
            return CallNextHookEx(_hook, nCode, wParam, lParam);
        }

        var info = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
        // Ignore our own injected keystrokes (paste, Start-menu mask).
        if ((info.flags & LLKHF_INJECTED) != 0)
        {
            return CallNextHookEx(_hook, nCode, wParam, lParam);
        }

        var vk = (int)info.vkCode;
        var msg = (int)wParam;
        var isDown = msg is WM_KEYDOWN or WM_SYSKEYDOWN;
        var isUp = msg is WM_KEYUP or WM_SYSKEYUP;
        var swallow = false;

        if (isDown)
        {
            if (vk == VK_ESCAPE)
            {
                Raise(EscapePressed);
            }

            if (_active && !_interrupted && !_chord.Contains(vk))
            {
                _interrupted = true;
                Raise(ChordInterrupted);
            }

            if (_chord.Contains(vk))
            {
                // A key-up can be missed (e.g. Win+L locks the PC mid-press); drop keys Windows says aren't down.
                _down.RemoveWhere(k => k != vk && (GetAsyncKeyState(k) & 0x8000) == 0);
                _down.Add(vk);
                if (!_active && _chord.IsSatisfiedBy(_down))
                {
                    _active = true;
                    _interrupted = false;
                    if (_chord.UsesWinKey)
                    {
                        TapMaskKey();
                    }
                    Raise(ChordPressed);
                }
            }

            // Don't let the chord's normal key (e.g. Space in Ctrl+Alt+Space) type into the app.
            swallow = _active && _chord.IsTriggerKey(vk);
        }
        else if (isUp && _chord.Contains(vk))
        {
            _down.Remove(vk);
            swallow = _active && _chord.IsTriggerKey(vk);
            if (_active && !_chord.IsSatisfiedBy(_down))
            {
                _active = false;
                if (!_interrupted)
                {
                    Raise(ChordReleased);
                }
                _interrupted = false;
            }
        }

        return swallow ? (IntPtr)1 : CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    // Handlers run after the hook returns: Windows drops hooks that take too long, and opening the mic can.
    private void Raise(Action? handler)
    {
        if (handler is not null)
        {
            _dispatcher.BeginInvoke(handler);
        }
    }

    private static void TapMaskKey()
    {
        var inputs = new INPUT[]
        {
            new() { type = INPUT_KEYBOARD, U = new InputUnion { ki = new KEYBDINPUT { wVk = VK_MASK } } },
            new() { type = INPUT_KEYBOARD, U = new InputUnion { ki = new KEYBDINPUT { wVk = VK_MASK, dwFlags = KEYEVENTF_KEYUP } } },
        };
        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
    }

    public void Dispose()
    {
        if (_hook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_hook);
            _hook = IntPtr.Zero;
        }
    }
}
