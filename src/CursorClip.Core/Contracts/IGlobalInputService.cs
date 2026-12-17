using CursorClip.Core.Models;

namespace CursorClip.Core.Contracts;

public sealed record HoldCycleEventArgs(int Delta);

public interface IGlobalInputService : IDisposable
{
    event EventHandler? HotkeyPressed;
    event EventHandler<HoldCycleEventArgs>? HoldCycleStepped;
    event EventHandler? HoldModifierReleased;
    event EventHandler? HoldSessionCancelled;
    event EventHandler? DoubleCopyDetected;

    bool IsHoldSessionActive { get; }

    void Start(AppSettings settings);
    void UpdateSettings(AppSettings settings);
    void CancelHoldSession();
    void Stop();
}
