namespace CursorClip.Core.Models;

public enum OcrEngineKind
{
    WindowsOcr = 0,
    RapidOcrOnnx = 1
}

public enum GlassAnimationIntensity
{
    Low = 0,
    Medium = 1,
    High = 2
}

[Flags]
public enum HotkeyModifiers
{
    None = 0,
    Alt = 1,
    Control = 2,
    Shift = 4,
    Win = 8
}

public sealed record HotkeyBinding
{
    public HotkeyModifiers Modifiers { get; init; } = HotkeyModifiers.Alt;
    public int VirtualKeyCode { get; init; } = 0x56; // 'V'
    public string DisplayLabel { get; init; } = "Alt+V";
}

public sealed record AppSettings
{
    public HotkeyBinding OpenPanelHotkey { get; init; } = new();
    public bool EnableHoldToPaste { get; init; } = true;
    public bool EnableDoubleCopyInstantEdit { get; init; } = true;
    public int DoubleCopyWindowMs { get; init; } = 450;

    public PanelPlacementMode PlacementMode { get; init; } = PanelPlacementMode.MouseCursor;
    public MultiPasteMode MultiPasteMode { get; init; } = MultiPasteMode.JoinWithNewLine;
    public string MultiPasteSeparator { get; init; } = "\r\n";

    public RetentionPolicy Retention { get; init; } = new();

    public bool EnableBackgroundOcr { get; init; } = true;
    public OcrEngineKind OcrEngine { get; init; } = OcrEngineKind.WindowsOcr;
    public GlassAnimationIntensity GlassAnimationIntensity { get; init; } = GlassAnimationIntensity.High;
    public bool EnableUrlMetadataFetch { get; init; } = true;
    public bool LaunchAtWindowsStartup { get; init; } = false;

    public IReadOnlyList<string> ExcludedProcessNames { get; init; } = DefaultExcludedProcesses;
    public IReadOnlyList<string> WatchedFolders { get; init; } = Array.Empty<string>();
    public string? SnippetSyncFolderPath { get; init; }

    public static IReadOnlyList<string> DefaultExcludedProcesses { get; } = new[]
    {
        "1password",
        "bitwarden",
        "keepass",
        "keepassxc",
        "protonpass",
        "dashlane",
        "lastpass",
        "enpass",
        "roboform",
        "nordpass",
        "keeperpasswordmanager"
    };
}
