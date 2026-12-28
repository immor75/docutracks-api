using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Docutracks.Api.Documents;

/// <summary>
/// The external recipients of UiSend.cshtml (_UiSendContacts, _UiSendExternalDispatchContacts). Who is
/// pending or has the document already, what the message says and which related documents may go with
/// it depend on many settings, so they are read from the form as the user sees it. The page is read
/// again when the form is posted; from the client come only the choices of the user.
/// </summary>
internal static partial class MailForm
{
    private const string P = Classic.Params;
    private const string Lines = "Mail";
    private const string Subject = P + "CustomEmail.CustomEmail.Subject", Body = P + "CustomEmail.CustomEmail.MessageBody", Password = P + "CustomEmail.CustomEmail.EncryptionPassword";
    private const string Forward = P + "ForwardForProcessingFlag.ForwardForProcessing", Reply = P + "SendReplyToCitizen";
    private const string NoReceiver = "Παρακαλώ επιλέξτε τουλάχιστον έναν αποδέκτη.", BadAddress = "Δεν είναι δυνατή η αποστολή σε μη έγκυρη διεύθυνση e-mail: ";

    /// <summary>A list of the form: its key here, its label, the two containers of the page and the field it posts.</summary>
    private sealed record Box(string Key, string Label, string Pending, string Sent, string Field);

    private static readonly Box[] Contacts =
    [
        new(Lines + "Recipients", "Αποδέκτες", "CurrentDocument_RecipientPendingSend_Class", "CurrentDocument_RecipientAlreadySend_Class", P + "Recipient.Recipients"),
        new(Lines + "Shares", "Κοινοποιήσεις", "CurrentDocument_AnnouncementsPendingSend_Class", "CurrentDocument_AnnouncementsAlreadySend_Class", P + "ContactKoinopoihseis.Recipients"),
        new(Lines + "Transactors", "Συναλλασσόμενοι", "CurrentDocument_ContactTransactorsPendingSend_Class", "CurrentDocument_ContactTransactorsAlreadySend_Class", P + "ContactTransactors.Transactors"),
    ];

    private static readonly Box[] Dispatches =
    [
        Dispatch(Contacts[0], "DocumentContactRecipients.DocumentContactRecipientWrappers"),
        Dispatch(Contacts[1], "DocumentContactShares.DocumentContactShareWrappers"),
        Dispatch(Contacts[2], "DocumentContactTransactors.DocumentContactTransactorsWrappers"),
    ];

    private static Box Dispatch(Box box, string field)
    {
        var id = "CurrentDocument_" + (P + field).Replace('.', '_') + "_Class";
        return box with { Pending = id, Sent = id + "_Sent", Field = P + field };
    }

    private sealed record Source(Box Box, List<Row> Pending, List<Row> Sent);

    private sealed record Row(MailLine Line, List<(string Key, string Value)> Dispatch);

    public static bool Has(string html) => Contacts.Concat(Dispatches).Any(b => Container(html, b.Pending) >= 0 || Container(html, b.Sent) >= 0);

    private static int Container(string html, string id) => html.IndexOf($"id=\"{id}\"", StringComparison.Ordinal);

    private static bool IsDispatch(string html) => Dispatches.Any(b => Container(html, b.Pending) >= 0 || Container(html, b.Sent) >= 0);

    /* ---------- reading ---------- */

    private static List<Source> Sources(string html)
    {
        var dispatch = IsDispatch(html);
        var sendTypes = dispatch ? HtmlForm.Variable(html, "sendTypes") as JsonArray : null;
        return (dispatch ? Dispatches : Contacts)
            .Where(b => dispatch || Container(html, b.Pending) >= 0)
            .Select(b => new Source(b, Rows(html, b.Pending, false, sendTypes), Rows(html, b.Sent, true, sendTypes)))
            .ToList();
    }

    private static string S(JsonNode? n) => n is JsonValue v ? v.ToString() : "";
    private static int I(JsonNode? n) => int.TryParse(S(n), NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) ? i : 0;

    /// <summary>`ContactLineSource.Build(settings, contacts, documentContacts, …)` of the script in the container.</summary>
    private static List<Row> Rows(string html, string container, bool sent, JsonArray? sendTypes)
    {
        var at = Container(html, container);
        if (at < 0) return [];
        const string call = "ContactLineSource.Build(";
        var build = html.IndexOf(call, at, StringComparison.Ordinal);
        if (build < 0) return [];
        var arguments = HtmlForm.Arguments(html, build + call.Length);
        if (arguments.Count < 3) throw new ApiException("Οι αποδέκτες του εγγράφου δεν διαβάστηκαν από το Docutracks.");
        static List<JsonObject> Objects(string text) =>
            HtmlForm.Json(text.Replace("&apos;", "'")) is JsonArray a ? a.OfType<JsonObject>().ToList() : throw new ApiException("Οι αποδέκτες του εγγράφου δεν διαβάστηκαν από το Docutracks.");
        var contacts = Objects(arguments[1]);
        var ways = Objects(arguments[2]);
        // The list of sent lines can be sent again only when the page offers it.
        var canResend = sent && html.Contains(container + "_Resend", StringComparison.Ordinal);

        MailLine Line(JsonObject c, string? email, string? note) => new()
        {
            Id = I(c["Id"]), Name = new[] { S(c["Eponimia"]), S(c["CompositeName"]), S(c["Name"]) }.FirstOrDefault(n => n.Trim().Length > 0)?.Trim() ?? $"Επαφή {I(c["Id"])}",
            Email = email, Emails = (c["Emails"] as JsonArray ?? []).Select(S).Where(e => e.Length > 0).Distinct().ToList(),
            Sent = sent ? true : null, CanResend = canResend && !string.IsNullOrWhiteSpace(email) ? true : null, Note = note,
        };
        if (ways.Count == 0) return contacts.Select(c => new Row(Line(c, S(c["Email"]), null), [])).ToList();

        var rows = new List<Row>();
        foreach (var way in ways)
        {
            if (contacts.FirstOrDefault(c => I(c["Id"]) == I(way["IdContact"])) is not { } contact) continue;
            var types = (sendTypes ?? []).OfType<JsonObject>().ToList();
            var type = types.FirstOrDefault(t => I(t["Id"]) == I(way["IdSendType"])) ?? types.FirstOrDefault(t => S(t["DispatchCode"]) == "Email");
            var infos = (contact["ContactInfos"] as JsonArray ?? []).OfType<JsonObject>()
                .Where(x => (type?["ContactInfoDefinitions"] as JsonArray ?? []).OfType<JsonObject>()
                    .Any(d => S(d["Code"]) == S(x["ContactInfoDefinition"]?["Code"]) || I(d["Id"]) == I(x["ContactInfoDefinition"]?["Id"]))).ToList();
            var info = infos.FirstOrDefault(x => I(x["Id"]) == I(way["IdContactInfo"]))
                       ?? infos.FirstOrDefault(x => I(x["Id"]) == I(contact["ContactInfo"]?["Id"])) ?? infos.FirstOrDefault();
            var isMail = S(type?["DispatchCode"]) == "Email";
            var date = DateTime.TryParse(S(way["DispatchDate"]), CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) : "";
            var note = string.Join(" · ", new[] { S(type?["Title"]), isMail ? "" : S(info?["Info"]), date }.Where(x => x.Length > 0));
            rows.Add(new Row(Line(contact, isMail ? S(info?["Info"]) is { Length: > 0 } e ? e : S(contact["Email"]) : null, note),
            [
                ("ContactId", S(way["IdContact"])), ("ContactRelationId", S(way["IdContactRelation"])), ("IsDispatched", S(way["IsDispatched"]) is "true" ? "true" : "false"),
                ("SendTypeId", I(type?["Id"]).ToString(CultureInfo.InvariantCulture)), ("ContactInfoId", I(info?["Id"]).ToString(CultureInfo.InvariantCulture)),
                ("DispatchDate", date), ("DispatchComments", S(way["DispatchComments"])),
            ]));
        }
        return rows;
    }

    /// <summary>The files of the document, when the sender may pick them per recipient.</summary>
    private static List<SelectOption> Attachments(string html)
    {
        if (HtmlForm.Variable(html, "allowSelectAttachments") is not JsonValue v || S(v) != "true") return [];
        var m = AttachmentsVar().Match(html);
        if (!m.Success) return [];
        var list = m.Groups[1].Value;
        if (!list.Contains('<')) list = System.Net.WebUtility.HtmlDecode(list);
        var options = HtmlForm.Tags(list, "option").Select(o => (Id: o["value"], Name: HtmlForm.Text(HtmlForm.Inner(list, o))))
            .Concat(HtmlForm.Tags(list, "input").Where(i => i["type"] == "checkbox").Select(i => (Id: i["value"], Name: i["aria-label"] ?? "")));
        return options.Where(o => int.TryParse(o.Id, out _)).Select(o => new SelectOption { Id = int.Parse(o.Id!, CultureInfo.InvariantCulture), Label = o.Name }).DistinctBy(o => o.Id).ToList();
    }

    private static List<RelatedFiles> Related(string html)
    {
        if (!html.Contains("name=\"sendRelatedDocumentsWithMail\"", StringComparison.Ordinal)) return [];
        var titles = HtmlForm.Tags(html, "span").Where(s => s.Classes.Contains("cell-text")).ToList();
        var files = HtmlForm.Tags(html, "input").Where(i => i.Has("docId") && i.Has("data-tags")).ToDictionary(i => i["docId"]!, i => i["data-tags"]!);
        return HtmlForm.Tags(html, "input").Where(i => i.Has("data-documentIdSelected")).Select(i =>
        {
            var id = i["data-documentIdSelected"]!;
            // Title and relation stand in the two cells before the checkbox.
            var before = titles.Where(t => t.Index < i.Index).TakeLast(2).ToList();
            var tags = files.TryGetValue(id, out var json) ? HtmlForm.Json(json) as JsonArray : null;
            return new RelatedFiles
            {
                Id = int.Parse(id, CultureInfo.InvariantCulture), Title = before.FirstOrDefault()?["title"] ?? $"Α/Α {id}", Relation = before.LastOrDefault()?["title"],
                Disabled = i.Has("disabled") ? true : null,
                Files = (tags ?? []).OfType<JsonObject>().Select(t => new FileOption(I(t["value"]), S(t["name"]), long.TryParse(S(t["size"]), out var n) ? n : 0)).ToList(),
            };
        }).ToList();
    }

    /// <summary>Without a main file the classic form hides subject and text, and says that no e-mail goes.</summary>
    private static bool HasMessage(string html)
    {
        var input = HtmlForm.Inputs(html, Subject).FirstOrDefault();
        if (input is null) return false;
        var block = HtmlForm.Tags(html[..input.Index], "div").LastOrDefault(d => d.Has("style"));
        return block is null || block["style"]?.Replace(" ", "").Contains("display:none", StringComparison.Ordinal) != true;
    }

    public static bool IsMandatory(string html) => MandatoryVar().IsMatch(html);

    private static string? TextArea(string html, string name) =>
        HtmlForm.Tags(html, "textarea").FirstOrDefault(t => t["name"] == name) is { } t ? System.Net.WebUtility.HtmlDecode(HtmlForm.Inner(html, t)).TrimStart('\r', '\n') : null;

    /* ---------- form ---------- */

    public static List<ActionField> Fields(string html, int maxComment)
    {
        var fields = new List<ActionField>();
        if (HtmlForm.Inputs(html, Reply).FirstOrDefault() is { } reply)
            fields.Add(new() { Kind = "checkbox", Key = "ReplyToCitizen", Label = "Απάντηση στον πολίτη", Value = reply.Has("checked") });
        if (HtmlForm.Tags(html, "div").FirstOrDefault(d => d.Classes.Contains("unsigned-doc-send-disabled-msg")) is { } off)
        {
            fields.Add(new() { Kind = "warning", Key = "MailOff", Tone = "info", Label = HtmlForm.Text(HtmlForm.Inner(html, off)) });
            return fields;
        }
        if (!Has(html)) return fields;

        var dispatch = IsDispatch(html);
        var files = Attachments(html);
        foreach (var s in Sources(html))
        {
            // Dispatch lines are set on the document: without any there is nothing to show.
            if (dispatch && s.Pending.Count + s.Sent.Count == 0) continue;
            fields.Add(new()
            {
                Kind = "mailRecipients", Key = s.Box.Key, Label = s.Box.Label + " (εξωτερικοί)", AllowNew = dispatch ? null : true, Source = dispatch ? null : ActionsService.ContactsSource,
                Recipients = [.. s.Pending.Select(r => r.Line), .. s.Sent.Select(r => r.Line)], Files = files.Count > 0 ? files : null,
                Hint = fields.Any(f => f.Kind == "mailRecipients") ? null
                    : dispatch ? "Ο τρόπος αποστολής ορίζεται στα στοιχεία του εγγράφου." : "Θα σταλούν ηλεκτρονικά μηνύματα στις διευθύνσεις e-mail αυτών των λιστών. Οι αλλαγές στους αποδέκτες ισχύουν μόνο για αυτή την αποστολή.",
            });
        }
        if (HtmlForm.Inputs(html, Forward).FirstOrDefault() is { } forward)
            fields.Add(new()
            {
                Kind = "checkbox", Key = "Forward", Label = "Προώθηση προς διεκπεραίωση",
                // The page checks it in a script: String('True').toLowerCase() === 'true'.
                Value = forward.Has("checked") || ForwardVar().IsMatch(html),
            });

        long total = long.TryParse(S(HtmlForm.Variable(html, "CurrentDocumentFilesTotalSize")), out var size) ? size : 0;
        var limit = I(HtmlForm.Variable(html, "emailAttachmentsMaxFileSizeInMB"));
        if (limit <= 0) limit = 25;
        var related = Related(html);
        if (HasMessage(html))
        {
            fields.Add(new() { Kind = "text", Key = "MailSubject", Label = "Θέμα μηνύματος", MaxLength = 500, Value = HtmlForm.Value(html, Subject) });
            fields.Add(new() { Kind = "comment", Key = "MailBody", Label = "Κείμενο μηνύματος", MaxLength = Math.Max(4000, maxComment), Value = TextArea(html, Body) });
            if (HtmlForm.Inputs(html, Password).Any())
            {
                fields.Add(new() { Kind = "checkbox", Key = "Encrypt", Label = "Κρυπτογράφηση αρχείου", Value = false });
                fields.Add(new()
                {
                    Kind = "text", Key = "EncryptionPassword", Label = "Κωδικός κρυπτογράφησης", MaxLength = 400, Required = true, RequiredMessage = "Συμπληρώστε τον κωδικό κρυπτογράφησης.",
                    ShowIf = [new("Encrypt", true)], Hint = "Θα τον χρειαστεί ο παραλήπτης για να ανοίξει το αρχείο.",
                });
            }
        }
        else
        {
            fields.Add(new() { Kind = "warning", Key = "NoMainFile", Label = "Η αποστολή μέσω e-mail δεν είναι δυνατή, γιατί δεν έχετε καταχωρίσει ψηφιακό αρχείο στο έγγραφο." });
        }
        if (related.Count > 0)
            fields.Add(new() { Kind = "relatedFiles", Key = "RelatedFiles", Label = "Αποστολή και σχετικών εγγράφων με το μήνυμα", Documents = related, BaseSize = total, MaxSizeMb = limit });
        else if (total > 1024L * 1024 * limit)
            fields.Add(new() { Kind = "warning", Key = "TooLarge", Label = $"Το συνολικό μέγεθος των αρχείων ξεπερνά τα {limit} MB, οπότε το μήνυμα ίσως δεν παραδοθεί." });
        return fields;
    }

    /* ---------- post ---------- */

    public static void Add(RazorFields f, string html, Dictionary<string, JsonElement> v)
    {
        if (HtmlForm.Inputs(html, Reply).FirstOrDefault() is { } reply && RazorFields.Bool(v, "ReplyToCitizen")) f.Add(Reply, reply["value"] ?? "true");
        var internals = RazorFields.List<PersonValue>(v, "Groups").Count;
        if (!Has(html))
        {
            if (IsMandatory(html) && internals == 0) throw new ApiException(NoReceiver);
            return;
        }

        var dispatch = IsDispatch(html);
        var files = Attachments(html).Select(o => o.Id).ToHashSet();
        var addresses = new List<string>();
        void PickFiles(MailLine line)
        {
            if (string.IsNullOrWhiteSpace(line.Email)) return;
            addresses.Add(line.Email.Trim());
            foreach (var file in files.Where(id => line.Files is null || line.Files.Contains(id)))
                f.Add(P + "Recipient.Recipients.Attachments.FilePerEmail", $"{line.Email.Trim()}*{file}");
        }
        void Again(Row row, MailLine line)
        {
            f.Add(P + "ResendEmails.Emails.Name", row.Line.Name).Add(P + "ResendEmails.Emails.Email", row.Line.Email);
            PickFiles(new MailLine { Email = row.Line.Email, Files = line.Files });
        }

        var pending = 0;
        foreach (var s in Sources(html))
        {
            var sent = RazorFields.List<MailLine>(v, s.Box.Key);
            // Lines of the page the client did not change are found by contact and address.
            MailLine? Of(Row row) => sent.FirstOrDefault(l => l.Id == row.Line.Id && (l.Sent == true) == (row.Line.Sent == true) && (l.Email ?? "") == (row.Line.Email ?? ""));
            if (dispatch)
            {
                foreach (var row in s.Pending)
                {
                    foreach (var (key, value) in row.Dispatch) f.Add($"{s.Box.Field}.{key}", value);
                    f.Add(s.Box.Field + ".Id", row.Line.Id).Add(s.Box.Field + ".Email", row.Line.Email ?? "");
                    PickFiles(new MailLine { Email = row.Line.Email, Files = Of(row)?.Files });
                    pending++;
                }
            }
            else
            {
                foreach (var line in sent.Where(l => l.Sent != true))
                {
                    if (line.Id is not > 0) throw new ApiException("Επιλέξτε τον αποδέκτη από τις επαφές.");
                    f.Add(s.Box.Field + ".Id", line.Id).Add(s.Box.Field + ".Email", line.Email?.Trim() ?? "");
                    PickFiles(line);
                    pending++;
                }
                // The form posts those already sent among the recipients too; the server leaves them out.
                foreach (var row in s.Sent) f.Add(Contacts[0].Field + ".Id", row.Line.Id).Add(Contacts[0].Field + ".Email", row.Line.Email ?? "");
            }
            foreach (var row in s.Sent.Where(r => r.Line.CanResend == true))
                if (Of(row) is { Resend: true } again)
                {
                    Again(row, again);
                    pending++;
                }
        }
        if (IsMandatory(html) && internals + pending == 0) throw new ApiException(NoReceiver);
        if (addresses.Find(a => !Address().IsMatch(a)) is { } bad) throw new ApiException(BadAddress + bad);

        if (HtmlForm.Inputs(html, Forward).Any() && RazorFields.Bool(v, "Forward")) f.Add(Forward, true);
        if (HtmlForm.Value(html, Subject) is not { } subject) return;
        f.Add(Subject, RazorFields.Has(v, "MailSubject") ? RazorFields.Text(v, "MailSubject") : subject);
        f.Add(Body, RazorFields.Has(v, "MailBody") ? RazorFields.Text(v, "MailBody") : TextArea(html, Body) ?? "");
        var password = RazorFields.Bool(v, "Encrypt") ? RazorFields.Text(v, "EncryptionPassword")?.Trim() ?? "" : "";
        if (RazorFields.Bool(v, "Encrypt") && password.Length == 0) throw new ApiException("Συμπληρώστε τον κωδικό κρυπτογράφησης.");
        f.Add(Password, password);

        var allowed = Related(html).Where(d => d.Disabled != true).ToDictionary(d => d.Id, d => d.Files.Select(x => x.Id).ToHashSet());
        foreach (var d in RazorFields.List<RelatedFilesValue>(v, "RelatedFiles"))
        {
            if (!allowed.TryGetValue(d.Id, out var own)) continue;
            var picked = d.Files.Where(own.Contains).ToList();
            if (picked.Count > 0) f.Add(P + "RelativeDocumentWithFiles.DocumentWithFilesAsString.value", $"{d.Id}-{string.Join(",", picked)}");
        }
    }

    [GeneratedRegex(@"multiSelectListOfAttachmentsAsHtmlString\s*=\s*'((?:[^'\\]|\\.|'(?=[^;]*'\s*;))*)'\s*;")] private static partial Regex AttachmentsVar();
    [GeneratedRegex("""isDispatchMandatory\s*=\s*"True"\s*===""")] private static partial Regex MandatoryVar();
    [GeneratedRegex(@"allilografia\s*=\s*\(String\('True'\)")] private static partial Regex ForwardVar();
    [GeneratedRegex(@"^[^@\s;,]+@[^@\s;,]+\.[^@\s;,]+$")] private static partial Regex Address();
}
