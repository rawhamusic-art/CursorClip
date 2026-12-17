namespace CursorClip.Core.Models;

public enum ColorFormatKind
{
    Hex = 0,
    Rgb = 1,
    Hsl = 2,
    Oklch = 3
}

public readonly record struct ColorValue(byte R, byte G, byte B, byte A = 255);
