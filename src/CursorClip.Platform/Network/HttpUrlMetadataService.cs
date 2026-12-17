using CursorClip.Core.Contracts;
using CursorClip.Core.Models;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace CursorClip.Platform.Network;

public sealed class HttpUrlMetadataService : IUrlMetadataService
{
    private static readonly HttpClient Client = new(new SocketsHttpHandler
    {
        UseProxy = false,
        UseCookies = false,
        AllowAutoRedirect = false,
        AutomaticDecompression = DecompressionMethods.All,
        ConnectCallback = ConnectPublicAsync
    }) { Timeout = TimeSpan.FromSeconds(4) };

    private static bool Allowed(Uri uri) =>
        uri.Scheme is "http" or "https" && !uri.IsLoopback &&
        !uri.IdnHost.TrimEnd('.').Equals("localhost", StringComparison.OrdinalIgnoreCase) &&
        (!IPAddress.TryParse(uri.IdnHost, out var ip) || IsPublic(ip));

    private static bool IsPublic(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        var b = ip.GetAddressBytes();
        if (b.Length == 16) return (b[0] & 0xe0) == 0x20;
        return b[0] is not (0 or 10 or 127 or >= 224)
            && !(b[0] == 169 && b[1] == 254)
            && !(b[0] == 100 && b[1] is >= 64 and <= 127)
            && !(b[0] == 192 && b[1] == 168)
            && !(b[0] == 172 && b[1] is >= 16 and <= 31);
    }

    // Connect directly to the checked addresses to avoid a second DNS lookup.
    private static async ValueTask<Stream> ConnectPublicAsync(SocketsHttpConnectionContext context, CancellationToken ct)
    {
        var endpoint = context.DnsEndPoint;
        var addresses = await Dns.GetHostAddressesAsync(endpoint.Host, ct);
        if (addresses.Length == 0 || !addresses.All(IsPublic)) throw new HttpRequestException("Blocked address.");
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp);
        try
        {
            await socket.ConnectAsync(addresses, endpoint.Port, ct);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    public async Task<UrlMetadataResult?> FetchAsync(string url, CancellationToken ct = default)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || !Allowed(uri)) return null;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(4));
        UrlMetadataResult? result = null;
        try
        {
            var html = await Download(uri, 256 * 1024, true, deadline.Token);
            if (html == null) return null;
            result = Parse(url, Encoding.UTF8.GetString(html), out var href);
            if (Uri.TryCreate(uri, href ?? "/favicon.ico", out var icon) && Allowed(icon))
            {
                var bytes = await Download(icon, 128 * 1024, false, deadline.Token);
                if (bytes is { Length: > 0 })
                {
                    string extension = Path.GetExtension(icon.AbsolutePath).ToLowerInvariant();
                    result = result with { FaviconBytes = bytes, FaviconExtension = extension switch
                    {
                        ".png" or ".jpg" or ".jpeg" or ".gif" or ".webp" => extension,
                        _ => ".ico"
                    }};
                }
            }
        }
        catch (Exception e) when (e is HttpRequestException or IOException or RegexMatchTimeoutException
            || e is OperationCanceledException && !ct.IsCancellationRequested) { }
        return result;
    }

    private static async Task<byte[]?> Download(Uri uri, int limit, bool html, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/131.0.0.0 Safari/537.36");
        using var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode) return null;
        if (!html && response.Content.Headers.ContentLength > limit) return null;
        using var stream = await response.Content.ReadAsStreamAsync(ct);
        var buffer = new byte[html ? limit : limit + 1];
        int count = await stream.ReadAtLeastAsync(buffer, buffer.Length, false, ct);
        return count > limit ? null : buffer[..count];
    }

    public static UrlMetadataResult ParseHtml(string url, string html) => Parse(url, html, out _);

    private static UrlMetadataResult Parse(string url, string html, out string? icon)
    {
        const RegexOptions options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline;
        var timeout = TimeSpan.FromMilliseconds(200);
        string? title = null, description = null, fallback = null;
        icon = null;
        foreach (Match tag in Regex.Matches(html, """<(meta|link)\b((?:[^>"']|"[^"]*"|'[^']*')*)>""", options, timeout))
        {
            var attrs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (Match attr in Regex.Matches(tag.Groups[2].Value,
                """([\w:-]+)\s*=\s*(?:"([^"]*)"|'([^']*)'|([^\s>]+))""", options, timeout))
            {
                string value = WebUtility.HtmlDecode(attr.Groups[2].Value + attr.Groups[3].Value + attr.Groups[4].Value).Trim();
                if (value.Length > 0) attrs[attr.Groups[1].Value] = value;
            }
            if (tag.Groups[1].Value.Equals("link", StringComparison.OrdinalIgnoreCase))
            {
                if (attrs.GetValueOrDefault("rel")?.Split(' ').Contains("icon", StringComparer.OrdinalIgnoreCase) == true)
                    icon ??= attrs.GetValueOrDefault("href");
                continue;
            }
            var content = attrs.GetValueOrDefault("content");
            switch ((attrs.GetValueOrDefault("property") ?? attrs.GetValueOrDefault("name"))?.ToLowerInvariant())
            {
                case "og:title": title ??= content; break;
                case "og:description": description ??= content; break;
                case "description": fallback ??= content; break;
            }
        }
        if (title == null && Regex.Match(html, @"<title\b[^>]*>(.*?)</title\s*>", options, timeout) is { Success: true } match)
            title = WebUtility.HtmlDecode(match.Groups[1].Value).Trim();
        return new(url, title, description ?? fallback, null, null);
    }
}
