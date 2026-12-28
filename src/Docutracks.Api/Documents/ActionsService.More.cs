using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Docutracks.Api.Documents;

/// <summary>
/// The actions of UIViewDoc after the first three waves: drafts, opinion, approval, tasks, protocol,
/// files, publication. Texts and fields from UiActions/UiViewDoc/{code}.cshtml of test_2.6.0.
/// </summary>
public sealed partial class ActionsService
{
    private static readonly string[] MoreCodes =
    [
        "UiSendToSign", "UiUnSign", "UiGrabSxedio", "UiConvertSxedio", "UiConvertSxedioAndUploadFile", "UiAssignSxedio",
        "UiAssignForConsult", "UiRegisterConsult", "UiSendForApproval", "UiTaskAssignment", "UiValidateTaskAssignment",
        "UiForwardMainProtocol", "UiForwardForProcessing", "UiCreateExactCopy", "UiSignatureVerifiersNotification", "UiAddDoc",
        "UiInvertDocument", "UiRestoreDocument", "UiAdminInitialize",
        "UiDiavgeiaPublish", "UiDiavgeiaEdit", "UiKimdisPublish", "UiNationalPrintHousePublish",
    ];

    private const string PickUser = "Επιλέξτε χρήστη.", PickReceiver = "Παρακαλώ επιλέξτε τουλάχιστον έναν αποδέκτη.";
    private const string PickFile = "Επιλέξτε αρχείο.", PickSigned = "Επιλέξτε το υπογεγραμμένο σχέδιο.";
    private const string NoFuture = "Η ημερομηνία δεν μπορεί να είναι μελλοντική.";

    private static ActionField People(string key, string label, bool multi, JsonNodeValue tree, string? required = null, string? hint = null, string pick = "users", bool perGroup = false) => new()
    {
        Kind = "people", Key = key, Label = label, Pick = pick, Multi = multi, Tree = tree, PerGroup = perGroup ? true : null,
        Required = required is null ? null : true, RequiredMessage = required, Hint = hint,
    };

    private async Task<ActionField> OneFile(string label, string? required, CancellationToken ct, AcceptCondition? acceptIf = null) => new()
    {
        Kind = "files", Key = "File", Label = label, Multi = false, Required = required is null ? null : true, RequiredMessage = required,
        AcceptIf = acceptIf, MaxSizeMb = await settings.Int("MaxUploadFileSizeInMb", 50, ct),
    };

    private async Task<ActionForm> MoreForm(string code, int groupId, List<int> ids, ViewService.CopyRow copy, int type,
        Func<bool, string?, string?, ActionField> comment, CancellationToken ct)
    {
        var id = ids[0];
        ActionForm Form(string title, string submit, string? message, params ActionField[] fields) =>
            new() { Code = code, Title = title, Submit = submit, Message = message, Fields = [.. fields] };
        ActionField Comment(string? value = null) => comment(false, null, value);

        switch (code)
        {
            case "UiSendToSign":
            {
                if (ids.Count > 1) return Form("Αποστολή προς Υπογραφή", "Αποστολή προς Υπογραφή", "Κάθε σχέδιο θα σταλεί στον επόμενο υπόχρεο υπογραφής.");
                var doc = await mobile.Get(id, groupId, ct);
                List<InfoItem> next = [];
                if (doc.NextUserToSign is { } user) next.Add(new("Όνομα", user));
                if (doc.NextGroupToSign is { } group) next.Add(new("Υπηρεσία", group));
                return Form("Αποστολή προς Υπογραφή", "Αποστολή προς Υπογραφή", "Το σχέδιο θα σταλεί στον επόμενο υπόχρεο υπογραφής.",
                    next.Count == 0 ? [] : [new() { Kind = "info", Key = "Info", Label = "Επόμενος υπογράφων", Items = next }]);
            }
            case "UiUnSign":
                return Form("Αναίρεση Υπογραφής", "Αναίρεση Υπογραφής", "Η υπογραφή σας έχει ήδη καταχωριστεί. Θέλετε να την αναιρέσετε;");
            case "UiGrabSxedio":
                return Form("Ανάληψη υποχρέωσης υπογραφής", "Συνέχεια",
                    "Είστε σίγουρος πως επιθυμείτε να αναλάβετε την υποχρέωση υπογραφής για αυτό το σχέδιο;");
            case "UiConvertSxedio":
                return Form("Μετατροπή Σχεδίου σε Εξερχόμενο", "Μετατροπή",
                    "Ελέγξτε την ορθότητα του σχεδίου πριν προχωρήσετε στη μετατροπή του σε εξερχόμενο. Είστε σίγουρος πως επιθυμείτε να συνεχίσετε;");
            case "UiConvertSxedioAndUploadFile":
                return Form("Μετατροπή Σχεδίου σε Εξερχόμενο", "Μετατροπή",
                    "Ελέγξτε την ορθότητα του σχεδίου πριν προχωρήσετε στη μετατροπή του σε εξερχόμενο. Επισυνάψτε το σχέδιο με τις φυσικές υπογραφές.",
                    await OneFile("Υπογεγραμμένο Σχέδιο", PickSigned, ct));
            case "UiAssignSxedio":
            {
                var creator = await db.Scalar<string>(
                    "SELECT NULLIF(LTRIM(RTRIM(ISNULL(u.Surname, '') + ' ' + ISNULL(u.Name, ''))), '') FROM Document.Document d INNER JOIN Organization.OrgUser u ON u.IdOrgUser = d.IdCreatedByUser WHERE d.IdDocument = @id",
                    new { id }, ct);
                return Form("Ανάθεση Σχεδίου", "Ανάθεση",
                    (creator is null ? "" : $"Το σχέδιο είναι καταχωρισμένο από τον χρήστη {creator}. ") + "Επιλέξτε ποιος θα το διεκπεραιώσει.",
                    People("Assignee", "Στον χρήστη", false, Cut(await OrgTree(groupId, ct), 0), PickUser,
                        "Το σχέδιο θα αρχειοθετηθεί. Αν έχει τελική υπογραφή, δημιουργείται νέο εξερχόμενο με καταχωριστή τον χρήστη που επιλέγετε, αλλιώς νέο σχέδιο."));
            }

            case "UiAssignForConsult":
            {
                var tree = WithUsers(Cut(await OrgTree(groupId, ct), 0).Node!, await UsersInRole(Classic.RoleConsultor, groupId, ct));
                return Form("Χρέωση για Γνώμη", "Χρέωση", null,
                    People("Assignee", "Στον χρήστη", false, tree, PickUser), People("ExtraAssignees", "Συγχρέωση", true, tree), Comment());
            }
            case "UiRegisterConsult":
                return await RegisterConsult(id, groupId, Comment, ct);
            case "UiSendForApproval":
                return Form("Αποστολή για έγκριση", "Αποστολή για έγκριση", null,
                    People("Users", "Χρήστες που εγκρίνουν", true,
                        WithUsers(await OrgTree(await RootGroup(ct), ct), await UsersInRole(Classic.RoleSanctioner, null, ct)), PickReceiver,
                        "Εμφανίζονται μόνο χρήστες με δικαίωμα έγκρισης."),
                    Comment());
            case "UiTaskAssignment":
                return Form("Ανάθεση εργασίας", "Ανάθεση εργασίας", null,
                    People("Users", "Χρήστες", true, new JsonNodeValue(await OrgTree(groupId, ct)), PickReceiver), Comment());
            case "UiValidateTaskAssignment":
                return Form("Επιβεβαίωση Αναθέσεων Εργασίας", "Επιβεβαίωση", "Θα επιβεβαιωθούν όλες οι αναθέσεις εργασίας που υπάρχουν στο έγγραφο.", Comment());

            case "UiForwardMainProtocol":
            case "UiForwardForProcessing":
            {
                var text = await settings.Text("ForwardMainProtocolActionComment", "", ct);
                var max = await settings.Int("MaxCommentLength", 1000, ct);
                if (text.Length > max) text = text[..max];
                if (code == "UiForwardForProcessing")
                    return Form("Προώθηση προς διεκπεραίωση", "Προώθηση", "Το έγγραφο θα προωθηθεί για διεκπεραίωση.", Comment(text));
                // FORWARD_TO_MAIN_PROTOCOL_ID, shown only with the setting on.
                var again = copy.Status == 17 && await settings.Bool("EnableStatusForForwardToMainProtocol", false, ct);
                return new ActionForm
                {
                    Code = code, Title = "Προώθηση στο Κεντρικό Πρωτόκολλο", Submit = "Προώθηση", Message = "Το έγγραφο θα προωθηθεί στο Κεντρικό Πρωτόκολλο.",
                    Warnings = again ? ["Η ενέργεια έχει ήδη εκτελεστεί."] : null, Fields = [Comment(text)],
                };
            }
            case "UiCreateExactCopy":
                return Form("Δημιουργία Ακριβούς Αντιγράφου", "Δημιουργία Ακριβούς Αντιγράφου",
                    $"Η ενέργεια θα δημιουργήσει ακριβές αντίγραφο του εγγράφου με τίτλο: {await db.Scalar<string>("SELECT Title FROM Document.Document WHERE IdDocument = @id", new { id }, ct)}");
            case "UiSignatureVerifiersNotification":
                return Form("Ειδοποίηση Ακριβούς Αντιγράφου", "Αποστολή ειδοποίησης",
                    "Θα σταλεί ειδοποίηση στους χρήστες με ρόλο «Δημιουργός Ακριβούς Αντιγράφου».");
            case "UiAddDoc":
            {
                // SignedByExternal && SignedByAuthorsAndCoSigners: the file can complete the external signatures, as a PDF.
                var external = type == DocumentType.Draft && (await mobile.Get(id, groupId, ct)).SignedByExternal && await db.Scalar<int>(
                    "SELECT COUNT(1) FROM Document.Signature WHERE IdDocument = @id AND IdSignatureType <> 1 AND HasSigned = 0 AND ISNULL(IsSkipped, 0) = 0 AND IdRegisteredBy IS NULL",
                    new { id }, ct) == 0;
                var file = await OneFile("Κυρίως έγγραφο σε ψηφιακή μορφή", PickFile, ct,
                    external ? new AcceptCondition("ExternallySigned", true, ".pdf", PdfRequired) : null);
                return Form("Ενσωμάτωση Ψηφιακού Αρχείου", "Αποθήκευση", null,
                    external
                        ? [file, new() { Kind = "checkbox", Key = "ExternallySigned", Label = "Έχει ολοκληρωθεί η διαδικασία συλλογής εξωτερικών υπογραφών", Value = false }]
                        : [file]);
            }
            case "UiInvertDocument":
                if (type != DocumentType.Incoming)
                    return new ActionForm
                    {
                        Code = code, Title = "Αντιστροφή τύπου εγγράφου", Submit = "Αντιστροφή τύπου εγγράφου",
                        Warnings = ["Το έγγραφο που επιλέξατε είναι εξερχόμενο. Είστε σίγουρος ότι θέλετε να μετατραπεί σε εισερχόμενο;"],
                        Fields =
                        [
                            new()
                            {
                                Kind = "search", Key = "Sender", Label = "Αποστολέας", Source = ContactsSource, Required = true, RequiredMessage = PickSender,
                                Hint = "Αναζήτηση στις επαφές, από 2 χαρακτήρες.",
                            },
                        ],
                    };
                return new ActionForm
                {
                    Code = code, Title = "Αντιστροφή τύπου εγγράφου", Submit = "Αντιστροφή τύπου εγγράφου",
                    Warnings = ["Το έγγραφο που επιλέξατε είναι εισερχόμενο. Είστε σίγουρος ότι θέλετε να μετατραπεί σε εξερχόμενο;"],
                    Fields =
                    [
                        new()
                        {
                            Kind = "people", Key = "CreatedForGroup", Label = "Εκδούσα Υπηρεσιακή Μονάδα", Pick = "groups", Multi = false,
                            Required = true, RequiredMessage = PickGroup, Tree = GroupsOnly(await OrgTree(await RootGroup(ct), ct)),
                            Value = await IssuingGroup(id, ct),
                        },
                    ],
                };
            case "UiRestoreDocument":
                return Form("Επαναφορά Εγγράφου", "Επαναφορά", "Είστε σίγουρος/η ότι θέλετε να επαναφέρετε το συγκεκριμένο έγγραφο στον κατάλογο;");
            case "UiAdminInitialize":
                return new ActionForm
                {
                    Code = code, Title = "Αρχικοποίηση", Submit = "Αρχικοποίηση", Danger = true,
                    Message = "Προσοχή. Μετά την ολοκλήρωση αυτής της ενέργειας, τα ψηφιακά αρχεία θα διαγραφούν οριστικά από το έγγραφο.",
                };

            case "UiDiavgeiaPublish":
            {
                if (ids.Count == 1 && await PublishedByKimdis(id, ct))
                {
                    if (await PendingAdam(id, ct) is { } adam)
                        return new ActionForm
                        {
                            Code = code, Title = "Δημοσίευση σε ΔΙΑΥΓΕΙΑ", Submit = "",
                            Classic = $"Η πράξη στάλθηκε στο ΚΗΜΔΗΣ (ΑΔΑΜ {adam}) για ανάρτηση και στη ΔΙΑΥΓΕΙΑ. Ο ΑΔΑ θα συμπληρωθεί αυτόματα μόλις την αναρτήσει το ΚΗΜΔΗΣ, οπότε δεν χρειάζεται να τον συμπληρώσετε εδώ.",
                        };
                    return Form("Δημοσίευση σε ΔΙΑΥΓΕΙΑ", "Αποθήκευση",
                        "Το έγγραφο έχει ήδη αναρτηθεί στο ΚΗΜΔΗΣ, το οποίο το αναρτά αυτόματα στη ΔΙΑΥΓΕΙΑ. Συμπληρώστε τον ΑΔΑ και την ημερομηνία ανάρτησης.",
                        new() { Kind = "text", Key = "Code", Label = "ΑΔΑ", Required = true, MaxLength = 50, Value = (await Codes(id, ct)).Ada },
                        new() { Kind = "date", Key = "Date", Label = "Ημ. Δημοσίευσης", Required = true, NotFuture = true });
                }
                var attachments = ids.Count == 1 && (await view.Files(id, false, ct)).Any(f => f.Role == "attachment");
                return Form("Δημοσίευση σε ΔΙΑΥΓΕΙΑ", "Δημοσίευση", "Πρόκειται να γίνει ανάρτηση της απόφασης στη ΔΙΑΥΓΕΙΑ.",
                    attachments
                        ? [new() { Kind = "checkbox", Key = "Attachments", Label = "Να δημοσιευτούν και τα επισυναπτόμενα αρχεία", Value = await settings.Bool("SelectedPublishAttachmentsCheckbox", false, ct) }]
                        : []);
            }
            case "UiDiavgeiaEdit":
                return await Publication(code, "Στοιχεία ΔΙΑΥΓΕΙΑ", id, type, Classic.SiteDiavgeia,
                    new() { Kind = "text", Key = "Code", Label = "ΑΔΑ", MaxLength = 50, Value = (await Codes(id, ct)).Ada }, false, ct);
            case "UiKimdisPublish":
                return await Publication(code, "Δημοσίευση σε ΚΗΜΔΗΣ", id, type, Classic.SiteKimdis,
                    new() { Kind = "text", Key = "Code", Label = "ΑΔΑΜ", MaxLength = 50, Value = (await Codes(id, ct)).Adam, RequiredIf = Published }, true, ct);
            case "UiNationalPrintHousePublish":
            {
                var form = await Publication(code, "Δημοσίευση σε Εθνικό Τυπογραφείο", id, type, Classic.SiteNationalPrintHouse,
                    new()
                    {
                        Kind = "text", Key = "Code", Label = "Τεύχος, αριθμός και έτος ΦΕΚ", MaxLength = 200, Value = (await Codes(id, ct)).Fek,
                        Hint = "Συμπληρώστε ολόκληρη την αναφορά όπως εμφανίζεται επίσημα, π.χ. Β 4652/2025.",
                    }, false, ct);
                if (await settings.Bool("IsAllowedToChangeMainFileInNationalPrintHousePublish", false, ct))
                    form.Fields.Add(await OneFile("Κυρίως έγγραφο σε ψηφιακή μορφή", null, ct));
                return form;
            }
        }
        throw ApiException.BadRequest("Άγνωστη ενέργεια.");
    }

    private const string PdfRequired = "Για ολοκλήρωση των εξωτερικών υπογραφών απαιτείται αρχείο Pdf";
    private const string PickSender = "Επιλέξτε αποστολέα.";
    private const string PickGroup = "Επιλέξτε υπηρεσιακή μονάδα.";

    /* ---------- opinion ---------- */

    private sealed class ConsultorRow
    {
        public string? Name { get; set; }
        public bool IsMainConsultor { get; set; }
    }

    private sealed class DecisionRow
    {
        public int Id { get; set; }
        public int DecisionEnum { get; set; }
        public string? Comment { get; set; }
    }

    private sealed class ConsultFileRow
    {
        public int IdSingleFile { get; set; }
        public string? FileName { get; set; }
        public string? Extention { get; set; }
        public long? ByteSize { get; set; }
    }

    private async Task<ActionForm> RegisterConsult(int id, int groupId, Func<string?, ActionField> comment, CancellationToken ct)
    {
        var people = await db.Query<ConsultorRow>(
            """
            SELECT NULLIF(LTRIM(RTRIM(ISNULL(u.Surname, '') + ' ' + ISNULL(u.Name, ''))), '') AS Name, c.IsMainConsultor
              FROM Document.DocumentGroupConsultor c INNER JOIN Organization.OrgUser u ON u.IdOrgUser = c.IdOrgUser
             WHERE c.IdDocument = @id AND c.IdOrgGroup = @groupId
             ORDER BY c.Id
            """, new { id, groupId }, ct);
        var now = await db.First<DecisionRow>(
            "SELECT TOP 1 Id, DecisionEnum, Comment FROM Document.DocumentGroupConsultDecision WHERE IdDocument = @id AND IdOrgGroup = @groupId ORDER BY Id",
            new { id, groupId }, ct);
        var files = now is null ? [] : await db.Query<ConsultFileRow>(
            """
            SELECT sf.IdSingleFile, sf.FileName, sf.Extention, sf.ByteSize
              FROM Document.DocumentConsultFile cf INNER JOIN Document.SingleFile sf ON sf.IdSingleFile = cf.IdSingleFile
             WHERE cf.IdDocumentConsultDecision = @decision ORDER BY cf.Id
            """, new { decision = now.Id }, ct);
        string Names(bool main) => string.Join(", ", people.Where(p => p.IsMainConsultor == main && p.Name is not null).Select(p => p.Name)) is { Length: > 0 } s ? s : "-";
        return new ActionForm
        {
            Code = "UiRegisterConsult", Title = "Καταγραφή Γνώμης", Submit = "Καταχώριση",
            Fields =
            [
                new() { Kind = "info", Key = "Info", Label = "Χρεωμένοι για γνώμη", Items = [new("Χρεώθηκε", Names(true)), new("Συγχρέωση", Names(false))] },
                new()
                {
                    Kind = "radio", Key = "Decision", Label = "Γνώμη", Required = true, RequiredMessage = "Επιλέξτε γνώμη.", Value = now?.DecisionEnum,
                    // ConsultGroupDecisionEnum
                    Options = [new() { Id = 0, Label = "Εγκρίνεται" }, new() { Id = 1, Label = "Εγκρίνεται με επισημάνσεις" }, new() { Id = 2, Label = "Επιστρέφεται" }],
                },
                comment(now?.Comment),
                new()
                {
                    Kind = "files", Key = "Files", Label = "Συνημμένα", Multi = true, MaxSizeMb = await settings.Int("MaxUploadFileSizeInMb", 50, ct),
                    Value = files.Select(f => new UploadedFile
                    {
                        FileId = f.IdSingleFile, Name = f.FileName ?? $"Αρχείο {f.IdSingleFile}", Size = f.ByteSize ?? 0,
                        IsPdf = string.Equals((f.Extention ?? Path.GetExtension(f.FileName) ?? "").TrimStart('.'), "pdf", StringComparison.OrdinalIgnoreCase),
                    }).ToList(),
                },
            ],
        };
    }

    /* ---------- publication ---------- */

    private sealed class CodesRow
    {
        public string? Ada { get; set; }
        public string? Adam { get; set; }
        public string? Fek { get; set; }
        public string? DiavgeiaId { get; set; }
    }

    private sealed class PublishRow
    {
        public bool IsPublished { get; set; }
        public DateTime? PublishDate { get; set; }
    }

    /// <summary>ΑΔΑ (of the decision, or of the circular), ΑΔΑΜ and ΦΕΚ.</summary>
    private async Task<CodesRow> Codes(int id, CancellationToken ct) =>
        await db.First<CodesRow>(
            """
            SELECT COALESCE(dec.Ada, (SELECT TOP 1 e.Ada FROM Document.Egkyklio e WHERE e.IdDocument = d.IdDocument ORDER BY e.IdEgkyklio)) AS Ada,
                   dec.Adam, dec.Fek, dec.DiavgeiaId
              FROM Document.Document d
              OUTER APPLY (SELECT TOP 1 x.Ada, x.Adam, x.Fek, k.DiavgeiaId FROM Document.Decision x
                             LEFT JOIN Document.DecisionKind k ON k.IdDecisionKind = x.IdDecisionKind
                            WHERE x.IdDocument = d.IdDocument ORDER BY x.IdDecision) dec
             WHERE d.IdDocument = @id
            """, new { id }, ct) ?? new CodesRow();

    /// <summary>DocumentUtil.RequiresKimdisAndDiavgeiaPublish: ΚΗΜΔΗΣ publishes the document to ΔΙΑΥΓΕΙΑ itself.</summary>
    private async Task<bool> PublishedByKimdis(int id, CancellationToken ct)
    {
        var codes = await Codes(id, ct);
        if (string.IsNullOrWhiteSpace(codes.Adam) && await db.Scalar<int>(
                "SELECT COUNT(1) FROM Document.DocumentPublish WHERE IdDocument = @id AND IdPublishSite = @site", new { id, site = Classic.SiteKimdis }, ct) == 0)
            return false;
        var kinds = (await settings.List("KimdisManualDiavgeiaPublishDecisionKindDiavgeiaIds", ct)).Select(k => k.Trim()).Where(k => k.Length > 0).ToList();
        return kinds.Count == 0 || (codes.DiavgeiaId?.Trim() is { Length: > 0 } kind && kinds.Contains(kind, StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>
    /// KimdisService.IsDiavgeiaPendingViaKimdis: the ΑΔΑΜ of an act sent to ΚΗΜΔΗΣ for ΔΙΑΥΓΕΙΑ too, whose ΑΔΑ has
    /// not come back yet. Databases before the ΚΗΜΔΗΣ API have no such table.
    /// </summary>
    private async Task<string?> PendingAdam(int id, CancellationToken ct) =>
        await db.Scalar<string>(
            """
            IF OBJECT_ID('Document.KimdisSubmission') IS NULL SELECT CAST(NULL AS nvarchar(50))
            ELSE SELECT x.Adam FROM (SELECT TOP 1 * FROM Document.KimdisSubmission
                                      WHERE IdDocument = @id AND ISNULL(Adam, '') <> '' ORDER BY CreatedDate DESC) x
                  WHERE x.DiavgeiaRequested = 1 AND ISNULL(x.Ada, '') = '' AND ISNULL(x.DiavgeiaError, '') = ''
            """, new { id }, ct) is { Length: > 0 } adam && string.IsNullOrWhiteSpace((await Codes(id, ct)).Ada) ? adam : null;

    private static readonly FieldCondition Published = new("Status", 1);

    /// <summary>Code, status and date of a publication; `strict`: the date is required when published and not in the future.</summary>
    private async Task<ActionForm> Publication(string code, string title, int id, int type, int site, ActionField number, bool strict, CancellationToken ct)
    {
        var form = new ActionForm { Code = code, Title = title, Submit = "Αποθήκευση", Fields = [number] };
        // The views show the status only for documents the organisation issues.
        if (type is DocumentType.Incoming or DocumentType.Supporting) return form;
        var now = await db.First<PublishRow>(
            "SELECT TOP 1 IsPublished, PublishDate FROM Document.DocumentPublish WHERE IdDocument = @id AND IdPublishSite = @site ORDER BY IdDocumentPublish",
            new { id, site }, ct);
        var draft = type == DocumentType.Draft;
        List<SelectOption> options = [new() { Id = 0, Label = "Υποχρέωση Δημοσίευσης" }];
        if (!draft) options.Add(new() { Id = 1, Label = "Δημοσιεύτηκε" });
        int? status = strict && !draft ? 1 : now is null ? null : now.IsPublished && !draft ? 1 : 0;
        form.Fields.Add(new() { Kind = "select", Key = "Status", Label = "Κατάσταση δημοσίευσης", Options = options, Value = status });
        form.Fields.Add(new()
        {
            Kind = "date", Key = "Date", Label = "Ημ. Δημοσίευσης", Value = now?.PublishDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            RequiredIf = strict ? Published : null, NotFuture = strict ? true : null,
        });
        return form;
    }

    /* ---------- organisation ---------- */

    private sealed class MemberRow
    {
        public int IdOrgUser { get; set; }
        public int IdOrgGroup { get; set; }
    }

    private async Task<HashSet<(int User, int Group)>> UsersInRole(int role, int? groupId, CancellationToken ct) =>
        (await db.Query<MemberRow>(
            """
            SELECT DISTINCT r.IdOrgUser, r.IdOrgGroup FROM Organization.UserRoleGroupRelationship r
             INNER JOIN Organization.OrgUser u ON u.IdOrgUser = r.IdOrgUser
             WHERE r.IdOrgRole = @role AND u.IsActive = 1 AND (@groupId IS NULL OR r.IdOrgGroup = @groupId)
            """, new { role, groupId }, ct)).Select(m => (m.IdOrgUser, m.IdOrgGroup)).ToHashSet();

    /// <summary>The tree with only these users, and only the groups that lead to them.</summary>
    internal static JsonNodeValue WithUsers(JsonNode tree, HashSet<(int User, int Group)> keep)
    {
        JsonArray Walk(JsonNode? nodes)
        {
            var result = new JsonArray();
            foreach (var n in nodes as JsonArray ?? [])
            {
                if (n is not JsonObject o || o["Id"]?.GetValue<int>() is not int group) continue;
                var users = new JsonArray();
                foreach (var u in o["Users"] as JsonArray ?? [])
                    if (u?["Id"]?.GetValue<int>() is int user && keep.Contains((user, group))) users.Add(u.DeepClone());
                var subs = Walk(o["SubGroups"]);
                if (users.Count == 0 && subs.Count == 0) continue;
                var copy = (JsonObject)o.DeepClone();
                copy["Users"] = users;
                copy["SubGroups"] = subs;
                result.Add(copy);
            }
            return result;
        }
        return new JsonNodeValue(Walk(tree));
    }

    /// <summary>The issuing group of the document, else the setting DefaultCreatedForGroup.</summary>
    private async Task<List<PersonValue>> IssuingGroup(int id, CancellationToken ct)
    {
        var group = await db.Scalar<int?>("SELECT IdCreatedForGroup FROM Document.Document WHERE IdDocument = @id", new { id }, ct)
                    ?? await settings.Int("DefaultCreatedForGroup", 0, ct);
        return group > 0 ? [new PersonValue { GroupId = group }] : [];
    }

    /// <summary>UiForwardForProcessing: the protocol of the group, else the central one.</summary>
    private async Task<int> ProtocolGroup(int groupId, CancellationToken ct) =>
        await db.Scalar<int?>("SELECT IdGroupProtocol FROM Organization.OrgGroup WHERE IdOrgGroup = @groupId", new { groupId }, ct) ?? Classic.ProtocolGroup;

    /* ---------- run ---------- */

    internal static string? MoreMissing(string code, Dictionary<string, JsonElement> v)
    {
        bool NoUser(string key) => RazorFields.List<PersonValue>(v, key).All(p => p.UserId is null);
        bool Future() => string.CompareOrdinal(RazorFields.Text(v, "Date")?[..Math.Min(10, RazorFields.Text(v, "Date")!.Length)], DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)) > 0;
        var number = RazorFields.Text(v, "Code");
        var file = RazorFields.List<UploadedFile>(v, "File").FirstOrDefault();
        return code switch
        {
            "UiAssignSxedio" or "UiAssignForConsult" when NoUser("Assignee") => PickUser,
            "UiSendForApproval" or "UiTaskAssignment" when NoUser("Users") => PickReceiver,
            "UiRegisterConsult" when RazorFields.Int(v, "Decision") is not (0 or 1 or 2) => "Επιλέξτε γνώμη.",
            "UiConvertSxedioAndUploadFile" when file is null => PickSigned,
            "UiAddDoc" when file is null => PickFile,
            "UiAddDoc" when RazorFields.Bool(v, "ExternallySigned") && !file!.Name.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) => PdfRequired,
            "UiInvertDocument" when RazorFields.List<PersonValue>(v, "CreatedForGroup").Count == 0 && RazorFields.List<LookupItem>(v, "Sender").Count == 0 =>
                v.ContainsKey("Sender") ? PickSender : PickGroup,
            // «Code» is in the form only when ΚΗΜΔΗΣ publishes the document.
            "UiDiavgeiaPublish" when v.ContainsKey("Code") && string.IsNullOrWhiteSpace(number) => "Συμπληρώστε τον ΑΔΑ.",
            "UiDiavgeiaPublish" when v.ContainsKey("Code") && RazorFields.Day(RazorFields.Text(v, "Date")) is null => "Συμπληρώστε την ημερομηνία.",
            "UiDiavgeiaPublish" when Future() => NoFuture,
            "UiKimdisPublish" when RazorFields.Int(v, "Status") == 1 && string.IsNullOrWhiteSpace(number) => "Συμπληρώστε τον ΑΔΑΜ.",
            "UiKimdisPublish" when RazorFields.Int(v, "Status") == 1 && RazorFields.Day(RazorFields.Text(v, "Date")) is null => "Συμπληρώστε την ημερομηνία.",
            "UiKimdisPublish" when Future() => NoFuture,
            _ => null,
        };
    }

    private static void MoreFields(RazorFields f, string code, Dictionary<string, JsonElement> v, string comment, int protocolGroup, int documentType)
    {
        const string P = Classic.Params;
        IEnumerable<string> Users(string key) => RazorFields.List<PersonValue>(v, key).Where(p => p.UserId is not null).Select(RazorFields.UserInGroup);
        void Publish(string codeKey, string site)
        {
            f.Add(P + codeKey, RazorFields.Text(v, "Code")?.Trim() ?? "");
            if (RazorFields.Int(v, "Status") is int status) f.Add($"{P}{site}.IsPublished", status == 1);
            f.Add($"{P}{site}.Date", RazorFields.Day(RazorFields.Text(v, "Date")));
        }
        switch (code)
        {
            case "UiSendToSign":
                f.Add(P + "Kinisi.Kinds.Id", Classic.KinisiSend);
                f.Add(P + "Kinisi.EnergeiaTypes.Id", Classic.EnergeiaSignature);
                break;
            case "UiUnSign" or "UiGrabSxedio" or "UiConvertSxedio" or "UiCreateExactCopy" or "UiSignatureVerifiersNotification" or "UiRestoreDocument" or "UiAdminInitialize":
                break;
            case "UiConvertSxedioAndUploadFile":
                f.Files(P + "File.File", RazorFields.List<UploadedFile>(v, "File").Take(1));
                break;
            case "UiAddDoc":
                f.Files(P + "File.File", RazorFields.List<UploadedFile>(v, "File").Take(1));
                if (RazorFields.Bool(v, "ExternallySigned")) f.Add(P + "ExternallySignedFile.Signed", true);
                break;
            case "UiAssignSxedio":
                f.Add(P + "Kinisi.UserReceiver.Id", RazorFields.List<PersonValue>(v, "Assignee").First(p => p.UserId is not null).UserId);
                break;
            case "UiAssignForConsult":
                f.AddAll(P + "Kinisi.UserReceivers.Id", Users("Assignee").Take(1));
                f.AddAll(P + "Kinisi.SecondaryChargeReceivers.Id", Users("ExtraAssignees"));
                f.Add(P + "Kinisi.Kinds.Id", Classic.KinisiSend);
                f.Add(P + "Comment.Comment", comment);
                break;
            case "UiRegisterConsult":
                f.Add(P + "ConsultGroupDecision.Decision", RazorFields.Int(v, "Decision"));
                f.Add(P + "Comment.Comment", comment);
                f.Files("CurrentDocument.AdditionalFilesForPost", RazorFields.List<UploadedFile>(v, "Files"));
                break;
            case "UiSendForApproval":
                f.AddAll(P + "Kinisi.UserReceivers.Id", Users("Users"));
                f.Add(P + "Kinisi.Kinds.Id", Classic.KinisiApprove);
                f.Add(P + "Comment.Comment", comment);
                break;
            case "UiTaskAssignment":
                f.AddAll(P + "Kinisi.UserReceivers.Id", Users("Users"));
                f.Add(P + "Comment.Comment", comment);
                break;
            case "UiValidateTaskAssignment":
                f.Add(P + "Comment.Comment", comment);
                break;
            case "UiForwardMainProtocol" or "UiForwardForProcessing":
                f.Add(P + "Kinisi.GroupReceivers.Id", code == "UiForwardMainProtocol" ? Classic.ProtocolGroup : protocolGroup);
                f.Add(P + "Kinisi.EnergeiaTypes.Id", Classic.EnergeiaForward);
                f.Add(P + "Kinisi.Kinds.Id", Classic.KinisiForward);
                f.Add(P + "Comment.Comment", comment);
                break;
            case "UiInvertDocument" when documentType != DocumentType.Incoming:
            {
                var sender = RazorFields.List<LookupItem>(v, "Sender").FirstOrDefault(c => c.Id > 0) ?? throw new ApiException(PickSender);
                f.Contacts(P + "Contact.Sender", [new ContactValue { Id = sender.Id, Name = sender.Label, Email = sender.Emails?.FirstOrDefault() }]);
                break;
            }
            case "UiInvertDocument" when RazorFields.List<PersonValue>(v, "CreatedForGroup").Count == 0:
                throw new ApiException(PickGroup);
            case "UiInvertDocument":
                f.Add(P + "CreatedForGroup.CreatedForGroup", RazorFields.List<PersonValue>(v, "CreatedForGroup").First().GroupId);
                break;
            case "UiDiavgeiaPublish":
                if (v.ContainsKey("Code"))
                {
                    f.Add(P + "ADA.ADA", RazorFields.Text(v, "Code")?.Trim());
                    f.Add(P + "DIAVGEIA.IsPublished", true);
                    f.Add(P + "DIAVGEIA.Date", RazorFields.Day(RazorFields.Text(v, "Date")));
                }
                else if (RazorFields.Bool(v, "Attachments")) f.Add(P + "ShouldUploadDiavgeiaAttachments.DiavgeiaAttachments", true);
                break;
            case "UiDiavgeiaEdit":
                f.Add("CurrentDocument.Publications.Site.Id", Classic.SiteDiavgeia);
                Publish("ADA.ADA", "DIAVGEIA");
                break;
            case "UiKimdisPublish":
                f.Add("CurrentDocument.Publications.Site.Id", Classic.SiteKimdis);
                Publish("Adam.Adam", "Kimdis");
                break;
            case "UiNationalPrintHousePublish":
                f.Add("CurrentDocument.Publications.Site.Id", Classic.SiteNationalPrintHouse);
                Publish("OGG.OGG", "NPH");
                f.Files(P + "File.File", RazorFields.List<UploadedFile>(v, "File").Take(1));
                break;
            default:
                throw ApiException.BadRequest("Άγνωστη ενέργεια.");
        }
    }
}
