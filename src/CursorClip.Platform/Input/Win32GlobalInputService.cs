using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using CursorClip.Core.Contracts;
using CursorClip.Core.Models;
using static CursorClip.Platform.Win32.NativeMethods;

namespace CursorClip.Platform.Input;

public sealed class Win32GlobalInputService : IGlobalInputService
{
    private readonly GlobalInputStateMachine state = new();
    private readonly Queue<KeyEventDecision> pending = new();
    private readonly HookProc callback;
    private nint hook;
    private bool draining;

    public Win32GlobalInputService() => callback = OnKeyboard;
    public event EventHandler? HotkeyPressed;
    public event EventHandler<HoldCycleEventArgs>? HoldCycleStepped;
    public event EventHandler? HoldModifierReleased;
    public event EventHandler? HoldSessionCancelled;
    public event EventHandler? DoubleCopyDetected;
    public bool IsHoldSessionActive { get { lock (pending) return state.IsHoldSessionActive; } }

    // Install on a thread with a Windows message pump.
    public void Start(AppSettings settings)
    {
        lock (pending)
        {
            UpdateSettings(settings);
            if (hook != 0) return;
            hook = SetWindowsHookEx(WH_KEYBOARD_LL, callback, GetModuleHandle(null), 0);
            if (hook == 0) throw new Win32Exception();
        }
    }

    public void UpdateSettings(AppSettings settings)
    {
        lock (pending)
        {
            pending.Clear();
            state.UpdateSettings(settings);
        }
    }

    public void CancelHoldSession()
    {
        lock (pending) state.CancelHoldSession();
    }

    public void Stop()
    {
        lock (pending)
        {
            if (hook != 0 && !UnhookWindowsHookEx(hook)) throw new Win32Exception();
            hook = 0;
            pending.Clear();
            state.CancelHoldSession();
        }
    }

    public void Dispose() => Stop();

    private nint OnKeyboard(int code, nint message, nint data)
    {
        static bool Down(int key) => GetAsyncKeyState(key) < 0;
        // Skip injected input, including our own paste shortcut.
        if (code == 0 && (Marshal.ReadInt32(data, 8) & 0x10) == 0)
        {
            lock (pending)
            {
                if (hook != 0)
                {
                    var decision = state.ProcessKeyEvent(Marshal.ReadInt32(data),
                        message is 0x100 or 0x104, Down(0x11), Down(0x12), Down(0x10),
                        Down(0x5B) || Down(0x5C), Environment.TickCount64);
                    if (decision != default)
                    {
                        pending.Enqueue(decision);
                        if (!draining) draining = ThreadPool.QueueUserWorkItem(Drain);
                    }
                    if (decision.SuppressKey) return 1;
                }
            }
        }
        return CallNextHookEx(0, code, message, data);
    }

    private void Drain(object? unused)
    {
        while (true)
        {
            KeyEventDecision decision;
            lock (pending)
            {
                if (!pending.TryDequeue(out decision))
                {
                    draining = false;
                    return;
                }
            }
            try
            {
                if (decision.TriggerHotkey) HotkeyPressed?.Invoke(this, EventArgs.Empty);
                if (decision.HoldCycleDelta != 0) HoldCycleStepped?.Invoke(this, new(decision.HoldCycleDelta));
                if (decision.TriggerHoldRelease) HoldModifierReleased?.Invoke(this, EventArgs.Empty);
                if (decision.TriggerHoldCancel) HoldSessionCancelled?.Invoke(this, EventArgs.Empty);
                if (decision.TriggerDoubleCopy) DoubleCopyDetected?.Invoke(this, EventArgs.Empty);
            }
            catch (Exception ex) { Trace.TraceError("Input handler failed: {0}", ex.GetType().Name); }
        }
    }
}
