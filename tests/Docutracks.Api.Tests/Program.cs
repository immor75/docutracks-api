using System.Text.Json;
using System.Text.Json.Nodes;
using Docutracks.Api.Documents;
using Docutracks.Api.PersonalFolders;

// Console tests (nuget.org is not reachable for xunit): `dotnet run --project tests/Docutracks.Api.Tests`.
var failed = 0;
void Check(string name, bool ok, string? detail = null)
{
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {name}{(ok || detail is null ? "" : " — " + detail)}");
    if (!ok) failed++;
}
Dictionary<string, JsonElement> V(object o) =>
    JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(JsonSerializer.Serialize(o))!;
string J(List<string>? l) => l is null ? "(none)" : string.Join("|", l);
const string P = "ActionContext.Current.Parameters.";

/* ---------- actions ---------- */
{
    var f = ActionsService.ActionFields("UiAssign", V(new
    {
        Assignee = new[] { new { UserId = 11, GroupId = 1 } },
        ExtraAssignees = new[] { new { UserId = 12, GroupId = 1 }, new { UserId = 13, GroupId = 4 } },
        Urgent = true, ForAnswer = false, Comment = "Για τις ενέργειές σας.",
    }), DocumentType.Incoming, 5).Fields;
    Check("UiAssign: receiver as userId-groupId", J(f.GetValueOrDefault(P + "Kinisi.UserReceivers.Id")) == "11-1");
    Check("UiAssign: co-assignees", J(f.GetValueOrDefault(P + "Kinisi.SecondaryChargeReceivers.Id")) == "12-1|13-4");
    Check("UiAssign: urgent posted, for-answer not", J(f.GetValueOrDefault(P + "Kinisi.UrgentFlags")) == "true" && !f.ContainsKey(P + "Kinisi.IsForAnswerFlags"));
    Check("UiAssign: kind SEND (hidden input)", J(f.GetValueOrDefault(P + "Kinisi.Kinds.Id")) == "2");
    Check("UiAssign: comment", J(f.GetValueOrDefault(P + "Comment.Comment")) == "Για τις ενέργειές σας.");
}
{
    var f = ActionsService.ActionFields("UiSend", V(new
    {
        Groups = new object[] { new { GroupId = 41, EnergeiaTypeId = 1, Urgent = true }, new { GroupId = 7, EnergeiaTypeId = 6 } },
        Comment = "x",
    }), DocumentType.Outgoing, 5).Fields;
    Check("UiSend: one row per group, aligned",
        J(f[P + "Kinisi.GroupReceivers.Id"]) == "41|7" && J(f[P + "Kinisi.EnergeiaTypes.Id"]) == "1|6"
        && J(f[P + "Kinisi.UrgentFlags"]) == "true|false" && J(f[P + "Kinisi.Kinds.Id"]) == "2|2" && J(f[P + "Kinisi.Comments"]) == "x|x",
        string.Join("; ", f.Select(kv => kv.Key + "=" + J(kv.Value))));
}
{
    var draft = ActionsService.ActionFields("UiReturn", V(new { SignatureId = 0, Comment = "διόρθωση" }), DocumentType.Draft, 77).Fields;
    Check("UiReturn draft: to the author, energeia NONE, signature",
        J(draft[P + "Kinisi.UserReceiver.Id"]) == "77" && J(draft[P + "Kinisi.EnergeiaTypes.Id"]) == "5"
        && J(draft[P + "SignerToReturnDraft.SignatureId"]) == "0" && J(draft[P + "Kinisi.Comments"]) == "διόρθωση");
    var incoming = ActionsService.ActionFields("UiReturn", V(new { EnergeiaTypeId = 9 }), DocumentType.Incoming, 77).Fields;
    Check("UiReturn incoming: chosen energeia, no signature", J(incoming[P + "Kinisi.EnergeiaTypes.Id"]) == "9" && !incoming.ContainsKey(P + "SignerToReturnDraft.SignatureId"));
}
{
    var f = ActionsService.ActionFields("UiArchive", V(new { ThematicFolders = new object[] { new { Id = 3, Name = "Α, Β" }, new { Id = (int?)null, Name = "Νέος" } } }), 1, 5).Fields;
    Check("UiArchive: folders Name/Id aligned, new = 0",
        J(f["CurrentDocument.CurrentCopy.DocumentFolders.Name"]) == "Α, Β|Νέος" && J(f["CurrentDocument.CurrentCopy.DocumentFolders.Id"]) == "3|0");
}
{
    var f = ActionsService.ActionFields("UiChangeCreator", V(new { CreatedBy = new[] { new { UserId = 8, GroupId = 3 } }, CreatedForGroup = new[] { new { GroupId = 9 } } }), 2, 5).Fields;
    Check("UiChangeCreator: user, its group, issuing group",
        J(f[P + "CreatedBy.CreatedBy"]) == "8" && J(f[P + "CreatedByGroup.CreatedByGroup"]) == "3" && J(f[P + "CreatedForGroup.CreatedForGroup"]) == "9");
}

/* ---------- drafts, opinion, protocol, publication ---------- */
{
    Dictionary<string, List<string>> F(string code, object values, int group = 1) => ActionsService.ActionFields(code, V(values), DocumentType.Outgoing, 5, group).Fields;
    var user = new[] { new { UserId = 11, GroupId = 4 } };
    var pdf = new[] { new { TempId = "t1", Name = "a.pdf", Size = 1, IsPdf = true } };

    var sign = F("UiSendToSign", new { });
    Check("UiSendToSign: kind SEND, energeia SIGNATURE", J(sign[P + "Kinisi.Kinds.Id"]) == "2" && J(sign[P + "Kinisi.EnergeiaTypes.Id"]) == "1");
    Check("UiAssignSxedio: plain user id", J(F("UiAssignSxedio", new { Assignee = user })[P + "Kinisi.UserReceiver.Id"]) == "11");
    var consult = F("UiAssignForConsult", new { Assignee = user, ExtraAssignees = new[] { new { UserId = 12, GroupId = 4 } }, Comment = "c" });
    Check("UiAssignForConsult: main, extra, kind", J(consult[P + "Kinisi.UserReceivers.Id"]) == "11-4" && J(consult[P + "Kinisi.SecondaryChargeReceivers.Id"]) == "12-4" && J(consult[P + "Kinisi.Kinds.Id"]) == "2");
    var opinion = F("UiRegisterConsult", new { Decision = 0, Comment = "ok", Files = new object[] { new { FileId = 9, Name = "x", Size = 1, IsPdf = false }, new { TempId = "t2", Name = "y", Size = 1, IsPdf = false } } });
    Check("UiRegisterConsult: decision 0, kept and new files", J(opinion[P + "ConsultGroupDecision.Decision"]) == "0"
        && J(opinion["CurrentDocument.AdditionalFilesForPost.Id"]) == "9" && J(opinion["CurrentDocument.AdditionalFilesForPost.Id.new"]) == "t2");
    Check("UiSendForApproval: kind APPROVE", J(F("UiSendForApproval", new { Users = user })[P + "Kinisi.Kinds.Id"]) == "8");
    Check("UiForwardMainProtocol: always group 1", J(F("UiForwardMainProtocol", new { }, 33)[P + "Kinisi.GroupReceivers.Id"]) == "1");
    var forward = F("UiForwardForProcessing", new { Comment = "x" }, 33);
    Check("UiForwardForProcessing: protocol of the group, FORWARD", J(forward[P + "Kinisi.GroupReceivers.Id"]) == "33" && J(forward[P + "Kinisi.EnergeiaTypes.Id"]) == "10" && J(forward[P + "Kinisi.Kinds.Id"]) == "7");
    var add = F("UiAddDoc", new { File = pdf, ExternallySigned = true });
    Check("UiAddDoc: new file, externally signed", J(add[P + "File.File.Id.new"]) == "t1" && J(add[P + "ExternallySignedFile.Signed"]) == "true");
    var kimdis = F("UiKimdisPublish", new { Code = " 26AWRD1 ", Status = 1, Date = "2026-03-02" });
    Check("UiKimdisPublish: ΑΔΑΜ, status, el-GR date", J(kimdis[P + "Adam.Adam"]) == "26AWRD1" && J(kimdis[P + "Kimdis.IsPublished"]) == "true" && J(kimdis[P + "Kimdis.Date"]) == "02/03/2026");
    var fek = F("UiNationalPrintHousePublish", new { Code = "Β 4652/2025", Status = (int?)null, Date = (string?)null });
    Check("UiNationalPrintHousePublish: nothing chosen posts no status or date", !fek.ContainsKey(P + "NPH.IsPublished") && !fek.ContainsKey(P + "NPH.Date") && J(fek[P + "OGG.OGG"]) == "Β 4652/2025");
    Check("UiDiavgeiaPublish: attachments only when chosen", F("UiDiavgeiaPublish", new { Attachments = false }).Count == 0
        && J(F("UiDiavgeiaPublish", new { Attachments = true })[P + "ShouldUploadDiavgeiaAttachments.DiavgeiaAttachments"]) == "true");
    var ada = F("UiDiavgeiaPublish", new { Code = "ΨΘ4", Date = "2026-03-02" });
    Check("UiDiavgeiaPublish via ΚΗΜΔΗΣ: ΑΔΑ and date", J(ada[P + "ADA.ADA"]) == "ΨΘ4" && J(ada[P + "DIAVGEIA.IsPublished"]) == "true" && J(ada[P + "DIAVGEIA.Date"]) == "02/03/2026");

    string? M(string code, object values) => ActionsService.MoreMissing(code, V(values));
    Check("missing: ΚΗΜΔΗΣ needs ΑΔΑΜ and date only when published", M("UiKimdisPublish", new { Code = "", Status = 0 }) is null
        && M("UiKimdisPublish", new { Code = "", Status = 1 }) is not null && M("UiKimdisPublish", new { Code = "x", Status = 1 }) is not null);
    Check("missing: no future date, today allowed", M("UiKimdisPublish", new { Code = "x", Status = 1, Date = DateTime.Today.AddDays(1).ToString("yyyy-MM-dd") }) is not null
        && M("UiKimdisPublish", new { Code = "x", Status = 1, Date = DateTime.Today.ToString("yyyy-MM-dd") }) is null);
    Check("missing: external signatures need a PDF", M("UiAddDoc", new { File = new[] { new { TempId = "t", Name = "a.docx", Size = 1, IsPdf = false } }, ExternallySigned = true }) is not null
        && M("UiAddDoc", new { File = pdf, ExternallySigned = true }) is null && M("UiAddDoc", new { }) is not null);

    var tree = System.Text.Json.Nodes.JsonNode.Parse("""[{"Id":1,"Users":[{"Id":5}],"SubGroups":[{"Id":2,"Users":[{"Id":5},{"Id":6}],"SubGroups":[]},{"Id":3,"Users":[{"Id":6}],"SubGroups":[]}]}]""")!;
    Check("WithUsers: role is per group, empty groups go",
        ActionsService.WithUsers(tree, [(5, 2)]).Node!.ToJsonString() == """[{"Id":1,"Users":[],"SubGroups":[{"Id":2,"Users":[{"Id":5}],"SubGroups":[]}]}]""");
}

/* ---------- register ---------- */
{
    var form = new RegisterForm { NewType = 1, DocumentType = DocumentType.Incoming };
    var r = RegisterService.Fields(form, V(new
    {
        Title = "Αίτηση", SaveTitle = true, KindId = 3, KindData = new { afm = "123456789" },
        MainFile = new[] { new { TempId = "aa", Name = "a.pdf" } },
        Attachments = new object[] { new { FileId = 55, Name = "b.pdf" }, new { TempId = "bb", Name = "c.pdf" } },
        Sender = new[] { new { Id = (int?)null, Name = "Νέος Αποστολέας", Email = "x@y.gr" } },
        OtherRecipients = new object[] { new { Id = 15, Name = "Υπάρχων" }, new { Id = (int?)null, Name = "Δεύτερος" } },
        SendDate = "2026-10-20", SenderProtocol = "1234/2026", ProtocolBook = 0,
        Recipients = new object[] { new { GroupId = 41 }, new { UserId = 11, GroupId = 2 } },
        Categories = new[] { 4, 5 }, Related = new[] { new { Id = 900, Title = "x" } }, Transactors = Array.Empty<object>(),
    }), 2, old: false, replyTo: null);
    var f = r.Fields;
    Check("register: hidden inputs of the editor", J(f["CurrentDocument.Type.Id"]) == "1" && J(f["AppContext.DocNewTypes.Id"]) == "1" && J(f["DocOrgGroupId"]) == "2");
    Check("register: files kept by Id, new by TempId", J(f["CurrentDocument.MainFile.Id.new"]) == "aa" && J(f["CurrentDocument.Attachments.Id"]) == "55" && J(f["CurrentDocument.Attachments.Id.new"]) == "bb");
    Check("register: new contacts as placeholders, aligned e-mails",
        J(f["CurrentDocument.Apostoleas.Id"]) == "new:0" && J(f["CurrentDocument.Apostoleas.Email"]) == "x@y.gr"
        && J(f["CurrentDocument.ContactRecipients.Id"]) == "15|new:1" && J(f["CurrentDocument.ContactRecipients.Email"]) == "|"
        && r.NewContacts.Count == 2 && r.NewContacts[1].Name == "Δεύτερος");
    Check("register: dates as dd/MM/yyyy", J(f["CurrentDocument.DateApostolis"]) == "20/10/2026");
    Check("register: recipients group or user-group", J(f["CurrentDocument.Recipients.Id"]) == "41|11-2");
    Check("register: kind and its data", J(f["CurrentDocument.Kind.Id"]) == "3" && f["CurrentDocument.DocumentKindMetadataInstance"][0].Contains("123456789"));
    Check("register: related with relation «other»", J(f["CurrentDocument.Related.Document.Id"]) == "900" && J(f["CurrentDocument.Related.Relation.Id"]) == "6");
    Check("register: transactors of an incoming", f.ContainsKey("CurrentDocument.ContactTransactorsIncoming") == false && !f.ContainsKey("CurrentDocument.ContactTransactors"));
    Check("register: save title", J(f["CurrentDocument.ShouldSaveCurrentTitleAsPredefined"]) == "true");
}
{
    var form = new RegisterForm { NewType = 6, DocumentType = DocumentType.Draft };
    var f = RegisterService.Fields(form, V(new
    {
        Title = "Σχέδιο", FromTemplate = true, MainFile = new[] { new { TempId = "aa" } },
        FinalSigners = new[] { new { GroupId = 41 } }, ExtraCosigners = new[] { new { GroupId = 7 } },
        CoAuthors = new[] { new { UserId = 3, GroupId = 2 } }, Author = new[] { new { UserId = 5, GroupId = 2 } },
        CreatedForGroup = new[] { new { GroupId = 2 } }, Related = Array.Empty<object>(),
    }), 2, old: false, replyTo: 900).Fields;
    Check("draft: template instead of main file", J(f["CurrentDocument.CreateMainFileFromTemplate"]) == "true" && !f.ContainsKey("CurrentDocument.MainFile.Id.new"));
    Check("draft: picked signers", J(f["CurrentDocument.Signatures.ToSign.Id"]) == "41" && J(f["CurrentDocument.Cosignatures.ToSign.Id"]) == "7"
        && J(f["CurrentDocument.CoAuthorsWithSignature.Signator.Id"]) == "3-2");
    Check("draft: author, issuing group", J(f["CurrentDocument.Author.Id"]) == "5" && J(f["CurrentDocument.CreatedForGroup.Id"]) == "2");
    Check("answer: related as reply even when removed", J(f["CurrentDocument.Related.Document.Id"]) == "900" && J(f["CurrentDocument.Related.Relation.Id"]) == "1");
    f = RegisterService.Fields(form, V(new { Title = "x", Related = new[] { new { Id = 900, Title = "y" }, new { Id = 901, Title = "z" } } }), 2, old: false, replyTo: 900, relation: Classic.RelationRepetition).Fields;
    Check("repetition: the original with its own relation", J(f["CurrentDocument.Related.Document.Id"]) == "900|901" && J(f["CurrentDocument.Related.Relation.Id"]).StartsWith("2|"));
}
{
    var form = new RegisterForm { NewType = 1, DocumentType = DocumentType.Incoming };
    var f = RegisterService.Fields(form, V(new { OldProtocolNumber = "12/2019", OldProtocolDate = "2019-03-01" }), 2, old: true, replyTo: null).Fields;
    Check("old document: global protocol", J(f["CurrentDocument.GlobalProtocolText"]) == "12/2019" && J(f["CurrentDocument.GlobalProtocolDate"]) == "01/03/2019"
        && J(f["CurrentDocument.IsOldProtocol"]) == "true");
}

/* ---------- answers of the classic UI ---------- */
{
    var ok = Docutracks.Api.Infrastructure.ClassicClient.Redirected(
        "/el/Document/2/UiViewDoc/104480?aCtx=%7BCode%3A%27UiNew%27%2CExecuteResult%3A%7BEntityId%3A%27104480%27%2CSuccess%3Atrue%2CSkipSuccessMessage%3Afalse%2CMessage%3A%27%27%2CUiMessage%3A%27%CE%9F%CE%9A%27%7D%7D");
    Check("redirect: success, new document id, message", ok.Success && ok.EntityId == 104480 && ok.Message == "ΟΚ", $"{ok}");
    var plain = Docutracks.Api.Infrastructure.ClassicClient.Redirected("/el/Document/2/UiViewDoc?Id=55");
    Check("redirect: id from the query", plain.Success && plain.EntityId == 55);
    var html = "<div class='uiaction-messages ' style='display:none'><div class='uiaction-message'><h2>Αποτυχία</h2><div class='errormessage'>Δεν έχετε <b>δικαίωμα</b> &amp; ρόλο.</div></div></div>";
    Check("failure: message of .errormessage", Docutracks.Api.Infrastructure.ClassicClient.ErrorMessage(html) == "Δεν έχετε δικαίωμα & ρόλο.");
    Check("token: hidden input in any attribute order",
        Docutracks.Api.Infrastructure.ClassicClient.TokenInput("<form><input value=\"abc+/=\" type=\"hidden\" name=\"__RequestVerificationToken\" /></form>") == "abc+/=");
    Check("cookie: anti-forgery cookie replaces one of the same name",
        Docutracks.Api.Infrastructure.ClassicClient.Merge(".ASPXAUTH=x; __RequestVerificationToken=old", "__RequestVerificationToken=new") == ".ASPXAUTH=x; __RequestVerificationToken=new");
    var diagram = """
        <div id="authSignCalcList"><div>Τμήμα / Χρήστης<input type="hidden" name="CurrentDocument.CoAuthorsWithSignature.Signator.Id" value="5-2&amp;Calculated"/></div></div>
        <div id="usersignatures"><input type="hidden" name="CurrentDocument.Signatures.ToSign.Id" value="41" /></div>
        <div id="endorSignCalcList"><div>Δ/νση<input type="hidden" name="CurrentDocument.Cosignatures.ToSign.Id" value="7&Calculated" /></div></div>
        <div id="finalSignersCalcList"><div>Τμήμα<input type="hidden" name="CurrentDocument.Signatures.ToSign.Id" value="41&Calculated" /></div></div>
        """;
    var inputs = ClassicWriter.ChainInputs(diagram);
    Check("chain: only the calculated inputs, in order", string.Join("|", inputs.Select(i => i.Value)) == "5-2&Calculated|7&Calculated|41&Calculated",
        string.Join("|", inputs.Select(i => i.Value)));
    var steps = RegisterService.ParseChain(inputs);
    Check("chain: steps with type, user and group",
        steps.Count == 3 && steps[0].Type == 3 && steps[0].UserId == 5 && steps[0].GroupId == 2 && steps[1].Type == 2 && steps[1].GroupId == 7 && steps[2].Type == 1);
}

/* ---------- available actions, from the classic page ---------- */
{
    const string page = """
        <a href="/el/Document/2/UiViewDoc/UiUnAssign/7" class="t-btn uiaction UiUnAssign uiaction-child" title = ""><span>Αποχρέωση</span></a>
        <a class='t-btn uiaction UiFreeze uiaction-child disabled' title='Δεν επιτρέπεται &gt; εδώ. System.Exception: x'><span>Πάγωμα</span></a>
        <a class='t-btn uiaction UiSendForOrgDefinition uiaction-child hiddenbyrequest' title=''><span>Χαρακτηρισμός</span></a>
        <a title="" class="t-btn uiaction UiPolitisUpdate uiaction-child hiddenbyrequest hiddenbytoggle" href='#'><span> Ενημέρωση &amp; politis </span></a>
        <a class="t-btn uiaction UiUnAssign uiaction-child"><span>Διπλό</span></a>
        <a href="#" class="other">Άλλο</a>
        """;
    var all = ClassicActions.Parse(page, massOnly: false);
    Check("actions page: codes, hidden and repeated left out", string.Join("|", all.Select(a => a.Code)) == "UiUnAssign|UiFreeze|UiPolitisUpdate", string.Join("|", all.Select(a => a.Code)));
    Check("actions page: name, enabled, reason", all[0] is { Enabled: true, Name: "Αποχρέωση", Mass: true } && all[1] is { Enabled: false, Reason: "Δεν επιτρέπεται > εδώ." } && all[2].Name == "Ενημέρωση & politis");
    Check("actions page: only mass actions for a selection", ClassicActions.Parse(page, massOnly: true).Single().Code == "UiUnAssign");
}

/* ---------- politis.gov.gr, site, Κοινωφελείς ---------- */
{
    const string N = P + "PolitisUpdate.";
    const string register = $"""
        <input type="hidden" id="politis-ProcedureId" name="{N}ProcedureId" value="12" data-initial-text="Άδεια &amp; βεβαίωση" />
        <input type="radio" name="{N}SubjectType" value="NATURAL" checked="checked" /><input type="radio" name="{N}SubjectType" value="LEGAL" />
        <select name="{N}SubjectIdKind"><option value="AFM" >ΑΦΜ</option><option value="AMKA" selected="selected">ΑΜΚΑ</option><option value="ADT">ΑΔΤ</option><option value="PA">ΠΑ</option></select>
        <input type="text" name="{N}SubjectIdValue" value="" /><input type="text" name="{N}LegalEntityAfm" value="" />
        <input type="text" name="{N}EstimatedCompletion" value="05/02/2027" /><input type="checkbox" name="{N}DocsComplete" value="true" checked="checked" />
        """;
    var form = PolitisForm.Build(register, 1000);
    Check("politis new: fields", string.Join("|", form.Fields.Select(x => x.Key)) == "Procedure|SubjectType|SubjectIdKind|SubjectIdValue|LegalEntityAfm|EstimatedCompletion|DocsComplete", string.Join("|", form.Fields.Select(x => x.Key)));
    Check("politis new: values of the page", form.Fields[0].Value is LookupItem { Id: 12, Label: "Άδεια & βεβαίωση" } && form.Fields[2].Value is 2 && form.Fields[5].Value is "2027-02-05" && form.Fields[6].Value is true);
    var tomorrow = DateTime.Today.AddDays(1);
    var f = PolitisForm.Fields(register, V(new { Procedure = new { Id = 12, Label = "x" }, SubjectType = 1, SubjectIdKind = 1, SubjectIdValue = "090000045", EstimatedCompletion = tomorrow.ToString("yyyy-MM-dd"), DocsComplete = false })).Fields;
    Check("politis new: posted as the form", J(f[N + "Posted"]) == "true" && J(f[N + "ProcedureId"]) == "12" && J(f[N + "SubjectType"]) == "NATURAL" && J(f[N + "SubjectIdKind"]) == "AFM"
        && J(f[N + "SubjectIdValue"]) == "090000045" && J(f[N + "EstimatedCompletion"]) == tomorrow.ToString("dd'/'MM'/'yyyy") && J(f[N + "DocsComplete"]) == "false" && !f.ContainsKey(N + "Stage"));
    string? Refused(string html, object values)
    {
        try { PolitisForm.Fields(html, V(values)); return null; } catch (Exception e) { return e.Message; }
    }
    Check("politis new: bad ΑΦΜ refused", Refused(register, new { Procedure = new { Id = 12 }, SubjectType = 2, LegalEntityAfm = "123456789" }) == "Το ΑΦΜ δεν είναι έγκυρο.");
    Check("politis new: procedure required", Refused(register, new { SubjectType = 1 }) == "Η διαδικασία είναι υποχρεωτική.");
    Check("identifiers", PolitisForm.IsAfm("090000045") && !PolitisForm.IsAfm("000000000") && PolitisForm.IsAmka("01018000008") && !PolitisForm.IsAmka("01138000008")
        && PolitisForm.InvalidId("ADT", "ό,τι") is null && PolitisForm.InvalidId("PA", "αβ-Α 090000045") is null && PolitisForm.InvalidId("PA", "ΑΒ1090000045") is not null);

    const string existing = $"""
        <div class="row"><span class="k">Αριθμός Υπόθεσης:</span> <span class="v">P-55</span></div>
        <input type="text" name="{N}EstimatedCompletion" value="" /><input type="checkbox" name="{N}DocsComplete" value="true" />
        <label class="politis-stage selected" data-stage="RECEIVED" data-terminal="false"><input type="radio" name="{N}Stage" value="RECEIVED" checked="checked" /><span class="name">Παραλήφθηκε</span><span class="code"> · Τρέχον</span></label>
        <label class="politis-stage" data-stage="FORWARDED" data-terminal="false"><input type="radio" name="{N}Stage" value="FORWARDED" /><span class="name">Προωθήθηκε</span></label>
        <label class="politis-stage terminal" data-stage="COMPLETED" data-terminal="true"><input type="radio" name="{N}Stage" value="COMPLETED" /><span class="name">Διεκπεραιώθηκε</span></label>
        <select id="politis-internal-group"><option value=""></option><option value="41" data-hrms-code="777" data-group-name="Τμήμα Α">Τμήμα Α (777)</option></select>
        <input type="text" name="{N}TransferTargetPhoreaId" value="1000" readonly="readonly" /><input type="text" name="{N}TransferTargetUnitName" value="Φορέας" />
        <script>var storedInterServiceComment = "Παλιό \"σχόλιο\"";</script>
        """;
    form = PolitisForm.Build(existing, 1000);
    Check("politis stage: summary, stages, stored comment", form.Fields[0].Items!.Single() is { Label: "Αριθμός Υπόθεσης", Value: "P-55" } && form.Fields.First(x => x.Key == "Stage") is { Value: 1, Options.Count: 3 }
        && form.Fields.First(x => x.Key == "InterServiceComment").Value is "Παλιό \"σχόλιο\"");
    f = PolitisForm.Fields(existing, V(new { Stage = 2, Target = 1, InternalGroup = 41, UnitPhone = "210", UnitEmail = "a@b.gr", CitizenComment = "ok" })).Fields;
    Check("politis stage: forwarded inside", J(f[N + "Stage"]) == "FORWARDED" && J(f[N + "TransferTargetIsInternal"]) == "true" && J(f[N + "TransferTargetPhoreaId"]) == "1000"
        && J(f[N + "TransferTargetOrganicUnitCode"]) == "777" && J(f[N + "TransferTargetOrganicUnitName"]) == "Τμήμα Α");
    f = PolitisForm.Fields(existing, V(new { Stage = 3, UnitPhone = "210" })).Fields;
    Check("politis stage: no target fields for other stages", J(f[N + "Stage"]) == "COMPLETED" && !f.Keys.Any(k => k.Contains("Transfer")));
    Check("politis stage: target required when forwarded", Refused(existing, new { Stage = 2, Target = 2, PhoreaId = "9" }) == "Συμπληρώστε όλα τα υποχρεωτικά στοιχεία προορισμού.");
    var procedures = PolitisForm.ProcedureItems(JsonNode.Parse("""[{"id":5,"text":"Α (1)","defaultEstimatedDays":10},{"id":6,"text":"Β","defaultEstimatedDays":0}]"""), new DateTime(2027, 1, 1));
    Check("politis: procedure proposes the date", procedures[0].Sets!["EstimatedCompletion"] == "2027-01-11" && procedures[1].Sets is null);

    var send = $"""<input type='hidden' name='{P}Kinisi.GroupReceivers.Id' value='9' /><input type='hidden' name='{P}Kinisi.EnergeiaTypes.Id' value='20' /><input type="hidden" name="{P}Kinisi.Kinds.Id" value="5" />""";
    f = ActionsService.ClientFields("UiSendForSitePublish", send, V(new { })).Fields;
    Check("send for publication: receiver of the page", J(f[P + "Kinisi.GroupReceivers.Id"]) == "9" && J(f[P + "Kinisi.EnergeiaTypes.Id"]) == "20" && J(f[P + "Kinisi.Kinds.Id"]) == "5");
    Check("site: no fields by default", ActionsService.SitePublishForm("<form></form>").Fields.Count == 0 && ActionsService.ClientFields("UiSitePublish", "<form></form>", V(new { })).Fields.Count == 0);
    const string aegean = """
        <select id="x" name="CurrentDocument.AegeanUniversityIsland"><option value="">-- Επιλέξτε --</option><option value="1">Λέσβος</option></select>
        <select name="CurrentDocument.AegeanUniversityAnnouncementType"><option value="54">Γενική</option><option value="55">Θέσεις</option></select>
        <textarea name="CurrentDocument.AegeanUniversityFileDescription"></textarea>
        """;
    f = ActionsService.ClientFields("UiSitePublish", aegean, V(new { Island = 1 })).Fields;
    Check("site: University of the Aegean", ActionsService.SitePublishForm(aegean).Fields.Count == 3 && J(f["CurrentDocument.AegeanUniversityIsland"]) == "1" && J(f["CurrentDocument.AegeanUniversityAnnouncementType"]) == "54");
}

/* ---------- e-mail to external recipients (UiSend) ---------- */
{
    string Box(string id, string contacts, string ways = "[]", string more = "") => $$"""
        <div class='Contact PendingSend' id="{{id}}"><script>
            var contactLineSettings = ContactLineHandler.GetSettings("{{id}}", "x", false, true); {{more}}
            var multiSelectListOfAttachmentsAsHtmlString = '&lt;select&gt;&lt;option selected=&#39;selected&#39; value=&#39;7&#39;&gt;Έγγραφο, α.pdf&lt;/option&gt;&lt;option value=&#39;8&#39;&gt;β.pdf&lt;/option&gt;&lt;/select&gt;';
            ContactLineHandler.ContactLineSource.Build(contactLineSettings, {{contacts}}, {{ways}}, sendTypes, {}, {}, multiSelectListOfAttachmentsAsHtmlString, '2');
        </script></div>
        """;
    const string message = """
        <div style=""><div class="labels"><input name="ActionContext.Current.Parameters.CustomEmail.CustomEmail.Subject" value="Θέμα &amp; άλλα" />
        <textarea name="ActionContext.Current.Parameters.CustomEmail.CustomEmail.MessageBody">Σας &lt;στέλνουμε&gt;</textarea></div></div>
        <input type="text" name="ActionContext.Current.Parameters.CustomEmail.CustomEmail.EncryptionPassword" />
        <input type="checkbox" name="sendRelatedDocumentsWithMail" value="false" />
        <span title="Σχετικό Α" class="cell-text">Σχετικό Α</span><span title="Απάντηση σε" class="cell-text">Απάντηση σε</span>
        <input data-documentIdSelected="55" type="checkbox" value='true' checked />
        <input docId="55" data-tags='[{&quot;value&quot;:&quot;71&quot;,&quot;name&quot;:&quot;x.pdf&quot;,&quot;isMain&quot;:true,&quot;size&quot;:900}]' value="71" />
        <script>var CurrentDocumentFilesTotalSize=1234; var emailAttachmentsMaxFileSizeInMB=25; var allowSelectAttachments = true; var isDispatchMandatory = "True" === "True";</script>
        """;
    var page = Box("CurrentDocument_RecipientPendingSend_Class", """[{"Id":5,"Eponimia":"Ο&apos;Brien (Α), Β.Ε.","Email":"a@x.gr","Emails":["a@x.gr","b@x.gr"]}]""")
               + Box("CurrentDocument_RecipientAlreadySend_Class", """[{"Id":6,"Eponimia":"Δήμος","Email":"d@x.gr","Emails":["d@x.gr"]}]""", more: "// CurrentDocument_RecipientAlreadySend_Class_Resend")
               + Box("CurrentDocument_AnnouncementsPendingSend_Class", "[]") + message;
    var fields = MailForm.Fields(page, 1000);
    Check("mail: fields", string.Join("|", fields.Select(f => f.Key)) == "MailRecipients|MailShares|MailSubject|MailBody|Encrypt|EncryptionPassword|RelatedFiles", string.Join("|", fields.Select(f => f.Key)));
    var lines = fields[0].Recipients!;
    Check("mail: pending and sent lines", lines.Count == 2 && lines[0] is { Id: 5, Name: "Ο'Brien (Α), Β.Ε.", Email: "a@x.gr", Emails.Count: 2, Sent: null } && lines[1] is { Id: 6, Sent: true, CanResend: true }, $"{lines.Count} {lines[0].Name}");
    Check("mail: files, message, related", fields[0].Files is [{ Id: 7, Label: "Έγγραφο, α.pdf" }, { Id: 8 }] && fields[2].Value is "Θέμα & άλλα" && fields[3].Value is "Σας <στέλνουμε>"
        && fields[6].Documents is [{ Id: 55, Title: "Σχετικό Α", Relation: "Απάντηση σε", Files: [{ Id: 71, Name: "x.pdf", Size: 900 }] }] && fields[6].BaseSize == 1234);

    Dictionary<string, List<string>> Post(string html, object values)
    {
        var f = new RazorFields();
        MailForm.Add(f, html, V(values));
        return f.Fields;
    }
    string? Refused(string html, object values)
    {
        try { Post(html, values); return null; } catch (Exception e) { return e.Message; }
    }
    var sent = Post(page, new
    {
        MailRecipients = new object[] { new { Id = 5, Name = "x", Email = "b@x.gr", Files = new[] { 8 } }, new { Id = 9, Name = "νέος", Email = "" }, new { Id = 6, Email = "d@x.gr", Sent = true, Resend = true } },
        MailSubject = "Νέο", Encrypt = true, EncryptionPassword = "123", RelatedFiles = new[] { new { Id = 55, Files = new[] { 71, 99 } }, new { Id = 56, Files = new[] { 1 } } },
    });
    Check("mail: recipients of the user, then those already sent", J(sent[P + "Recipient.Recipients.Id"]) == "5|9|6" && J(sent[P + "Recipient.Recipients.Email"]) == "b@x.gr||d@x.gr", J(sent[P + "Recipient.Recipients.Id"]));
    Check("mail: sent again only when asked", J(sent[P + "ResendEmails.Emails.Email"]) == "d@x.gr" && J(sent[P + "ResendEmails.Emails.Name"]) == "Δήμος");
    Check("mail: files per address", J(sent[P + "Recipient.Recipients.Attachments.FilePerEmail"]) == "b@x.gr*8|d@x.gr*7|d@x.gr*8", J(sent[P + "Recipient.Recipients.Attachments.FilePerEmail"]));
    Check("mail: message, password, only related files of the page", J(sent[P + "CustomEmail.CustomEmail.Subject"]) == "Νέο" && J(sent[P + "CustomEmail.CustomEmail.MessageBody"]) == "Σας <στέλνουμε>"
        && J(sent[P + "CustomEmail.CustomEmail.EncryptionPassword"]) == "123" && J(sent[P + "RelativeDocumentWithFiles.DocumentWithFilesAsString.value"]) == "55-71");
    Check("mail: receiver needed when mandatory", Refused(page, new { }) == "Παρακαλώ επιλέξτε τουλάχιστον έναν αποδέκτη." && Refused(page, new { Groups = new[] { new { GroupId = 3 } } }) is null);
    Check("mail: bad address refused", Refused(page, new { MailRecipients = new[] { new { Id = 5, Email = "χωρίς" } } })?.StartsWith("Δεν είναι δυνατή η αποστολή") == true);

    // Dispatch: the lines are of the document, whatever the client sends.
    const string field = P + "DocumentContactRecipients.DocumentContactRecipientWrappers";
    var id = "CurrentDocument_" + field.Replace('.', '_') + "_Class";
    const string contact = """[{"Id":5,"Eponimia":"Δήμος","Email":"a@x.gr","Emails":["a@x.gr"],"ContactInfos":[{"Id":31,"Info":"a@x.gr","ContactInfoDefinition":{"Id":4,"Code":"Email"}}]}]""";
    var dispatch = Box(id, contact, """[{"Id":1,"IdContact":5,"IdContactRelation":1,"IdContactInfo":31,"IdSendType":2,"IsDispatched":false,"DispatchDate":null,"DispatchComments":"γρ. 3"}]""",
        """var sendTypes = [{"Id":2,"Title":"E-mail","DispatchCode":"Email","ContactInfoDefinitions":[{"Id":4,"Code":"Email"}]}];""")
        + """<input type="checkbox" name="ActionContext.Current.Parameters.ForwardForProcessingFlag.ForwardForProcessing" /><script>var allilografia = (String('True').toLowerCase() === 'true') ;</script>""";
    var way = MailForm.Fields(dispatch, 1000);
    Check("dispatch: line with its way, not editable", way[0] is { Key: "MailRecipients", AllowNew: null, Recipients: [{ Id: 5, Email: "a@x.gr", Note: "E-mail" }] } && way[1] is { Key: "Forward", Value: true });
    var posted = Post(dispatch, new { MailRecipients = Array.Empty<object>(), Forward = true });
    Check("dispatch: posted as set on the document", J(posted[field + ".ContactId"]) == "5" && J(posted[field + ".SendTypeId"]) == "2" && J(posted[field + ".ContactInfoId"]) == "31"
        && J(posted[field + ".IsDispatched"]) == "false" && J(posted[field + ".DispatchDate"]) == "" && J(posted[field + ".DispatchComments"]) == "γρ. 3" && posted.ContainsKey(P + "ForwardForProcessingFlag.ForwardForProcessing"));
    Check("mail: reason when it is off", MailForm.Fields("<div class='unsigned-doc-send-disabled-msg'>Είναι απενεργοποιημένη.</div>", 1000).Single() is { Kind: "warning", Label: "Είναι απενεργοποιημένη." });
}

/* ---------- signers, departments, ΚΗΜΔΗΣ, folders, signing page ---------- */
{
    const string html = """
        <form id="edit-signatures-form"><input type="hidden" name="lastUpdatedAt" value="2026-12-28T10:00" /><input name="CurrentDocument.Type.Id" value="3" />
        <input type="hidden" name="Signatures.Group.Id" value="7" /><textarea name="CurrentDocument.ExternalSignatures">Κάποιος</textarea>
        <div id='endorsements'><input type="hidden" name="Cosignatures.Group.Id" value="41" /></div>
        <div id="coauthorsignatures"><input type="hidden" name="Cosignatures.Group.Id" value="5" /></div></form>
        <script> if (true) {
            $('#coauthorsignatures .button-secondary-sm').addClass('disabled'); }
          if (false) { $('#endorsements .button-secondary-sm').addClass('disabled'); }
          if (false) { $('#usersignatures .button-secondary-sm').addClass('disabled'); }</script>
        """;
    Check("signers: fixed ones, by block", J(SignaturesForm.Locked(html, "ExtraCosigners").Select(i => $"{i}").ToList()) == "41" && J(SignaturesForm.Locked(html, "CoAuthors").Select(i => $"{i}").ToList()) == "5"
        && SignaturesForm.AuthorsFixed(html) && !SignaturesForm.CosignersFixed(html) && !SignaturesForm.OnlyFinals(html) && !SignaturesForm.HasRatifiers(html));
    var all = V(new { FinalSigners = new[] { new { GroupId = 7 } }, ExtraCosigners = new[] { new { GroupId = 41 }, new { GroupId = 42 } }, CoAuthors = new[] { new { UserId = 5, GroupId = 2 } } });
    Check("signers: a given signature cannot go", SignaturesForm.Missing(html, all) is null && SignaturesForm.Missing(html, V(new { FinalSigners = new[] { new { GroupId = 7 } } })) is not null
        && SignaturesForm.Missing(html, V(new { })) == "Δεν έχει επιλεγεί τελικός υπογράφων.");
    var f = SignaturesForm.Fields(html, 2, 90, all).Fields;
    Check("signers: posted as the form", J(f["CurrentDocument.Signatures.ToSign.Id"]) == "7" && J(f["CurrentDocument.Cosignatures.ToSign.Id"]) == "41|42" && J(f["CurrentDocument.CoAuthorsWithSignature.Signator.Id"]) == "5-2"
        && J(f["CurrentDocument.ExternalSignatures"]) == "Κάποιος" && J(f["lastUpdatedAt"]) == "2026-12-28T10:00" && J(f["CurrentDocument.Type.Id"]) == "3" && J(f["id"]) == "90");

    string? Departments(object values)
    {
        try { return J(ActionsService.DepartmentFields(V(values)).Fields[P + "Kinisi.UserReceivers.Id"]); } catch (Exception e) { return e.Message; }
    }
    Check("departments: one from each", Departments(new { Assignees = new[] { new { UserId = 1, GroupId = 2 }, new { UserId = 3, GroupId = 4 } }, ExtraAssignees = new[] { new { UserId = 9, GroupId = 4 } } }) == "1-2|3-4");
    Check("departments: two of the same, or an extra of another, refused", Departments(new { Assignees = new[] { new { UserId = 1, GroupId = 2 }, new { UserId = 3, GroupId = 2 } } })!.StartsWith("Επιλέξτε έναν")
        && Departments(new { Assignees = new[] { new { UserId = 1, GroupId = 2 } }, ExtraAssignees = new[] { new { UserId = 9, GroupId = 4 } } })!.StartsWith("Η συγχρέωση"));

    const string kimdis = """
        <div class="sm-inner-content kimdis-api-preview"><div class="kimdis-api-note kimdis-api-note-warning">Παραγωγή</div>
        <div class="kimdis-api-note"><strong>Σημειώσεις</strong><ul><li>Α</li><li>Β</li></ul></div><p class="kimdis-api-hint">Ελέγξτε.</p>
        <h4 class="kimdis-api-section-title">Στοιχεία</h4><table class="kimdis-api-table"><tbody><tr><th>Είδος</th><td>Σύμβαση</td></tr></tbody></table>
        <h4 class="kimdis-api-section-title">Αντικείμενα</h4><table class="kimdis-api-table kimdis-api-items-table"><thead><tr><th>Περιγραφή</th><th>CPV</th></tr></thead><tbody><tr><td>Χαρτί <div class="kimdis-api-muted">Α4</div></td><td></td></tr></tbody></table>
        <h4 class="kimdis-api-section-title">Μέλη</h4><ul class="kimdis-api-members"><li>Μέλος</li></ul>
        <details class="kimdis-api-json"><summary>JSON</summary><pre>{&quot;a&quot;:1}</pre></details></div>
        """;
    var k = KimdisForm.Build(kimdis);
    Check("ΚΗΜΔΗΣ: notes and sections", k is { Submit: "", Message: "Ελέγξτε.", Fields: [{ Tone: null }, { Tone: "info", Lines: ["Α", "Β"] }, { Kind: "preview", Sections: [{ Items: [{ Label: "Είδος", Value: "Σύμβαση" }] }, { Head.Count: 2, Rows: [["Χαρτί Α4", ""]] }, { Lines: ["Μέλος"] }, { Code: "{\"a\":1}" }] }] });
    Check("ΚΗΜΔΗΣ: sent only with the button of the page", KimdisForm.Build(kimdis + "<input type='submit' class='button-primary kimdis-api-publish-submit' />").Submit.Length > 0);

    const string folder = """
        <input id="FoldersSet" name="FoldersSet" type="hidden" value="True" /><input name="NewFolderName" type="text" value="Τίτλος" /><select name="NewFolderTypeInstanceId" class="folderTypeSelection"></select>
        <input type="hidden" id="docmentId" value="880" /><input type="hidden" id="preSelectedInstanceTypeId" value="4" /><input type="hidden" id="preSelectedOwnerId" value="" />
        <script>let availableFolderTypes = [{"Id":3,"FullName":"Α; Β"},{"Id":4,"FullName":"Γ"}]; x.append('<option value="0">Λοιπά</option>');</script>
        """;
    var create = FolderForms.CreateForm(folder);
    Check("new case: types, defaults", create.Fields.Select(x => x.Key).SequenceEqual(["FolderName", "FolderType", "DocumentKind", "Owner", "Assignee"]) && create.Fields[0].Value is "Τίτλος" && create.Fields[1] is { Value: 4, Options.Count: 2 }
        && create.Fields[2].Options![0].Label == "Λοιπά");
    f = FolderForms.CreateFields(folder, V(new { FolderName = "Νέα", FolderType = 4, DocumentKind = 12, Owner = 2, Assignee = 5 })).Fields;
    Check("new case: posted as the form", J(f["NewFolder.FolderDocuments.Id"]) == "880, 12" && J(f["NewFolderTypeInstanceId"]) == "4" && J(f["NewFolderOwningGroupId"]) == "2" && !f.ContainsKey("NewFolderContactRoleId"));
    var tree = FolderForms.Nodes("""<ul class="t-group"><li class="t-item"><div><span class="t-icon"></span><span class="t-in">Έργα||10</span></div><ul><li class="t-item"><span class="t-in">Α&amp;Β||11</span></li></ul></li><li><span class="t-in">Άλλα||12</span></li></ul>""");
    Check("personal folders: tree", tree is [{ Id: 10, Name: "Έργα", Children: [{ Id: 11, Name: "Α&Β" }] }, { Id: 12, Children: [] }]);
    Check("contacts: lookup", ActionsService.ContactItems(JsonNode.Parse("""[{"id":"5","text":"Α (a@x.gr)","value":"Α","defaultEmail":"a@x.gr","emails":["b@x.gr","a@x.gr"]}]""")) is [{ Id: 5, Label: "Α", Emails: ["a@x.gr", "b@x.gr"] }]);
    f = ActionsService.ActionFields("UiInvertDocument", V(new { Sender = new { Id = 5, Label = "Α", Emails = new[] { "a@x.gr" } } }), DocumentType.Outgoing, 1).Fields;
    Check("inversion of outgoing: sender", J(f[P + "Contact.Sender.Id"]) == "5" && J(f[P + "Contact.Sender.Email"]) == "a@x.gr");
    f = ActionsService.ActionFields("UiReturn", V(new { SignatureId = 0, InternalFiles = new[] { new { TempId = "t1", Name = "x.pdf" } } }), DocumentType.Draft, 77).Fields;
    Check("return of a draft: internal files", J(f["CurrentDocument.InternalAttachments.Id.new"]) == "t1" && J(f[P + "ReturnAttachments.HasAttachments"]) == "true");
    Check("actions page: actions of modules", ClassicActions.Parse("<a class='t-btn uiaction ProtocolApp_FoldersModule_UiCreateFolder'><span>Δημιουργία</span></a>", false).Single().Code == FolderForms.Create);

    const string sign = """
        <input id="SingAjaxUrl" type="hidden" value="/el/SigningApplet/RetrieveDraftHash" /><input type="checkbox" id="append-signature" checked /><input type="checkbox" id="signing-area-preview-checkbox" checked='' readonly='' disabled='' />
        <script>var hasUsbToken = true;
        var assignProtocolBeforeSign = false;
        if (false || true || false) {
            dv.utils.sign.setDigitalSignMandatory(); }</script>
        """;
    Check("signing page: options", SignPage.HasUsb(sign) && !SignPage.ProtocolFirst(sign) && SignPage.IsMandatory(sign) && SignPage.NeedsArea(sign) && SignPage.Append(sign) is { Default: true } && SignPage.UserImage(sign) is null && !SignPage.HasFinalSigner(sign));
    Check("signing: posted as the form", J(SignPage.Fields("x", "ok", "tmp_1", "abc", 2).Fields["sessionId"]) == "tmp_1");
}

/* ---------- v1 messages ---------- */
Check("Clean: type and stack removed", V1Mobile.Clean("Δεν επιτρέπεται. System.Exception: x\r\n   at A.B()") == "Δεν επιτρέπεται.");
Check("Clean: empty", V1Mobile.Clean("  ") is null);

/* ---------- list sort ---------- */
Check("Sort: only IssueDate asc needs work",
    SearchService.IsAscending(new DocumentSort("IssueDate", "asc")) && !SearchService.IsAscending(new DocumentSort("IssueDate", "desc"))
    && !SearchService.IsAscending(new DocumentSort("Title", "asc")) && !SearchService.IsAscending(null));
{
    // Oldest first, page by page, from v1's newest-first pages: every case gives the exact rows.
    var bad = new List<string>();
    foreach (var total in new[] { 0, 1, 5, 19, 20, 21, 41, 818 })
    foreach (var size in new[] { 1, 7, 20 })
    for (var page = 1; page <= (total + size - 1) / size + 1; page++)
    {
        var desc = Enumerable.Range(0, total).Reverse().ToList();
        var got = new List<int>();
        foreach (var (p, skip, take) in SearchService.AscendingWindow(total, page, size))
            got.AddRange(desc.Skip((p - 1) * size).Take(size).Skip(skip).Take(take));
        got.Reverse();
        if (!got.SequenceEqual(Enumerable.Range(0, total).Skip((page - 1) * size).Take(size))) bad.Add($"{total}/{size}/{page}");
    }
    Check("Sort: ascending pages from newest-first pages", bad.Count == 0, string.Join(", ", bad));
    Check("Sort: a window spans at most two v1 pages", SearchService.AscendingWindow(41, 1, 20).Count == 2 && SearchService.AscendingWindow(40, 1, 20).Count == 1);
}

/* ---------- personal folders ---------- */
{
    FolderRow Mine(int id, string name) => new() { Id = id, Name = name, TypeInstanceId = 7, IsCreator = true, IsAssignee = true };
    FolderRow Other(int id, string name, bool access = false) => new() { Id = id, Name = name, TypeInstanceId = 7, HasAccess = access };
    RelationRow In(int child, int parent) => new() { ChildId = child, ParentId = parent };
    FolderTree Tree(bool central = true) => new(
        [Mine(1, "Α"), Mine(2, "Β"), Mine(3, "Γ"), Other(4, "ξένος μέσα στον δικό μου"), Other(10, "Κοινός", access: true), Other(11, "μέσα στον κοινό"), Mine(12, "δικός μου στον κοινό"),
         new() { Id = 20, Name = "Κεντρικός", IsCentral = true, IsCreator = true, IsAssignee = true }, Mine(30, "α")],
        [In(2, 1), In(3, 2), In(4, 2), In(11, 10), In(12, 10), In(3, 1), In(1, 3), In(30, 99)], central);
    var t = Tree();
    Check("folders: one parent, the first; no loops; an unseen parent is the top", t.ParentOf(3) == 2 && t.ParentOf(1) is null && t.ParentOf(30) is null);
    Check("folders: roots", t.RootOf(4) == Roots.Personal && t.RootOf(12) == Roots.Shared && t.RootOf(11) == Roots.Shared && t.RootOf(20) == Roots.Central);
    Check("folders: edit through a shared parent, not through one's own", t.CanEdit(11) && t.CanEdit(3) && !t.CanEdit(4));
    Check("folders: central only for administrators under the setting", t.CanEdit(20) && !Tree(false).CanEdit(20) && !Tree(false).CanDelete(20) && !Tree(false).CanCreateCentral);
    Check("folders: share", t.CanShare(1) && !t.CanShare(20) && !t.CanShare(10));
    Check("folders: move", t.MoveProblem(3, 1) is null && t.MoveProblem(2, null) is null);
    Check("folders: move not into itself or below", t.MoveProblem(1, 3) is not null && t.MoveProblem(1, 1) is not null);
    Check("folders: move not to another root, nor where it is", t.MoveProblem(3, 10) is not null && t.MoveProblem(3, 20) is not null && t.MoveProblem(3, 2) is not null);
    Check("folders: another's folder does not leave the shared one", t.MoveProblem(11, null) is not null && t.MoveProblem(11, 12) is null);
    Check("folders: no right, no move", t.MoveProblem(4, 1) == FolderTree.NoRight && t.MoveProblem(3, 4) == FolderTree.NoRight && t.MoveProblem(999, 1) == FolderTree.Missing);
    Check("folders: names", t.NameProblem("α", null, Roots.Personal) is not null && t.NameProblem("Α", null, Roots.Personal, 1) is not null && t.NameProblem("Β", null, Roots.Personal) is null && t.NameProblem("", 1, Roots.Personal) is not null);
    Check("folders: delete bottom up", t.BottomUp(10).SequenceEqual([11, 12, 10]) && t.DeleteProblem(3) is null);
    Check("folders: delete stops at another's subfolder", t.DeleteProblem(1) is { } why && why.Contains("ξένος") && t.DeleteProblem(11) is not null);

    var row = new FolderRow { Id = 1, Name = "Α", TypeInstanceId = 7 };
    FiledRow D(int copy, int doc, int kind = 5, int? tag = null) => new() { CopyId = copy, DocumentId = doc, KindId = kind, TagId = tag };
    var f = ClassicFolders.DocumentFields(row, [D(100, 1, 5, 8), D(100, 1, 5, 9), D(200, 2, 0)]).Fields;
    Check("folders: the whole list of documents, with their tags", J(f["CurrentFolder.FolderDocuments.Id"]) == "100,5|200,0" && J(f["CurrentFolder.FolderDocuments.Tags.Id"]) == "100,5,8|100,5,9" && J(f["DocumentsSet"]) == "true");
    Check("folders: an empty folder still posts its list", J(ClassicFolders.DocumentFields(row, []).Fields["CurrentFolder.FolderDocuments.Id"]) == "");
    var rename = ClassicFolders.RenameFields(row, "Νέο").Fields;
    Check("folders: rename touches nothing else", J(rename["CurrentFolder.FolderName"]) == "Νέο" && !rename.Keys.Any(k => k.EndsWith("Set") || k == "UpdateMetadata"));
    Check("folders: helper answers", ClassicFolders.Result("""{"Result":"OK"}""") == "OK" && ClassicFolders.Result("<html>") is null);

    var known = new Dictionary<int, int> { [101] = 1, [300] = 3, [301] = 3 };
    var (next, change) = PersonalFoldersService.Adding([D(100, 1)], [101, 300, 301, 400], known, 5, "Α");
    Check("folders: a document is filed once, whichever copy", J(change.Done.Select(x => $"{x}").ToList()) == "300" && J(change.Failed.Select(x => $"{x.Id}").ToList()) == "101|301|400" && next.Count == 2 && next[1].KindId == 5);
    Check("register: attachments after protocol follow the settings", RegisterService.LockedAttachments(true, true, false, false).Count == 0
        && RegisterService.LockedAttachments(true, false, true, false).SetEquals(["Attachments", "SignerAttachments"])
        && RegisterService.LockedAttachments(false, false, true, true).Count == 3);
    Check("folders: search text is not a pattern", PersonalFoldersService.Like("5%_[~") == "%5~%~_~[~~%");
}

Console.WriteLine(failed == 0 ? "All passed." : $"{failed} failed.");
return failed == 0 ? 0 : 1;
