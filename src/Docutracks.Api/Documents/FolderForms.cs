using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Docutracks.Api.Documents;

/// <summary>The folder actions of a document: a new case from it (FoldersModule), or its place in personal folders (PersonalFoldersModule).</summary>
internal static partial class FolderForms
{
    public const string Create = "ProtocolApp_FoldersModule_UiCreateFolder", Personal = "ProtocolApp_PersonalFoldersModule_UiAddDocumentToPersonalFolder";
    public const string Kinds = "folder-document-kinds", Owners = "folder-groups", Assignees = "folder-users", Roles = "folder-contact-roles";

    /// <summary>The name a field has in the page (the module's view may put a prefix before it).</summary>
    private static string Name(string html, string field) =>
        HtmlForm.Tags(html, "input").Concat(HtmlForm.Tags(html, "select")).Select(t => t["name"])
            .FirstOrDefault(n => n is not null && (n == field || n.EndsWith("." + field, StringComparison.Ordinal))) ?? field;

    private static string? Hidden(string html, string id) => HtmlForm.Tags(html, "input").FirstOrDefault(t => t["id"] == id)?["value"];

    private static int? Selected(string html, string id) => int.TryParse(Hidden(html, id), out var i) && i > 0 ? i : null;

    private static bool HasRoles(string html) => HtmlForm.Tags(html, "select").Any(s => s.Classes.Contains("folderContactRoleSelection"));

    /// <summary>The first option of the document kinds, «Αταξινόμητα» or as the installation names it.</summary>
    public static string Unsorted(string html) => UnsortedOption().Match(html) is { Success: true } m ? HtmlForm.Text(m.Groups[1].Value) : "Αταξινόμητα";

    public static ActionForm CreateForm(string html)
    {
        var types = (HtmlForm.Variable(html, "availableFolderTypes") as JsonArray ?? []).OfType<JsonObject>()
            .Select(t => new SelectOption { Id = t["Id"]!.GetValue<int>(), Label = t["FullName"]?.GetValue<string>() ?? "" }).ToList();
        if (types.Count == 0)
            return new ActionForm
            {
                Code = Create, Title = "Δημιουργία νέου φακέλου", Submit = "",
                Warnings = ["Δεν υπάρχουν διαθέσιμοι τύποι φακέλου για την υπηρεσία σας."],
            };
        var type = Selected(html, "preSelectedInstanceTypeId") is int p && types.Exists(t => t.Id == p) ? p : types[0].Id;
        var fields = new List<ActionField>
        {
            new()
            {
                Kind = "text", Key = "FolderName", Label = "Τίτλος φακέλου", Required = true, RequiredMessage = "Συμπληρώστε τον τίτλο του φακέλου.", MaxLength = 1000,
                Value = HtmlForm.Value(html, Name(html, "NewFolderName")),
            },
            new() { Kind = "select", Key = "FolderType", Label = "Τύπος φακέλου", Required = true, RequiredMessage = "Επιλέξτε τύπο φακέλου.", Options = types, Value = type },
            new() { Kind = "select", Key = "DocumentKind", Label = "Είδος εγγράφου στον φάκελο", Source = Kinds, DependsOn = "FolderType", Options = [new() { Id = 0, Label = Unsorted(html) }], Value = Selected(html, "preSelectedDocumentKindId") ?? 0 },
            new() { Kind = "select", Key = "Owner", Label = "Υπηρεσία", Required = true, RequiredMessage = "Επιλέξτε υπηρεσία.", Source = Owners, DependsOn = "FolderType", Options = [], Value = Selected(html, "preSelectedOwnerId") },
            new() { Kind = "select", Key = "Assignee", Label = "Υπεύθυνος", Source = Assignees, DependsOn = "Owner", Options = [] },
        };
        if (HasRoles(html))
            fields.Add(new() { Kind = "select", Key = "ContactRole", Label = "Ιδιότητα επαφής", Source = Roles, DependsOn = "FolderType", Options = [new() { Id = 0, Label = "--" }], Value = Selected(html, "preSelectedContactTypeId") ?? 0 });
        return new ActionForm { Code = Create, Title = "Δημιουργία νέου φακέλου", Submit = "Δημιουργία", Fields = fields, Message = "Θα δημιουργηθεί νέα υπόθεση που περιέχει το έγγραφο." };
    }

    public static RazorFields CreateFields(string html, Dictionary<string, System.Text.Json.JsonElement> v)
    {
        var name = (RazorFields.Text(v, "FolderName") ?? "").Trim();
        if (name.Length == 0) throw new ApiException("Συμπληρώστε τον τίτλο του φακέλου.");
        if (RazorFields.Int(v, "FolderType") is not > 0) throw new ApiException("Επιλέξτε τύπο φακέλου.");
        if (RazorFields.Int(v, "Owner") is not > 0) throw new ApiException("Επιλέξτε υπηρεσία.");
        var copy = Hidden(html, "docmentId") ?? throw new ApiException("Η φόρμα της ενέργειας δεν διαβάστηκε από το Docutracks.");
        var kind = RazorFields.Int(v, "DocumentKind") ?? 0;
        var f = new RazorFields();
        f.Add(Name(html, "FoldersSet"), "True").Add(Name(html, "NewFolderName"), name).Add(Name(html, "NewFolderTypeInstanceId"), RazorFields.Int(v, "FolderType"));
        f.Add(Name(html, "NewFolderDocumentKindId"), kind).Add(Name(html, "NewFolderOwningGroupId"), RazorFields.Int(v, "Owner")).Add(Name(html, "NewFolderAssigneeId"), RazorFields.Int(v, "Assignee"));
        if (HasRoles(html)) f.Add(Name(html, "NewFolderContactRoleId"), RazorFields.Int(v, "ContactRole") ?? 0);
        return f.Add("NewFolder.FolderDocuments.Id", $"{copy}, {kind.ToString(CultureInfo.InvariantCulture)}");
    }

    /* ---------- personal folders ---------- */

    public static readonly (string Type, string Label)[] Trees = [("central", "Κεντρικοί φάκελοι"), ("personal", "Προσωπικοί φάκελοι"), ("shared", "Κοινόχρηστοι φάκελοι")];

    public static int PageSize(string html) => int.TryParse(HtmlForm.Tags(html, "input").FirstOrDefault(i => i["id"] == "paging-info")?["data-page-size"], out var n) ? n : 0;

    public static int Pages(string html, string type) =>
        int.TryParse(HtmlForm.Tags(html, "div").FirstOrDefault(d => d["id"] == type + "-folder-info")?["data-total-pages"], out var n) ? n : 1;

    /// <summary>The part of the page that holds one tree.</summary>
    public static List<FolderNode> Tree(string html, string type)
    {
        var from = html.IndexOf($"id=\"{type}-folders-treeview\"", StringComparison.Ordinal);
        if (from < 0) return [];
        var ends = Trees.Select(t => html.IndexOf($"id=\"{t.Type}-folder-info\"", from, StringComparison.Ordinal)).Append(html.IndexOf("right-side", from, StringComparison.Ordinal)).Where(i => i > 0).ToList();
        return Nodes(html[from..(ends.Count > 0 ? ends.Min() : html.Length)]);
    }

    /// <summary>A Telerik TreeView: nested `li`, with the text `name||id` in `span.t-in`.</summary>
    public static List<FolderNode> Nodes(string html)
    {
        var root = new List<FolderNode>();
        // One entry per open `li`; null until its text is read.
        var open = new Stack<FolderNode?>();
        foreach (Match m in TreeToken().Matches(html))
        {
            if (m.Value.StartsWith("</", StringComparison.Ordinal))
            {
                if (open.Count > 0) open.Pop();
            }
            else if (!m.Groups[1].Success) open.Push(null);
            else
            {
                var text = HtmlForm.Text(m.Groups[1].Value);
                var cut = text.LastIndexOf("||", StringComparison.Ordinal);
                if (open.Count == 0 || cut < 0 || !int.TryParse(text[(cut + 2)..], out var id)) continue;
                var node = new FolderNode { Id = id, Name = text[..cut].Trim() };
                open.Pop();
                (open.FirstOrDefault(n => n is not null)?.Children ?? root).Add(node);
                open.Push(node);
            }
        }
        return root;
    }

    [GeneratedRegex("""<li\b[^>]*>|</li>|<(?:span|a)\b[^>]*class=["'][^"']*\bt-in\b[^"']*["'][^>]*>(.*?)</(?:span|a)>""", RegexOptions.Singleline)] private static partial Regex TreeToken();
    [GeneratedRegex("""<option value="0">([^<]*)</option>""")] private static partial Regex UnsortedOption();
}
