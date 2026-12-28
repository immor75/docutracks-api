namespace Docutracks.Api.Documents;

/// <summary>
/// UiKimdisApiPublish.cshtml: what KimdisService.BuildPreview would send to ΚΗΜΔΗΣ, with its checks. The
/// preview is taken from the page, so that what the user approves is what the service sends.
/// </summary>
internal static class KimdisForm
{
    public const string Code = "UiKimdisApiPublish";
    private const string Section = "kimdis-api-section-title";

    public static bool CanSend(string html) => HtmlForm.Tags(html, "input").Concat(HtmlForm.Tags(html, "button")).Any(b => b.Classes.Contains("kimdis-api-publish-submit") && !b.Has("disabled"));

    public static ActionForm Build(string html)
    {
        if (!html.Contains("kimdis-api-preview", StringComparison.Ordinal)) throw new ApiException("Η προεπισκόπηση για το ΚΗΜΔΗΣ δεν διαβάστηκε από το Docutracks.");
        var fields = new List<ActionField>();
        foreach (var note in HtmlForm.Tags(html, "div").Where(d => d.Classes.Contains("kimdis-api-note")))
        {
            var inner = HtmlForm.Inner(html, note);
            var strong = HtmlForm.Tags(inner, "strong").FirstOrDefault();
            var lines = Texts(inner, "li");
            fields.Add(new()
            {
                Kind = "warning", Key = $"Note{fields.Count}", Label = HtmlForm.Text(strong is null ? inner : HtmlForm.Inner(inner, strong)), Lines = lines.Count > 0 ? lines : null,
                Tone = note.Classes.Contains("kimdis-api-note-error") ? "error" : note.Classes.Contains("kimdis-api-note-warning") ? null : "info",
            });
        }
        var sections = Sections(html);
        if (sections.Count > 0) fields.Add(new() { Kind = "preview", Key = "Preview", Label = "Στοιχεία που θα σταλούν", Sections = sections });
        var hint = HtmlForm.Tags(html, "p").FirstOrDefault(p => p.Classes.Contains("kimdis-api-hint"));
        return new ActionForm
        {
            // Without «Submit» the form has nothing to send: the notes say why.
            Code = Code, Title = "Δημοσίευση σε ΚΗΜΔΗΣ (API)", Submit = CanSend(html) ? "Αποστολή στο ΚΗΜΔΗΣ" : "",
            Message = hint is null ? null : HtmlForm.Text(HtmlForm.Inner(html, hint)), Fields = fields,
        };
    }

    private static List<string> Texts(string html, string tag) => HtmlForm.Tags(html, tag).Select(t => HtmlForm.Text(HtmlForm.Inner(html, t))).Where(t => t.Length > 0).ToList();

    private static List<PreviewSection> Sections(string html)
    {
        var list = new List<PreviewSection>();
        var titles = HtmlForm.Tags(html, "h4").Where(t => t.Classes.Contains(Section)).ToList();
        var details = HtmlForm.Tags(html, "details").Where(t => t.Classes.Contains("kimdis-api-json")).ToList();
        for (var i = 0; i < titles.Count; i++)
        {
            var end = i + 1 < titles.Count ? titles[i + 1].Index : details.Count > 0 && details[0].Index > titles[i].End ? details[0].Index : html.Length;
            var part = html[titles[i].End..end];
            var title = HtmlForm.Text(HtmlForm.Inner(html, titles[i]));
            if (HtmlForm.Tags(part, "ul").FirstOrDefault(u => u.Classes.Contains("kimdis-api-members")) is { } members)
                list.Add(new() { Title = title, Lines = Texts(HtmlForm.Inner(part, members), "li") });
            else if (HtmlForm.Tags(part, "table").FirstOrDefault() is { } table)
            {
                var inner = HtmlForm.Inner(part, table);
                var rows = HtmlForm.Tags(inner, "tr").Select(r => HtmlForm.Inner(inner, r)).ToList();
                if (table.Classes.Contains("kimdis-api-items-table"))
                    list.Add(new() { Title = title, Head = Texts(rows.FirstOrDefault() ?? "", "th"), Rows = rows.Skip(1).Select(Cells).Where(r => r.Count > 0).ToList() });
                else
                    list.Add(new() { Title = title, Items = rows.Select(r => new InfoItem(Texts(r, "th").FirstOrDefault() ?? "", Texts(r, "td").FirstOrDefault() ?? "")).ToList() });
            }
        }
        foreach (var d in details)
        {
            var inner = HtmlForm.Inner(html, d);
            if (HtmlForm.Tags(inner, "pre").FirstOrDefault() is not { } pre) continue;
            list.Add(new() { Title = Texts(inner, "summary").FirstOrDefault() ?? "JSON", Code = System.Net.WebUtility.HtmlDecode(HtmlForm.Inner(inner, pre)).Trim() });
        }
        return list;
        // Empty cells stay, so that the columns match the head.
        static List<string> Cells(string row) => HtmlForm.Tags(row, "td").Select(t => HtmlForm.Text(HtmlForm.Inner(row, t))).ToList();
    }
}
