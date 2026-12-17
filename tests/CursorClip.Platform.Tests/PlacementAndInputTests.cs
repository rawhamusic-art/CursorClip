using CursorClip.Core.Models;
using CursorClip.Platform.Input;
using CursorClip.Platform.Placement;
using Xunit;

namespace CursorClip.Platform.Tests;

public sealed class PlacementAndInputTests
{
    private readonly Win32WindowPlacementService placement = new();

    [Theory]
    [InlineData(960, 540, 0, 1, 936, 480)]
    [InlineData(1919, 1079, 0, 1, 1512, 772)]
    [InlineData(0, 0, 0, 1, 8, 8)]
    [InlineData(-960, 540, -1920, 1, -984, 480)]
    [InlineData(-1920, 0, -1920, 1, -1912, 8)]
    [InlineData(960, 540, 0, 1.5, 616, 300)]
    [InlineData(960, 540, 0, 2, 456, 210)]
    [InlineData(1919, 1079, 0, 2, 552, 232)]
    [InlineData(-1, 1079, -1920, 1.5, -408, 412)]
    public void AlignsFirstRowAndClampsInDips(double x, double y, double origin,
        double scale, double left, double top)
    {
        var actual = placement.ClampToMonitor(x, y, 400, 300, 60,
            new(origin, 0, 1920, 1080, scale, scale));
        Assert.Equal(new PanelPlacementResult(left, top, scale), actual);
    }

    [Fact]
    public void OversizedPanelKeepsTopLeftAccessible()
    {
        Assert.Equal(new PanelPlacementResult(8, 48, 1),
            placement.ClampToMonitor(150, 120, 400, 300, 60, new(0, 40, 300, 200, 1, 1)));
    }

    private readonly GlobalInputStateMachine input = new();
    private KeyEventDecision AltV(bool shift = false) =>
        input.ProcessKeyEvent(0x56, true, false, true, shift, false, 0);

    [Fact]
    public void HotkeyStartsHoldAndCyclesInBothDirections()
    {
        Assert.Equal(new KeyEventDecision(TriggerHotkey: true, SuppressKey: true), AltV());
        Assert.True(input.IsHoldSessionActive);
        Assert.Equal(new KeyEventDecision(HoldCycleDelta: 1, SuppressKey: true), AltV());
        Assert.Equal(new KeyEventDecision(HoldCycleDelta: -1, SuppressKey: true), AltV(true));
        Assert.False(input.ProcessKeyEvent(0xA0, false, false, true, false, false, 10).TriggerHoldRelease);
        Assert.True(input.IsHoldSessionActive);
    }

    [Theory]
    [InlineData(0x12, false)]
    [InlineData(0xA4, false)]
    [InlineData(0xA5, true)]
    public void ReleaseAfterCycleFiresOnceUnlessCancelled(int vk, bool cancel)
    {
        AltV();
        AltV(); // Cycle once while holding Alt
        if (cancel) input.CancelHoldSession();
        KeyEventDecision Release() => input.ProcessKeyEvent(vk, false, false, true, false, false, 10);
        Assert.Equal(!cancel, Release().TriggerHoldRelease);
        Assert.False(input.IsHoldSessionActive);
        Assert.False(Release().TriggerHoldRelease);
    }

    [Fact]
    public void QuickTapLeavesPanelOpenWithoutAutoPaste()
    {
        Assert.True(AltV().TriggerHotkey);
        Assert.True(input.IsHoldSessionActive);
        // Releasing Alt within 400ms (< 500ms threshold) without cycling keeps the panel open for Space/search
        var release = input.ProcessKeyEvent(0xA4, false, false, true, false, false, 400);
        Assert.False(release.TriggerHoldRelease);
        Assert.True(release.TriggerHoldCancel);
        Assert.False(input.IsHoldSessionActive);
    }

    [Fact]
    public void DeliberateLongHoldCommitsOnRelease()
    {
        Assert.True(AltV().TriggerHotkey);
        Assert.True(input.ProcessKeyEvent(0xA4, false, false, true, false, false, GlobalInputStateMachine.HoldCommitThresholdMs).TriggerHoldRelease);
        Assert.False(input.IsHoldSessionActive);
    }

    [Theory]
    [InlineData(HotkeyModifiers.Control, false)]
    [InlineData(HotkeyModifiers.None, true)]
    public void CustomHotkeyCanOpenWithoutHold(HotkeyModifiers modifiers, bool enabled)
    {
        input.UpdateSettings(new()
        {
            EnableHoldToPaste = enabled,
            OpenPanelHotkey = new() { Modifiers = modifiers, VirtualKeyCode = 0x70 }
        });
        Assert.False(AltV().TriggerHotkey);
        Assert.True(input.ProcessKeyEvent(0x70, true, modifiers == HotkeyModifiers.Control,
            false, false, false, 10).TriggerHotkey);
        Assert.False(input.IsHoldSessionActive);
    }

    [Theory]
    [InlineData(100, true, true)]
    [InlineData(250, true, true)]
    [InlineData(251, true, false)]
    [InlineData(100, false, false)]
    public void DoubleCopyHonorsWindowAndNeverSuppressesCopy(int gap, bool enabled, bool expected)
    {
        input.UpdateSettings(new() { DoubleCopyWindowMs = 250, EnableDoubleCopyInstantEdit = enabled });
        KeyEventDecision Copy(long time) => input.ProcessKeyEvent(0x43, true, true, false, false, false, time);
        Assert.Equal(default(KeyEventDecision), Copy(0));
        Assert.Equal(new KeyEventDecision(TriggerDoubleCopy: expected), Copy(gap));
    }
}
