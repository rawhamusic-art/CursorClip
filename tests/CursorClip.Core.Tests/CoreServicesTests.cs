using System.Globalization;
using CursorClip.Core.Models;
using CursorClip.Core.Services;
using Xunit;

namespace CursorClip.Core.Tests;

public class CoreServicesTests
{
    private readonly ColorConverterService colors = new();
    private readonly ContentClassifier classifier = new();
    private readonly TemplateEngine templates = new();
    private readonly ExclusionMatcher exclusions = new();

    [Theory]
    [InlineData("#aBc", "#AABBCC")]
    [InlineData("#0123", "#00112233")]
    [InlineData("#abcdefFF", "#ABCDEF")]
    [InlineData("#abcdef00", "#ABCDEF00")]
    [InlineData(" RGB(255, 128, 0) ", "#FF8000")]
    [InlineData("rgba(0, 0, 255, .5)", "#0000FF80")]
    [InlineData("rgb(100% 0% 50%/20%)", "#FF008033")]
    [InlineData("hsl(-120, 100%, 50%)", "#0000FF")]
    [InlineData("hsla(480deg,100%,50%,0)", "#00FF0000")]
    [InlineData("hsl(0,0%,50%)", "#808080")]
    [InlineData("oklch(62.79554% .257683 29.2339)", "#FF0000")]
    [InlineData("oklch(.6279554 .257683 29.2339 / .5)", "#FF000080")]
    [InlineData("oklch(0 0 0)", "#000000")]
    [InlineData("oklch(100% 0 0)", "#FFFFFF")]
    [InlineData("oklch(.5 1 30)", "#FF0000")]
    public void ParsesCss(string input, string expected)
    {
        Assert.True(colors.TryParse(input, out var color));
        Assert.Equal(expected, colors.Format(color, ColorFormatKind.Hex));
    }

    [Theory]
    [InlineData("")]
    [InlineData("#12")]
    [InlineData("#12345")]
    [InlineData("#abcdgg")]
    [InlineData("123456")]
    [InlineData("rgb(-1,0,0)")]
    [InlineData("rgb(256 0 0)")]
    [InlineData("rgb(0,0 0)")]
    [InlineData("rgb(0 0 0 /)")]
    [InlineData("rgba(1,2,3,1.1)")]
    [InlineData("rgb(1 2 3 / -10%)")]
    [InlineData("rgb(1 2 3) trailing")]
    [InlineData("hsl(0,0,0)")]
    [InlineData("hsl(0,101%,20%)")]
    [InlineData("oklch(50 0 0)")]
    [InlineData("oklch(101% 0 0)")]
    [InlineData("oklch(.2 -1 0)")]
    [InlineData("oklch(.2 NaN 0)")]
    [InlineData("oklch(.2 .1 1e999)")]
    [InlineData("oklch(.2, .1, 30)")]
    public void RejectsMalformedColors(string input) => Assert.False(colors.TryParse(input, out _));

    [Fact]
    public void PrimaryColorCoordinates()
    {
        Assert.Equal((120d, 1d, .5), colors.ToHsl(new(0, 255, 0)));
        Assert.Equal(new ColorValue(0, 0, 255, 17), colors.FromHsl(-120, 1, .5, 17));
        var (l, c, h) = colors.ToOklch(new(0, 0, 255));
        Assert.Equal(.452014, l, 6);
        Assert.Equal(.313214, c, 6);
        Assert.Equal(264.052, h, 3);
        Assert.Equal((1d, 0d, 0d), colors.ToOklch(new(255, 255, 255)));
        Assert.Equal("hsl(0, 100%, 50%)", colors.Format(new(255, 0, 0), ColorFormatKind.Hsl));
        Assert.Equal("rgb(1, 2, 3)", colors.Format(new(1, 2, 3), ColorFormatKind.Rgb));
    }

    [Theory]
    [InlineData(ColorFormatKind.Hex)]
    [InlineData(ColorFormatKind.Rgb)]
    [InlineData(ColorFormatKind.Hsl)]
    [InlineData(ColorFormatKind.Oklch)]
    public void RoundTripsUnderCommaDecimalCulture(ColorFormatKind format)
    {
        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            var random = new Random(478);
            for (int i = 0; i < 256; i++)
            {
                var sample = new ColorValue((byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256), (byte)i);
                foreach (var color in new[] { sample, new ColorValue((byte)i, (byte)i, (byte)i) })
                {
                    var formatted = colors.Format(color, format);
                    Assert.True(colors.TryParse(formatted, out var result), formatted);
                    Assert.Equal(color, result);
                }
            }
        }
        finally { CultureInfo.CurrentCulture = original; }
    }

    [Theory]
    [InlineData(" https://EXAMPLE.org/path?q=1 ", "https://example.org/path?q=1")]
    [InlineData("http://example.org", "http://example.org/")]
    public void NormalizesHttpUrls(string text, string expected)
    {
        Assert.Equal(ClipboardContentType.Url, classifier.ClassifyText(text, out var hex, out var url));
        Assert.Null(hex);
        Assert.Equal(expected, url);
    }

    [Theory]
    [InlineData("ftp://example.org")]
    [InlineData("https://")]
    [InlineData("https://example.org/a b")]
    [InlineData("https://example.org/\nline")]
    [InlineData("color: #fff")]
    [InlineData("日本語")]
    public void KeepsOrdinaryText(string text)
    {
        Assert.Equal(ClipboardContentType.Text, classifier.ClassifyText(text, out var hex, out var url));
        Assert.Null(hex);
        Assert.Null(url);
    }

    [Fact]
    public void HashAndPreview()
    {
        const string expected = "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad";
        Assert.Equal(expected, classifier.ComputeSha256Hex("abc"));
        Assert.Equal(expected, classifier.ComputeSha256Hex("abc"u8.ToArray()));
        Assert.Equal("あ い う", classifier.BuildPreviewText(" あ\r\n\t い\tう "));
        Assert.Equal("ab...", classifier.BuildPreviewText("abcdef", 5));
        Assert.Equal("a...", classifier.BuildPreviewText("a😀xyz", 5));
        Assert.Equal("..", classifier.BuildPreviewText("abc", 2));
        Assert.Equal("", classifier.BuildPreviewText("abc", 0));
        Assert.Equal(160, classifier.BuildPreviewText(new string('x', 161)).Length);
    }

    [Fact]
    public void TextItemRetainsRawCaptureAndMetadata()
    {
        var payload = new CapturedClipboardPayload
        {
            TextContent = " #f00a ", SourceApp = "editor", SourceWindowTitle = "title",
            CapturedAtUtc = DateTimeOffset.UnixEpoch
        };
        var item = classifier.CreateItemFromPayload(payload);
        Assert.Equal(ClipboardContentType.Color, item.ContentType);
        Assert.Equal("#FF0000AA", item.ColorHex);
        Assert.Null(item.Url);
        Assert.Equal(payload.TextContent, item.TextContent);
        Assert.Equal("#f00a", item.PreviewText);
        Assert.Equal(7, item.CharCount);
        Assert.Equal(classifier.ComputeSha256Hex(payload.TextContent), item.ContentHash);
        Assert.Equal("editor", item.SourceApp);
        Assert.Equal("title", item.SourceWindowTitle);
        Assert.Equal(payload.CapturedAtUtc, item.CreatedAtUtc);
        Assert.Equal(payload.CapturedAtUtc, item.LastUsedAtUtc);
        Assert.Equal("https://example.org/", classifier.CreateItemFromPayload(payload with
            { TextContent = "https://example.org" }).Url);
    }

    [Fact]
    public void ImageUsesBytesAndSavedPaths()
    {
        var payload = new CapturedClipboardPayload
        {
            ContentType = ClipboardContentType.Image, ImagePngBytes = [1, 2, 3], ImageWidth = 30, ImageHeight = 20
        };
        var item = classifier.CreateItemFromPayload(payload, "image.png", "small.png", "PNG");
        Assert.Equal(ClipboardContentType.Image, item.ContentType);
        Assert.Equal(classifier.ComputeSha256Hex(payload.ImagePngBytes), item.ContentHash);
        Assert.Equal("image.png", item.ImagePath);
        Assert.Equal("small.png", item.ThumbnailPath);
        Assert.Equal(30, item.ImageWidth);
        Assert.Equal(20, item.ImageHeight);
        Assert.Equal("PNG", item.ImageFormat);
    }

    [Fact]
    public void FileListIsCopiedAndHashedInOrder()
    {
        string[] paths = ["a", "b"];
        var item = classifier.CreateItemFromPayload(new() { ContentType = ClipboardContentType.Files, FilePaths = paths });
        paths[0] = "other";
        Assert.Equal(ClipboardContentType.Files, item.ContentType);
        Assert.Equal(new[] { "a", "b" }, item.FilePaths);
        Assert.Equal(classifier.ComputeSha256Hex("a\nb"), item.ContentHash);
        Assert.Equal("a b", item.PreviewText);
    }

    [Fact]
    public void PlaceholdersPreserveFirstOccurrence()
    {
        const string template = "{{ 名前:田中}}{{Name:A:B}}{{name:C}}{{DATE}}{{date}}";
        Assert.Equal(new TemplatePlaceholder[] { new("名前", "田中", false), new("Name", "A:B", false),
            new("DATE", null, true) }, templates.ExtractPlaceholders(template));
        Assert.True(templates.HasUserPlaceholders(template));
        Assert.Equal("田中A:BC", templates.Render("{{名前:田中}}{{Name:A:B}}{{name:C}}"));
        Assert.Equal("鈴木xx", templates.Render("{{名前}}{{Name:A}}{{name}}{{missing}}",
            new Dictionary<string, string> { ["名前"] = "鈴木", ["NAME"] = "x" }));
    }

    [Fact]
    public void BuiltInsUseGivenOffsetAndDoNotRecursivelyExpand()
    {
        const string template = "{{DATE}} {{iso_date}} {{time}} {{datetime}} {{clipboard}}";
        Assert.False(templates.HasUserPlaceholders(template));
        var time = new DateTimeOffset(2024, 2, 29, 1, 5, 0, TimeSpan.FromHours(9));
        Assert.Equal("2024/02/29 2024-02-29 01:05 2024/02/29 01:05 {{time}}",
            templates.Render(template, new Dictionary<string, string> { ["date"] = "ignored" }, time, "{{time}}"));
        Assert.Equal("", templates.Render("{{clipboard:ignored}}"));
        Assert.Equal("{{}} {{ }} {{open", templates.Render("{{}} {{ }} {{open"));
    }

    [Theory]
    [InlineData(@" C:\Program Files\Vault.EXE ", "vault")]
    [InlineData("/opt/My.App.exe", "my.app")]
    [InlineData("test.exe.bak", "test.exe.bak")]
    [InlineData(null, "")]
    public void ProcessNormalization(string? name, string expected) =>
        Assert.Equal(expected, exclusions.NormalizeProcessName(name));

    [Fact]
    public void ExactExclusions()
    {
        Assert.True(exclusions.IsProcessExcluded("Vault", [@"C:\Vault.exe"]));
        Assert.False(exclusions.IsProcessExcluded("Vault2.exe", ["vault"]));
        Assert.False(exclusions.IsProcessExcluded(null, [""]));
        Assert.True(exclusions.IsSensitiveClipboardFormat("ExcludeClipboardContentFromMonitorProcessing"));
        Assert.True(exclusions.IsSensitiveClipboardFormat("canincludeinclipboardhistory"));
        Assert.True(exclusions.IsSensitiveClipboardFormat(" Clipboard Viewer Ignore "));
        Assert.False(exclusions.IsSensitiveClipboardFormat("Clipboard Viewer"));
        Assert.False(exclusions.IsSensitiveClipboardFormat(null));
    }
}
