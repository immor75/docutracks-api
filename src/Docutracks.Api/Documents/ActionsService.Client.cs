using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Docutracks.Api.Documents;

/// <summary>
/// Actions that exist only where the organisation has the integration: politis.gov.gr, publication on
/// the organisation's site, Κοινωφελείς. What their forms offer depends on configuration and on data
/// kept encrypted (the applicant's identifier), so it is read from the classic form as the user sees it.
/// </summary>
public sealed partial class ActionsService
{
    private const string Politis = "UiPolitisUpdate", SitePublish = "UiSitePublish", PublicBenefit = "UiPublishToPublicBenefit";

    /// <summary>Forms with nothing to fill in, posted to `{code}/{id}` with the hidden fields of the page.</summary>
    private static readonly string[] SendForCodes = ["UiSendForSitePublish", "UiSendForOrgDefinition"];

    private static readonly string[] ClientCodes = [Politis, SitePublish, PublicBenefit, .. SendForCodes];

    private async Task<string> FormPage(string code, int groupId, int id, CancellationToken ct)
    {
        var html = await classic.GetPage(classic.Url("Document", groupId, $"UiViewDoc/{code}/{id}"), ct);
        if (!html.Contains("uiactionexec", StringComparison.OrdinalIgnoreCase) && ClassicClient.ErrorMessage(html) is { } error) throw new ApiException(error);
        return html;
    }

    private async Task<ActionForm> ClientForm(string code, int groupId, int id, int maxComment, CancellationToken ct) => code switch
    {
        Politis => PolitisForm.Build(await FormPage(code, groupId, id, ct), maxComment),
        SitePublish => SitePublishForm(await FormPage(code, groupId, id, ct)),
        PublicBenefit => new ActionForm
        {
            Code = code, Title = "Δημοσίευση στις Κοινωφελείς", Submit = "Δημοσίευση", Message = "Το έγγραφο θα δημοσιευτεί στις Κοινωφελείς.",
        },
        "UiSendForSitePublish" => new ActionForm
        {
            Code = code, Title = "Αποστολή για δημοσίευση στην ιστοσελίδα του φορέα", Submit = "Αποστολή",
            Message = "Το έγγραφο θα σταλεί στην υπηρεσία που δημοσιεύει στην ιστοσελίδα του φορέα.",
        },
        _ => new ActionForm
        {
            Code = code, Title = "Αποστολή για Χαρακτηρισμό", Submit = "Αποστολή", Message = "Το έγγραφο θα σταλεί στην υπηρεσία που ορίζει τον χαρακτηρισμό του.",
        },
    };

    /* ---------- site of the organisation ---------- */

    private const string Island = "CurrentDocument.AegeanUniversityIsland", Announcement = "CurrentDocument.AegeanUniversityAnnouncementType",
        FileDescription = "CurrentDocument.AegeanUniversityFileDescription";

    /// <summary>The page has fields only with the publisher of the University of the Aegean.</summary>
    internal static ActionForm SitePublishForm(string html)
    {
        var form = new ActionForm
        {
            Code = SitePublish, Title = "Δημοσίευση εγγράφου στην ιστοσελίδα του φορέα", Submit = "Δημοσίευση",
            Message = "Το έγγραφο θα δημοσιευτεί στην ιστοσελίδα του φορέα.",
        };
        void Add(string field, string key, string label)
        {
            if (HtmlForm.Select(html, field) is not { } items) return;
            var options = items.Where(o => int.TryParse(o.Value, out _)).Select(o => new SelectOption { Id = int.Parse(o.Value, CultureInfo.InvariantCulture), Label = o.Label }).ToList();
            var now = items.FirstOrDefault(o => o.Selected && int.TryParse(o.Value, out _));
            form.Fields.Add(new() { Kind = "select", Key = key, Label = label, Options = options, Value = now is null ? null : int.Parse(now.Value, CultureInfo.InvariantCulture) });
        }
        Add(Island, "Island", "Νησί");
        Add(Announcement, "AnnouncementType", "Τύπος Ανακοίνωσης");
        if (html.Contains($"name=\"{FileDescription}\"", StringComparison.Ordinal))
            form.Fields.Add(new() { Kind = "text", Key = "FileDescription", Label = "Περιγραφή Αρχείου", MaxLength = 200 });
        return form;
    }

    /* ---------- run ---------- */

    /// <summary>The fields of a client form; `html` is the form as the classic UI has it now.</summary>
    internal static RazorFields ClientFields(string code, string html, Dictionary<string, JsonElement> v)
    {
        const string P = Classic.Params;
        switch (code)
        {
            case Politis:
                return PolitisForm.Fields(html, v);
            case SitePublish:
            {
                var f = new RazorFields();
                if (HtmlForm.Select(html, Island) is null) return f;
                f.Add(Island, RazorFields.Int(v, "Island") ?? 0);
                f.Add(Announcement, RazorFields.Int(v, "AnnouncementType")
                    ?? HtmlForm.Select(html, Announcement)?.Select(o => int.TryParse(o.Value, out var i) ? (int?)i : null).FirstOrDefault(i => i is not null));
                f.Add(FileDescription, RazorFields.Text(v, "FileDescription") ?? "");
                return f;
            }
            case "UiSendForSitePublish" or "UiSendForOrgDefinition":
            {
                // The receiver comes from the configuration; the page carries it.
                var f = new RazorFields();
                foreach (var name in new[] { "Kinisi.GroupReceivers.Id", "Kinisi.EnergeiaTypes.Id", "Kinisi.Kinds.Id" })
                    f.Add(P + name, HtmlForm.Value(html, P + name) is { Length: > 0 } value ? value : throw new ApiException("Η φόρμα της ενέργειας δεν διαβάστηκε από το Docutracks."));
                if (HtmlForm.Value(html, P + "Kinisi.GroupReceivers.Id") == "0")
                    throw new ApiException("Δεν έχει οριστεί υπηρεσία για τον χαρακτηρισμό. Επικοινωνήστε με τον διαχειριστή.");
                return f;
            }
            default:
                return new RazorFields();
        }
    }

    /* ---------- lookup ---------- */

    /// <summary>
    /// Values too many to send with a form (contacts, the procedures of ΜΙΤΟΣ from PolitisController.SearchProcedures),
    /// or that depend on another field (`parent`).
    /// </summary>
    public async Task<List<LookupItem>> Lookup(string source, int groupId, string? search, int? parent, CancellationToken ct)
    {
        var term = (search ?? "").Trim();
        if (source == ContactsSource) return await Contacts(groupId, term, ct);
        if (source is FolderForms.Kinds or FolderForms.Owners or FolderForms.Assignees or FolderForms.Roles) return await FolderOptions(source, parent ?? 0, ct);
        if (source != PolitisForm.Procedures) throw ApiException.NotFound();
        if (term.Length < 2) return [];
        var text = await classic.GetPage(classic.Page("Politis/SearchProcedures") + "?term=" + Uri.EscapeDataString(term), ct);
        try
        {
            return PolitisForm.ProcedureItems(JsonNode.Parse(text), DateTime.Today);
        }
        catch (JsonException)
        {
            throw new ApiException("Η αναζήτηση διαδικασιών δεν απάντησε όπως αναμενόταν.");
        }
    }
}

/// <summary>UiPolitisUpdate.cshtml: registers a new case at politis.gov.gr, or moves an existing one to a stage.</summary>
internal static partial class PolitisForm
{
    public const string Procedures = "politis-procedures";
    private const string N = Classic.Params + "PolitisUpdate.";
    private const int Natural = 1, Legal = 2, Internal = 1, External = 2;
    private const string Forwarded = "FORWARDED";
    private const string InvalidAfm = "Το ΑΦΜ δεν είναι έγκυρο.", TransferFields = "Συμπληρώστε όλα τα υποχρεωτικά στοιχεία προορισμού.",
        BadEmail = "Το email προορισμού δεν είναι έγκυρο.";

    private sealed record StageRow(int Id, string Code, string Label, bool Current, bool Terminal);

    /// <summary>The stages of the page, numbered as they stand; empty for a case not registered yet.</summary>
    private static List<StageRow> Stages(string html)
    {
        var labels = HtmlForm.Tags(html, "label").Where(l => l["data-stage"] is { Length: > 0 }).ToList();
        return labels.Select((l, i) =>
        {
            var inner = HtmlForm.Inner(html, l);
            var name = HtmlForm.Tags(inner, "span").FirstOrDefault(s => s.Classes.Contains("name"));
            var input = HtmlForm.Inputs(inner, N + "Stage").FirstOrDefault();
            return new StageRow(i + 1, l["data-stage"]!, name is null ? l["data-stage"]! : HtmlForm.Text(HtmlForm.Inner(inner, name)),
                input?.Has("checked") == true, l["data-terminal"] == "true");
        }).ToList();
    }

    private static ActionField Text(string key, string label, int max, string? value = null, string? required = null, List<FieldCondition>? showIf = null, string? hint = null) => new()
    {
        Kind = "text", Key = key, Label = label, MaxLength = max, Value = value, Hint = hint, ShowIf = showIf,
        Required = required is null ? null : true, RequiredMessage = required,
    };

    public static ActionForm Build(string html, int maxComment)
    {
        var stages = Stages(html);
        if (stages.Count == 0 && HtmlForm.Value(html, N + "ProcedureId") is null) throw new ApiException("Η φόρμα της ενέργειας δεν διαβάστηκε από το Docutracks.");
        var fields = new List<ActionField>();
        var summary = Summary(html);
        if (summary.Count > 0) fields.Add(new() { Kind = "info", Key = "Info", Label = "Υπόθεση", Items = summary });
        if (stages.Count == 0) Registration(html, fields);

        var date = DateTime.TryParseExact(HtmlForm.Value(html, N + "EstimatedCompletion"), "dd/MM/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : null;
        fields.Add(new() { Kind = "date", Key = "EstimatedCompletion", Label = "Εκτιμώμενος χρόνος διεκπεραίωσης", NotPast = true, Value = date });
        fields.Add(new()
        {
            Kind = "checkbox", Key = "DocsComplete", Label = "Πληρότητα δικαιολογητικών", Value = HtmlForm.Checked(html, N + "DocsComplete"),
            Hint = "Ελέγχθηκε η πληρότητα των δικαιολογητικών του αιτούντος.",
        });
        if (stages.Count > 0) Stage(html, stages, fields, maxComment);
        return new ActionForm
        {
            Code = "UiPolitisUpdate", Title = "Ενημέρωση politis.gov.gr", Submit = "Ενημέρωση", Fields = fields,
            Message = stages.Count == 0
                ? "Νέα υπόθεση: ελέγξτε τα στοιχεία και προχωρήστε σε καταχώριση."
                : "Υπάρχουσα υπόθεση: επιλέξτε νέο στάδιο για ενημέρωση.",
        };
    }

    private static List<InfoItem> Summary(string html)
    {
        var spans = HtmlForm.Tags(html, "span").Where(s => s.Classes.Contains("k") || s.Classes.Contains("v")).ToList();
        var items = new List<InfoItem>();
        for (var i = 0; i + 1 < spans.Count; i++)
            if (spans[i].Classes.Contains("k") && spans[i + 1].Classes.Contains("v") && HtmlForm.Text(HtmlForm.Inner(html, spans[i + 1])) is { Length: > 0 } value)
                items.Add(new InfoItem(HtmlForm.Text(HtmlForm.Inner(html, spans[i])).TrimEnd(':'), value));
        return items;
    }

    private static void Registration(string html, List<ActionField> fields)
    {
        var procedure = HtmlForm.Inputs(html, N + "ProcedureId").First();
        fields.Add(new()
        {
            Kind = "search", Source = Procedures, Key = "Procedure", Label = "Διαδικασία", Required = true, RequiredMessage = "Η διαδικασία είναι υποχρεωτική.",
            Hint = "Αναζήτηση με τίτλο ή ΜΑΚ, από 2 χαρακτήρες.",
            Value = int.TryParse(procedure["value"], out var id) ? new LookupItem { Id = id, Label = procedure["data-initial-text"] is { Length: > 0 } t ? t : id.ToString(CultureInfo.InvariantCulture) } : null,
        });
        var legal = HtmlForm.Inputs(html, N + "SubjectType").Any(i => i["value"] == "LEGAL" && i.Has("checked"));
        fields.Add(new()
        {
            Kind = "radio", Key = "SubjectType", Label = "Είδος Αιτούντος", Required = true, Value = legal ? Legal : Natural,
            Options = [new() { Id = Natural, Label = "Φυσικό Πρόσωπο" }, new() { Id = Legal, Label = "Νομικό Πρόσωπο" }],
        });
        List<FieldCondition> natural = [new("SubjectType", Natural)];
        var kinds = HtmlForm.Select(html, N + "SubjectIdKind") ?? [];
        var selected = kinds.FindIndex(k => k.Selected);
        fields.Add(new()
        {
            Kind = "select", Key = "SubjectIdKind", Label = "Είδος Ταυτοποιητικού", Required = true, ShowIf = natural,
            Options = kinds.Select((k, i) => new SelectOption { Id = i + 1, Label = k.Label }).ToList(), Value = selected < 0 ? 1 : selected + 1,
        });
        fields.Add(Text("SubjectIdValue", "Ταυτοποιητικό", 175, HtmlForm.Value(html, N + "SubjectIdValue"), "Το ταυτοποιητικό είναι υποχρεωτικό.", natural));
        fields.Add(Text("LegalEntityAfm", "ΑΦΜ Νομικού Προσώπου", 9, HtmlForm.Value(html, N + "LegalEntityAfm"), "Το ταυτοποιητικό είναι υποχρεωτικό.", [new("SubjectType", Legal)]));
    }

    private static void Stage(string html, List<StageRow> stages, List<ActionField> fields, int maxComment)
    {
        fields.Add(new()
        {
            Kind = "radio", Key = "Stage", Label = "Επόμενο διαδικαστικό στάδιο", Required = true, RequiredMessage = "Επιλέξτε το επόμενο διαδικαστικό στάδιο.",
            Value = stages.FirstOrDefault(s => s.Current)?.Id,
            Options = stages.Select(s => new SelectOption { Id = s.Id, Label = s.Label + (s.Current ? " (τρέχον)" : s.Terminal ? " (τερματικό)" : "") }).ToList(),
        });
        foreach (var t in stages.Where(s => s.Terminal))
            fields.Add(new() { Kind = "warning", Key = $"Terminal{t.Id}", Label = "Προσοχή: πρόκειται για τερματικό διαδικαστικό στάδιο.", ShowIf = [new("Stage", t.Id)] });
        if (stages.FirstOrDefault(s => s.Code == Forwarded) is { } forward)
        {
            var on = new FieldCondition("Stage", forward.Id);
            List<FieldCondition> inside = [on, new("Target", Internal)], outside = [on, new("Target", External)];
            fields.Add(new()
            {
                Kind = "radio", Key = "Target", Label = "Προώθηση Υπόθεσης", Required = true, Value = Internal, ShowIf = [on],
                Options = [new() { Id = Internal, Label = "Εσωτερική Υπηρεσία" }, new() { Id = External, Label = "Εξωτερικός Φορέας" }],
            });
            var (code, name) = Own(html);
            fields.Add(new()
            {
                Kind = "info", Key = "OwnOrganisation", Label = "Φορέας προορισμού", ShowIf = inside,
                Items = code.Length == 0 || name.Length == 0
                    ? [new("Φορέας προορισμού", NotConfigured)]
                    : [new("Κωδικός φορέα προορισμού (ΣΔΑΔ)", code), new("Ονομασία υπηρεσίας προορισμού", name)],
            });
            var groups = Groups(html);
            fields.Add(new()
            {
                Kind = "select", Key = "InternalGroup", Label = "Υπηρεσία (Οργανόγραμμα)", ShowIf = inside,
                Options = groups.Select(g => new SelectOption { Id = int.Parse(g.Value, CultureInfo.InvariantCulture), Label = g.Label }).ToList(),
                Hint = groups.Count == 0 ? "Δεν βρέθηκε υπηρεσία με Κωδικό Οργανικής Μονάδας (ΣΔΑΔ-HRMS)." : null,
            });
            fields.Add(Text("PhoreaId", "Κωδικός φορέα προορισμού (ΣΔΑΔ)", 60, null, TransferFields, outside, "Π.χ. 100012345."));
            fields.Add(Text("UnitName", "Ονομασία υπηρεσίας προορισμού", 500, null, TransferFields, outside));
            fields.Add(Text("OrganicUnitCode", "Κωδικός Διεύθυνσης/Τμήματος προορισμού", 60, null, null, outside));
            fields.Add(Text("OrganicUnitName", "Ονομασία Διεύθυνσης/Τμήματος προορισμού", 500, null, null, outside));
            fields.Add(Text("UnitPhone", "Τηλέφωνο μονάδας προορισμού", 50, null, TransferFields, [on]));
            fields.Add(Text("UnitEmail", "Email μονάδας προορισμού", 256, null, TransferFields, [on]));
            fields.Add(new()
            {
                Kind = "comment", Key = "InterServiceComment", Label = "Παρατήρηση προς υπηρεσία (προαιρετικά)", MaxLength = maxComment, ShowIf = [on],
                Value = StoredComment(html),
            });
        }
        fields.Add(new() { Kind = "comment", Key = "CitizenComment", Label = "Παρατήρηση προς πολίτη (προαιρετικά)", MaxLength = maxComment });
    }

    private const string NotConfigured = "Δεν έχει οριστεί Κωδικός Φορέα (ΣΔΑΔ-HRMS) στην εγκατάσταση. Επικοινωνήστε με τον διαχειριστή.";

    private static (string Code, string Name) Own(string html) =>
        ((HtmlForm.Value(html, N + "TransferTargetPhoreaId") ?? "").Trim(), (HtmlForm.Value(html, N + "TransferTargetUnitName") ?? "").Trim());

    private static List<HtmlForm.SelectItem> Groups(string html) =>
        (HtmlForm.Select(html, "politis-internal-group") ?? []).Where(o => int.TryParse(o.Value, out _)).ToList();

    /// <summary>The comment sent last time, which the page keeps in its script.</summary>
    private static string? StoredComment(string html)
    {
        var m = StoredCommentVar().Match(html);
        if (!m.Success) return null;
        try
        {
            return JsonSerializer.Deserialize<string>(m.Groups[1].Value) is { Length: > 0 } s ? s : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /* ---------- run ---------- */

    public static RazorFields Fields(string html, Dictionary<string, JsonElement> v)
    {
        var f = new RazorFields();
        string Get(string key) => (RazorFields.Text(v, key) ?? "").Trim();
        static void Must(bool ok, string message)
        {
            if (!ok) throw new ApiException(message);
        }

        f.Add(N + "Posted", true);
        var stages = Stages(html);
        if (stages.Count == 0)
        {
            var procedure = RazorFields.List<LookupItem>(v, "Procedure").FirstOrDefault();
            Must(procedure is { Id: > 0 }, "Η διαδικασία είναι υποχρεωτική.");
            f.Add(N + "ProcedureId", procedure!.Id);
            var legal = RazorFields.Int(v, "SubjectType") == Legal;
            f.Add(N + "SubjectType", legal ? "LEGAL" : "NATURAL");
            var kinds = HtmlForm.Select(html, N + "SubjectIdKind") ?? [];
            var kind = kinds.ElementAtOrDefault((RazorFields.Int(v, "SubjectIdKind") ?? 1) - 1)?.Value ?? "AFM";
            var value = Get(legal ? "LegalEntityAfm" : "SubjectIdValue");
            Must(value.Length > 0, "Το ταυτοποιητικό είναι υποχρεωτικό.");
            if (InvalidId(legal ? "AFM" : kind, value) is { } error) throw new ApiException(error);
            f.Add(N + "SubjectIdKind", kind);
            f.Add(N + "SubjectIdValue", legal ? "" : value);
            f.Add(N + "LegalEntityAfm", legal ? value : "");
        }

        var day = RazorFields.Text(v, "EstimatedCompletion");
        if (!string.IsNullOrWhiteSpace(day))
        {
            Must(string.CompareOrdinal(day, DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)) >= 0, "Η ημερομηνία δεν μπορεί να είναι παρελθοντική.");
            day = RazorFields.Day(day) ?? throw new ApiException("Η ημερομηνία δεν είναι έγκυρη.");
        }
        f.Add(N + "EstimatedCompletion", day ?? "");
        f.Add(N + "DocsComplete", RazorFields.Bool(v, "DocsComplete"));
        if (stages.Count == 0) return f;

        var stage = stages.FirstOrDefault(s => s.Id == RazorFields.Int(v, "Stage"));
        Must(stage is not null, "Επιλέξτε το επόμενο διαδικαστικό στάδιο.");
        f.Add(N + "Stage", stage!.Code);
        f.Add(N + "CitizenComment", Get("CitizenComment"));
        if (stage.Code != Forwarded) return f;

        var isInternal = RazorFields.Int(v, "Target") != External;
        var (phorea, unit) = isInternal ? Own(html) : (Get("PhoreaId"), Get("UnitName"));
        Must(phorea.Length > 0 && unit.Length > 0, isInternal ? NotConfigured : TransferFields);
        Must(Get("UnitPhone").Length > 0 && Get("UnitEmail").Length > 0, TransferFields);
        Must(Email().IsMatch(Get("UnitEmail")), BadEmail);
        var (organicCode, organicName) = (Get("OrganicUnitCode"), Get("OrganicUnitName"));
        if (isInternal)
        {
            var id = RazorFields.Int(v, "InternalGroup")?.ToString(CultureInfo.InvariantCulture);
            var group = id is null ? null : Groups(html).FirstOrDefault(g => g.Value == id) ?? throw new ApiException("Η υπηρεσία δεν είναι πια διαθέσιμη. Επιλέξτε ξανά.");
            (organicCode, organicName) = (group?.Tag["data-hrms-code"] ?? "", group?.Tag["data-group-name"] ?? "");
        }
        f.Add(N + "TransferTargetIsInternal", isInternal);
        f.Add(N + "TransferTargetPhoreaId", phorea);
        f.Add(N + "TransferTargetUnitName", unit);
        f.Add(N + "TransferTargetOrganicUnitCode", organicCode);
        f.Add(N + "TransferTargetOrganicUnitName", organicName);
        f.Add(N + "TransferTargetUnitPhone", Get("UnitPhone"));
        f.Add(N + "TransferTargetUnitEmail", Get("UnitEmail"));
        f.Add(N + "InterServiceComment", Get("InterServiceComment"));
        return f;
    }

    /* ---------- identifiers ---------- */

    /// <summary>What blocks the form: ΑΔΤ has no check digit, so there it only has to be filled in.</summary>
    internal static string? InvalidId(string kind, string value) => kind switch
    {
        "AFM" when !IsAfm(value) => InvalidAfm,
        "AMKA" when !IsAmka(value) => "Το ΑΜΚΑ δεν είναι έγκυρο.",
        "PA" when !IsPersonalNumber(value) => "Ο Προσωπικός Αριθμός δεν είναι έγκυρος (3 γράμματα και έγκυρο ΑΦΜ).",
        _ => null,
    };

    internal static bool IsAfm(string s)
    {
        if (s.Length != 9 || !s.All(char.IsAsciiDigit) || s == "000000000") return false;
        var sum = 0;
        for (var i = 0; i < 8; i++) sum += (s[i] - '0') << (8 - i);
        return sum % 11 % 10 == s[8] - '0';
    }

    /// <summary>ddMMyy, then the Luhn check digit.</summary>
    internal static bool IsAmka(string s)
    {
        if (s.Length != 11 || !s.All(char.IsAsciiDigit)) return false;
        if (!DateTime.TryParseExact(s[..6], "ddMMyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) return false;
        var sum = 0;
        for (var i = 0; i < 11; i++)
        {
            var n = s[i] - '0';
            if (i % 2 == 1) n = n * 2 > 9 ? n * 2 - 9 : n * 2;
            sum += n;
        }
        return sum % 10 == 0;
    }

    private static bool IsPersonalNumber(string s)
    {
        s = Separators().Replace(s.ToUpperInvariant(), "");
        return s.Length == 12 && s[..3].All(c => "ΑΒΕΖΗΙΚΜΝΟΡΤΥΧABEZHIKMNOPTYX".Contains(c)) && IsAfm(s[3..]);
    }

    /* ---------- procedures ---------- */

    /// <summary>`[{ id, text, defaultEstimatedDays }]`; picking a procedure proposes the completion date.</summary>
    internal static List<LookupItem> ProcedureItems(JsonNode? json, DateTime today) =>
        (json as JsonArray ?? []).OfType<JsonObject>().Select(p =>
        {
            var days = p["defaultEstimatedDays"]?.GetValue<int>() ?? 0;
            return new LookupItem
            {
                Id = p["id"]?.GetValue<int>() ?? 0, Label = p["text"]?.GetValue<string>() ?? "",
                Sets = days > 0 ? new() { ["EstimatedCompletion"] = today.AddDays(days).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) } : null,
            };
        }).Where(p => p.Id > 0).ToList();

    [GeneratedRegex("""storedInterServiceComment\s*=\s*("(?:[^"\\]|\\.)*")""")] private static partial Regex StoredCommentVar();
    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$")] private static partial Regex Email();
    [GeneratedRegex(@"[\s\-.]")] private static partial Regex Separators();
}
