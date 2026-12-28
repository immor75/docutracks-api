using System.Text.Json;
using System.Text.Json.Nodes;
using Docutracks.Api.Documents;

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

Console.WriteLine(failed == 0 ? "All passed." : $"{failed} failed.");
return failed == 0 ? 0 : 1;
