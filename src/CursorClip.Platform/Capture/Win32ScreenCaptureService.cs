using CursorClip.Core.Contracts;
using CursorClip.Core.Models;
using System.Drawing.Imaging;

namespace CursorClip.Platform.Capture;

public sealed class Win32ScreenCaptureService : IScreenCaptureService
{
    public PixelRect GetVirtualScreenBounds()
    {
        var vs = SystemInformation.VirtualScreen;
        return new(vs.X, vs.Y, vs.Width, vs.Height);
    }

    public ScreenBitmapCapture CaptureVirtualScreen()
    {
        var bounds = GetVirtualScreenBounds();
        return CaptureRegion(bounds.X, bounds.Y, bounds.Width, bounds.Height);
    }

    public ScreenBitmapCapture CaptureRegion(int screenX, int screenY, int width, int height)
    {
        using var image = new Bitmap(width, height, PixelFormat.Format24bppRgb);
        Copy(image, screenX, screenY);
        using var png = new MemoryStream();
        image.Save(png, ImageFormat.Png);
        return new(png.ToArray(), width, height, screenX, screenY);
    }

    public ColorValue SamplePixel(int screenX, int screenY)
    {
        using var image = new Bitmap(1, 1);
        Copy(image, screenX, screenY);
        var color = image.GetPixel(0, 0);
        return new(color.R, color.G, color.B, 255);
    }

    private static void Copy(Bitmap image, int x, int y)
    {
        using var graphics = Graphics.FromImage(image);
        graphics.CopyFromScreen(x, y, 0, 0, image.Size);
    }
}
