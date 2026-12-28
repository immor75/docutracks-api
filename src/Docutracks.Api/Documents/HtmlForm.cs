using System.Net;
using System.Text.RegularExpressions;

namespace Docutracks.Api.Documents;

/// <summary>
/// Reads the few marks we need from the pages of the classic UI: tags with their attributes, in any
/// order and with either kind of quote. Not a general HTML parser; the pages come from known views.
/// </summary>
internal static partial class HtmlForm
{
    public sealed record Tag(string Name, Dictionary<string, string> Attributes, int Index, int End)
    {
        public string? this[string attribute] => Attributes.GetValueOrDefault(attribute);
        public bool Has(string attribute) => Attributes.ContainsKey(attribute);
        public HashSet<string> Classes { get; } =
            [.. (Attributes.GetValueOrDefault("class") ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)];
    }

    public sealed record SelectItem(string Value, string Label, bool Selected, Tag Tag);

    public static IEnumerable<Tag> Tags(string html, string name)
    {
        foreach (Match m in AnyTag().Matches(html))
        {
            if (!m.Groups[1].Value.Equals(name, StringComparison.OrdinalIgnoreCase)) continue;
            var attributes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (Match a in Attribute().Matches(m.Groups[2].Value))
                attributes.TryAdd(a.Groups[1].Value, WebUtility.HtmlDecode(a.Groups[2].Success ? a.Groups[2].Value : a.Groups[3].Success ? a.Groups[3].Value : a.Groups[4].Value));
            yield return new Tag(name.ToLowerInvariant(), attributes, m.Index, m.Index + m.Length);
        }
    }

    /// <summary>The text up to the closing tag (no nesting of the same tag).</summary>
    public static string Inner(string html, Tag tag)
    {
        var end = html.IndexOf($"</{tag.Name}", tag.End, StringComparison.OrdinalIgnoreCase);
        return end < 0 ? "" : html[tag.End..end];
    }

    public static string Text(string html) => Spaces().Replace(WebUtility.HtmlDecode(AnyTag().Replace(html, " ")), " ").Trim();

    public static IEnumerable<Tag> Inputs(string html, string name) => Tags(html, "input").Where(t => t["name"] == name);

    /// <summary>The value of a text or hidden input, or null when the form has no such field.</summary>
    public static string? Value(string html, string name) => Inputs(html, name).FirstOrDefault() is { } t ? t["value"] ?? "" : null;

    public static bool Checked(string html, string name) => Inputs(html, name).Any(t => t["type"] is "checkbox" && t.Has("checked"));

    /// <summary>Options of a select found by name or id; null when the form has no such field.</summary>
    public static List<SelectItem>? Select(string html, string nameOrId)
    {
        var select = Tags(html, "select").FirstOrDefault(t => t["name"] == nameOrId || t["id"] == nameOrId);
        if (select is null) return null;
        var inner = Inner(html, select);
        return Tags(inner, "option").Select(o =>
        {
            var label = Text(Inner(inner, o));
            return new SelectItem(o["value"] ?? label, label, o.Has("selected"), o);
        }).ToList();
    }

    [GeneratedRegex("""<([a-zA-Z][a-zA-Z0-9]*|/[a-zA-Z][a-zA-Z0-9]*)((?:[^<>"']|"[^"]*"|'[^']*')*)>""")] private static partial Regex AnyTag();
    [GeneratedRegex("""([^\s"'<>/=]+)(?:\s*=\s*(?:"([^"]*)"|'([^']*)'|([^\s"'<>=]+)))?""")] private static partial Regex Attribute();
    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
}
