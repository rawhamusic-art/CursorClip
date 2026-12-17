using System.Globalization;
using System.Text.RegularExpressions;
using CursorClip.Core.Models;

namespace CursorClip.Core.Services;

public sealed class TemplateEngine
{
    private static readonly Regex Placeholder = new(
        @"\{\{(?<name>[^{}:\r\n]+)(?::(?<default>[^{}\r\n]*))?\}\}", RegexOptions.NonBacktracking);

    private static TemplatePlaceholder Parse(Match match)
    {
        var name = match.Groups["name"].Value.Trim();
        var fallback = match.Groups["default"];
        var builtIn = name.ToLowerInvariant() is "date" or "time" or "datetime" or "iso_date" or "clipboard";
        return new(name, fallback.Success ? fallback.Value : null, builtIn);
    }

    public IReadOnlyList<TemplatePlaceholder> ExtractPlaceholders(string template) =>
        Placeholder.Matches(template).Select(Parse).Where(p => p.Name.Length > 0)
            .DistinctBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToArray();

    public bool HasUserPlaceholders(string template) => ExtractPlaceholders(template).Any(p => !p.IsBuiltIn);

    public string Render(string template, IReadOnlyDictionary<string, string>? values = null,
        DateTimeOffset? now = null, string? currentClipboardText = null)
    {
        var instant = now ?? DateTimeOffset.Now;
        var inputs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (values != null)
            foreach (var pair in values) inputs[pair.Key] = pair.Value;

        return Placeholder.Replace(template, match =>
        {
            var p = Parse(match);
            return p.Name.ToLowerInvariant() switch
            {
                "" => match.Value,
                "date" => instant.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture),
                "iso_date" => instant.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                "time" => instant.ToString("HH:mm", CultureInfo.InvariantCulture),
                "datetime" => instant.ToString("yyyy/MM/dd HH:mm", CultureInfo.InvariantCulture),
                "clipboard" => currentClipboardText ?? "",
                _ => inputs.GetValueOrDefault(p.Name) ?? p.DefaultValue ?? ""
            };
        });
    }
}
