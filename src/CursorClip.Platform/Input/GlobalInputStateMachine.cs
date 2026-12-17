using CursorClip.Core.Models;
using M = CursorClip.Core.Models.HotkeyModifiers;

namespace CursorClip.Platform.Input;

public readonly record struct KeyEventDecision(bool TriggerHotkey = false, int HoldCycleDelta = 0,
    bool TriggerHoldRelease = false, bool TriggerHoldCancel = false, bool TriggerDoubleCopy = false, bool SuppressKey = false);

public sealed class GlobalInputStateMachine
{
    public const int HoldCommitThresholdMs = 500;
    private AppSettings settings;
    private long? lastCopy;
    private long holdStartedAtMs;
    private bool holdCycled;
    public bool IsHoldSessionActive { get; private set; }

    public GlobalInputStateMachine(AppSettings? settings = null) => this.settings = settings ?? new();

    public void UpdateSettings(AppSettings settings)
    {
        this.settings = settings;
        lastCopy = null;
        CancelHoldSession();
    }

    public void CancelHoldSession()
    {
        IsHoldSessionActive = false;
        holdCycled = false;
    }

    public KeyEventDecision ProcessKeyEvent(int vkCode, bool isKeyDown, bool isCtrlDown,
        bool isAltDown, bool isShiftDown, bool isWinDown, long timestampMs)
    {
        var binding = settings.OpenPanelHotkey;
        var required = binding.Modifiers;
        var modifier = vkCode switch
        {
            0x10 or 0xA0 or 0xA1 => M.Shift,
            0x11 or 0xA2 or 0xA3 => M.Control,
            0x12 or 0xA4 or 0xA5 => M.Alt,
            0x5B or 0x5C => M.Win,
            _ => M.None
        };
        if (!isKeyDown)
        {
            if (!IsHoldSessionActive || (modifier & required) == 0) return default;
            var shouldCommit = holdCycled || (timestampMs - holdStartedAtMs >= HoldCommitThresholdMs);
            CancelHoldSession();
            return shouldCommit ? new(TriggerHoldRelease: true) : new(TriggerHoldCancel: true);
        }

        var held = (isCtrlDown ? M.Control : 0) | (isAltDown ? M.Alt : 0)
            | (isShiftDown ? M.Shift : 0) | (isWinDown ? M.Win : 0);
        if (vkCode == 0x43 && held == M.Control)
        {
            if (!settings.EnableDoubleCopyInstantEdit) return default;
            var twice = lastCopy is long prev && timestampMs >= prev &&
                timestampMs - prev <= settings.DoubleCopyWindowMs;
            lastCopy = twice ? null : timestampMs;
            return new(TriggerDoubleCopy: twice);
        }

        if (modifier == M.None) lastCopy = null;
        if (vkCode != binding.VirtualKeyCode) return default;
        if (IsHoldSessionActive && (held == required || held == (required | M.Shift)))
        {
            holdCycled = true;
            return new(HoldCycleDelta: isShiftDown ? -1 : 1, SuppressKey: true);
        }
        if (held != required) return default;
        IsHoldSessionActive = settings.EnableHoldToPaste && required != M.None;
        holdStartedAtMs = timestampMs;
        holdCycled = false;
        return new(TriggerHotkey: true, SuppressKey: true);
    }
}
