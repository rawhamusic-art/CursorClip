namespace CursorClip.Core.Models;

public enum ClipboardContentType
{
    Text = 0,
    Image = 1,
    Url = 2,
    Color = 3,
    Files = 4
}

public enum PanelPlacementMode
{
    MouseCursor = 0,
    ActiveCaretWithCursorFallback = 1
}

public enum MultiPasteMode
{
    JoinWithNewLine = 0,
    SequentialPaste = 1
}
