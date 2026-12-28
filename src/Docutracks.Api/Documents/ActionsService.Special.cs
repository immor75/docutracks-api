using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Docutracks.Api.Documents;

/// <summary>
/// The actions whose forms hold more than fields: external recipients by e-mail, signers of a draft,
/// charge across departments, the ΚΗΜΔΗΣ preview, folders. The state of each form is read from the page the
/// classic UI draws for the user (MailForm, SignaturesForm, KimdisForm, FolderForms).
/// </summary>
public sealed partial class ActionsService
{
    public const string ContactsSource = "contacts";
    private const string Departments = "UiAssignToDifferentDepartments";
    private static readonly string[] SpecialCodes = [SignaturesForm.Code, Departments, KimdisForm.Code, FolderForms.Create, FolderForms.Personal];
    private static readonly string[] SendCodes = ["UiSend", "UiSendToChild", "UiSendToFirstLevelChild"];

    private async Task<ActionForm> SpecialForm(string code, int groupId, int id, ActionField comment, CancellationToken ct) => code switch
    {
        SignaturesForm.Code => await EditSignatures(groupId, id, ct),
        KimdisForm.Code => KimdisForm.Build(await FormPage(code, groupId, id, ct)),
        FolderForms.Create => FolderForms.CreateForm(await FormPage(code, groupId, id, ct)),
        FolderForms.Personal => await PersonalFolders(groupId, id, ct),
        _ => await AssignToDepartments(groupId, id, comment, ct),
    };

    /* ---------- charge across departments ---------- */

    private async Task<ActionForm> AssignToDepartments(int groupId, int id, ActionField comment, CancellationToken ct)
    {
        var html = await FormPage(Departments, groupId, id, ct);
        var tree = new JsonNodeValue(await OrgTree(groupId, ct));
        var charged = HtmlForm.Tags(html, "span").FirstOrDefault(s => s.Classes.Contains("charges-warning")) is { } w ? HtmlForm.Text(HtmlForm.Inner(html, w)) : "";
        var fields = new List<ActionField>
        {
            People("Assignees", "Στους χρήστες", true, tree, PickUser, "Ένας χρήστης από κάθε τμήμα που χρεώνεται.", perGroup: true),
            People("ExtraAssignees", "Συγχρέωση", true, tree, null, "Άλλοι χρήστες των ίδιων τμημάτων.", perGroup: true),
            new() { Kind = "checkbox", Key = "Urgent", Label = "Χειρισμός κατά προτεραιότητα", Value = HtmlForm.Checked(html, Classic.Params + "Kinisi.UrgentFlags") },
        };
        if (HtmlForm.Inputs(html, Classic.Params + "Kinisi.IsForAnswerFlags").Any())
            fields.Add(new() { Kind = "checkbox", Key = "ForAnswer", Label = "Χρέωση προς Απάντηση", Value = false });
        fields.Add(comment);
        return new ActionForm { Code = Departments, Title = "Χρέωση σε Τμήματα", Submit = "Χρέωση", Warnings = charged.Length > 0 ? [charged] : null, Fields = fields };
    }

    internal static RazorFields DepartmentFields(Dictionary<string, JsonElement> v)
    {
        const string P = Classic.Params;
        var main = RazorFields.List<PersonValue>(v, "Assignees").Where(p => p.UserId is not null).ToList();
        var extra = RazorFields.List<PersonValue>(v, "ExtraAssignees").Where(p => p.UserId is not null).ToList();
        if (main.Count == 0) throw new ApiException(PickUser);
        if (main.GroupBy(p => p.GroupId).Any(g => g.Count() > 1)) throw new ApiException("Επιλέξτε έναν χρήστη από κάθε τμήμα. Τους υπόλοιπους βάλτε τους στη συγχρέωση.");
        if (extra.Exists(e => main.TrueForAll(m => m.GroupId != e.GroupId))) throw new ApiException("Η συγχρέωση αφορά μόνο χρήστες των τμημάτων που χρεώνονται.");
        if (extra.Exists(e => main.Exists(m => m.UserId == e.UserId && m.GroupId == e.GroupId))) throw new ApiException("Ένας χρήστης δεν μπορεί να είναι και στη χρέωση και στη συγχρέωση του ίδιου τμήματος.");
        var f = new RazorFields();
        f.AddAll(P + "Kinisi.UserReceivers.Id", main.Select(RazorFields.UserInGroup));
        f.AddAll(P + "Kinisi.SecondaryChargeReceivers.Id", extra.Select(RazorFields.UserInGroup));
        if (RazorFields.Bool(v, "Urgent")) f.Add(P + "Kinisi.UrgentFlags", true);
        if (RazorFields.Bool(v, "ForAnswer")) f.Add(P + "Kinisi.IsForAnswerFlags", true);
        return f.Add(P + "Comment.Comment", RazorFields.Text(v, "Comment") ?? "").Add(P + "Kinisi.Kinds.Id", Classic.KinisiSend);
    }

    /* ---------- signers of a draft ---------- */

    private sealed class SignatureNow
    {
        public int IdSignatureType { get; set; }
        public int? IdOrgGroup { get; set; }
        public int? IdOrgUser { get; set; }
    }

    private async Task<string> SignaturesPage(int groupId, int id, CancellationToken ct)
    {
        var html = await classic.GetPage(classic.Url("Document", groupId, $"{SignaturesForm.Code}/{id}"), ct);
        return html.Contains("edit-signatures-form", StringComparison.Ordinal) ? html : throw new ApiException(ClassicClient.ErrorMessage(html) ?? "Η επεξεργασία υπογραφών δεν είναι διαθέσιμη.");
    }

    private async Task<ActionForm> EditSignatures(int groupId, int id, CancellationToken ct)
    {
        var html = await SignaturesPage(groupId, id, ct);
        var now = await db.Query<SignatureNow>("SELECT IdSignatureType, IdOrgGroup, IdOrgUser FROM Document.Signature WHERE IdDocument = @id ORDER BY IdSignature", new { id }, ct);
        var tree = await OrgTree(await RootGroup(ct), ct);
        var groups = GroupsOnly(tree);
        // As in the registration form: groups that sign documents, not the protocol, not directories (kinds 1 and 6).
        var signing = (await db.Query<GroupId>(
            "SELECT IdOrgGroup AS Id FROM Organization.OrgGroup WHERE IsActive = 1 AND (SignsDocuments = 1 OR IdOrgGroup = @groupId) AND ISNULL(IdOrgGroupKind, 0) NOT IN (1, 6)",
            new { groupId }, ct)).Select(g => g.Id).ToList();

        ActionField Signers(string key, string label, int type, bool users, bool disabled, string? hint)
        {
            var people = now.Where(s => s.IdSignatureType == type && s.IdOrgGroup is not null)
                .Select(s => new PersonValue { UserId = users ? s.IdOrgUser : null, GroupId = s.IdOrgGroup!.Value })
                .Where(p => !users || p.UserId is not null).DistinctBy(p => (p.UserId, p.GroupId)).ToList();
            var locked = SignaturesForm.Locked(html, key);
            var fixedOnes = people.Where(p => locked.Contains(users ? p.UserId!.Value : p.GroupId)).ToList();
            return new()
            {
                Kind = "people", Key = key, Label = label, Pick = users ? "users" : "groups", PerGroup = users ? true : null, Tree = users ? new JsonNodeValue(tree.DeepClone()) : groups, AllowedGroups = users ? null : signing,
                Multi = key != SignaturesForm.Finals || !SignaturesForm.SingleFinal(html), Value = people, Locked = fixedOnes.Count > 0 ? fixedOnes : null, Disabled = disabled ? true : null, Hint = hint,
                Required = key == SignaturesForm.Finals ? true : null, RequiredMessage = key == SignaturesForm.Finals ? "Δεν έχει επιλεγεί τελικός υπογράφων." : null,
            };
        }

        var finalsFixed = SignaturesForm.FinalsFixed(html);
        var fields = new List<ActionField>
        {
            new() { Kind = "hidden", Key = "LastUpdatedAt", Value = HtmlForm.Value(html, "lastUpdatedAt") },
            Signers(SignaturesForm.Finals, "Τελικοί υπογράφοντες (εσωτερικοί)", Classic.SignatureFinal, false, finalsFixed,
                finalsFixed ? "Ο τελικός υπογράφων δεν αλλάζει πια, γιατί έχει υπογράψει ή είναι ο επόμενος στη σειρά." : null),
            new() { Kind = "comment", Key = "ExternalSigners", Label = "Τελικοί υπογράφοντες (εξωτερικοί)", MaxLength = 1000, Value = SignaturesForm.ExternalSigners(html) },
        };
        if (SignaturesForm.HasRatifiers(html)) fields.Add(Signers(SignaturesForm.Ratifiers, "Υπογραφή εγκρίνοντος", Classic.SignatureRatifier, false, false, null));
        fields.Add(Signers(SignaturesForm.Cosigners, "Προσυπογράφοντες", Classic.SignatureEndorsement, false, SignaturesForm.CosignersFixed(html), "Οι ενδιάμεσες υπηρεσίες προστίθενται αυτόματα από την ιεραρχία."));
        fields.Add(Signers(SignaturesForm.Authors, "Συντάκτες με υπογραφή", Classic.SignatureAuthor, true, SignaturesForm.AuthorsFixed(html), null));
        fields.Add(new() { Kind = "chain", Key = "Chain", Label = "Σειρά υπογραφών", From = new ChainFrom(SignaturesForm.Finals, SignaturesForm.Cosigners, SignaturesForm.Authors, SignaturesForm.Ratifiers) });
        return new ActionForm
        {
            Code = SignaturesForm.Code, Title = "Επεξεργασία Υπογραφών", Submit = "Αποθήκευση", Fields = fields,
            Message = "Αλλάξτε όσους δεν έχουν υπογράψει ακόμη. Όσοι έχουν υπογράψει, ή είναι οι επόμενοι στη σειρά, μένουν όπως είναι.",
        };
    }

    private sealed class GroupId
    {
        public int Id { get; set; }
    }

    /* ---------- personal folders ---------- */

    private async Task<ActionForm> PersonalFolders(int groupId, int id, CancellationToken ct)
    {
        var html = await FormPage(FolderForms.Personal, groupId, id, ct);
        var size = FolderForms.PageSize(html);
        var roots = new List<FolderNode>();
        foreach (var (type, label) in FolderForms.Trees)
        {
            var nodes = FolderForms.Tree(html, type);
            for (var page = 2; size > 0 && page <= Math.Min(FolderForms.Pages(html, type), 50); page++)
            {
                var more = await classic.PostRead(classic.Page("PersonalFoldersModuleHelper/GetTreeViewPage"), new Dictionary<string, List<string>>
                {
                    ["startRow"] = [((page - 1) * size + 1).ToString(CultureInfo.InvariantCulture)], ["endRow"] = [(page * size).ToString(CultureInfo.InvariantCulture)], ["type"] = [type],
                }, classic.Url("Document", groupId, $"UiViewDoc/{id}"), ct);
                nodes.AddRange(FolderForms.Nodes(more));
            }
            if (nodes.Count > 0) roots.Add(new FolderNode { Name = label, Children = nodes });
        }
        return new ActionForm
        {
            Code = FolderForms.Personal, Title = "Προσθήκη σε Προσωπικό Φάκελο", Submit = roots.Count > 0 ? "Προσθήκη" : "",
            Warnings = roots.Count > 0 ? null : ["Δεν υπάρχουν προσωπικοί φάκελοι. Δημιουργήστε πρώτα έναν στους Προσωπικούς Φακέλους."],
            Fields = roots.Count == 0 ? [] : [new() { Kind = "folderTree", Key = "Folders", Label = "Φάκελοι", Required = true, RequiredMessage = "Επιλέξτε τουλάχιστον έναν φάκελο.", Folders = roots }],
        };
    }

    private async Task<ActionResult> AddToFolders(int groupId, int id, Dictionary<string, JsonElement> v, CancellationToken ct)
    {
        var folders = RazorFields.Ints(v, "Folders").Distinct().ToList();
        if (folders.Count == 0) throw new ApiException("Επιλέξτε τουλάχιστον έναν φάκελο.");
        var text = await classic.PostRead(classic.Page("PersonalFoldersModuleHelper/AddDocumentToFolders"), new Dictionary<string, List<string>>
        {
            ["folderIds"] = [string.Join(",", folders)], ["documentId"] = [id.ToString(CultureInfo.InvariantCulture)],
        }, classic.Url("Document", groupId, $"UiViewDoc/{id}"), ct);
        var answer = HtmlForm.Json(text) ?? throw new ApiException("Το Docutracks δεν απάντησε όπως αναμενόταν.");
        if (answer["Result"]?.GetValue<string>() == "SUCCESS") return new ActionResult { DocumentId = id, Success = true };
        var failed = (answer["FailedIds"]?.GetValue<string>() ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Length;
        return new ActionResult
        {
            DocumentId = id, Success = false,
            Message = failed > 0 && failed < folders.Count
                ? $"Το έγγραφο δεν προστέθηκε σε {failed} από τους {folders.Count} φακέλους. Πιθανόν δεν έχετε δικαίωμα ή υπάρχει ήδη εκεί."
                : "Το έγγραφο δεν προστέθηκε στον φάκελο. Πιθανόν δεν έχετε δικαίωμα ή υπάρχει ήδη εκεί.",
        };
    }

    /* ---------- run ---------- */

    private async Task<ActionResult> RunSpecial(string code, int groupId, int id, Dictionary<string, JsonElement> v, CancellationToken ct)
    {
        if (code == FolderForms.Personal) return await AddToFolders(groupId, id, v, ct);
        ClassicWriter.Outcome r;
        if (code == FolderForms.Create)
            r = await writer.CreateFolder(groupId, id, FolderForms.CreateFields(await FormPage(code, groupId, id, ct), v), ct);
        else if (code == SignaturesForm.Code)
        {
            var html = await SignaturesPage(groupId, id, ct);
            if (SignaturesForm.Missing(html, v) is { } missing) throw new ApiException(missing);
            r = await writer.EditSignatures(groupId, id, SignaturesForm.Fields(html, groupId, id, v), SignaturesForm.OnlyFinals(html), ct);
        }
        else if (code == KimdisForm.Code)
        {
            // Checked again just before sending: the act may have been sent meanwhile, or may have new errors.
            if (!KimdisForm.CanSend(await FormPage(code, groupId, id, ct))) throw new ApiException("Το έγγραφο δεν μπορεί να σταλεί στο ΚΗΜΔΗΣ. Ανοίξτε ξανά τη φόρμα για να δείτε τον λόγο.");
            r = await writer.Action(groupId, id, code, new RazorFields(), ct);
        }
        else r = await writer.Action(groupId, id, code, DepartmentFields(v), ct);
        return new ActionResult { DocumentId = id, Success = r.Success, Message = r.Message };
    }

    /* ---------- lookups ---------- */

    /// <summary>Active contacts the group may use, with their addresses (ContactController.QuickSearchContacts).</summary>
    private async Task<List<LookupItem>> Contacts(int groupId, string term, CancellationToken ct)
    {
        if (term.Length < 2) return [];
        var text = await classic.GetPage(classic.Page($"Contact/QuickSearchContacts?currentGroupId={groupId}&searchTerm={Uri.EscapeDataString(term)}"), ct);
        return ContactItems(HtmlForm.Json(text));
    }

    internal static List<LookupItem> ContactItems(JsonNode? json) =>
        (json as JsonArray ?? []).OfType<JsonObject>().Select(c =>
        {
            string Get(string key) => c[key]?.GetValue<string>() ?? "";
            var emails = (c["emails"] as JsonArray ?? []).Select(e => e?.GetValue<string>() ?? "").Prepend(Get("defaultEmail")).Where(e => e.Trim().Length > 0).Distinct().ToList();
            return new LookupItem { Id = int.TryParse(Get("id"), out var id) ? id : 0, Label = Get("value") is { Length: > 0 } name ? name : Get("text"), Emails = emails };
        }).Where(c => c.Id > 0).ToList();

    /// <summary>Options that depend on another field of the folder form.</summary>
    private async Task<List<LookupItem>> FolderOptions(string source, int parent, CancellationToken ct)
    {
        if (parent <= 0) return [];
        const string helper = "FoldersModuleHelper/";
        var id = parent.ToString(CultureInfo.InvariantCulture);
        var (json, label) = source switch
        {
            FolderForms.Kinds => (await classic.PostRead(classic.Page(helper + "GetDocumentKindsByFolderTypeInstanceId"), new Dictionary<string, List<string>> { ["folderTypeInstanceId"] = [id] }, null, ct), "Title"),
            FolderForms.Owners => (await classic.GetPage(classic.Page($"{helper}GetGroupsByFolderTypeInstanceId?folderTypeInstanceId={id}"), ct), "DisplayName"),
            FolderForms.Roles => (await classic.GetPage(classic.Page($"{helper}GetContactRolesByFolderTypeInstanceId?folderTypeInstanceId={id}"), ct), "ContactRole"),
            _ => (await classic.GetPage(classic.Page($"{helper}GetUsersByGroupId?groupId={id}"), ct), "DisplayName"),
        };
        return (HtmlForm.Json(json) as JsonArray ?? throw new ApiException("Το Docutracks δεν απάντησε όπως αναμενόταν.")).OfType<JsonObject>()
            .Select(o => new LookupItem { Id = o["Id"]?.GetValue<int>() ?? 0, Label = o[label]?.ToString() ?? "" }).Where(o => o.Id > 0).ToList();
    }
}
