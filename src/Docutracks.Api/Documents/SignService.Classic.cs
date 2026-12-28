using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Caching.Memory;

namespace Docutracks.Api.Documents;

/// <summary>
/// Signing as the form of the classic UI does (UiSign.cshtml, UiApprove.cshtml): SigningAppletController
/// prepares the file and gives its hash (or, with a remote provider, signs it), then the form is posted
/// with the name of that file. With a USB token the hash is signed in between, in the browser of the
/// user, by the «Docutracks Signer» extension: `POST sign/hash`, the extension, `POST sign/complete`.
/// </summary>
public sealed partial class SignService
{
    private const string SignCode = "UiSign", Approve = "UiApprove";

    /// <summary>What is kept between the two steps; only the user who asked for the hash can go on.</summary>
    private sealed record Pending(int UserId, int GroupId, int DocumentId, string Code, string FileName, string? LastUpdatedAt, string Comment);

    private static string Known(string? code) => code is null or "" or SignCode ? SignCode : code == Approve ? Approve : throw ApiException.BadRequest("Άγνωστη ενέργεια.");

    private async Task<string> Page(string code, int groupId, int id, CancellationToken ct)
    {
        var html = await classic.GetPage(classic.Url("Document", groupId, $"UiViewDoc/{code}/{id}"), ct);
        return HtmlForm.Tags(html, "input").Any(i => i["id"] == "SingAjaxUrl") ? html
            : throw new ApiException(ClassicClient.ErrorMessage(html) ?? "Η φόρμα της υπογραφής δεν διαβάστηκε από το Docutracks.");
    }

    private sealed record Options(string? Comment, bool? Append, bool? AsFinal, bool? UserImage);

    /// <summary>`extractSignatureRequest` of UiSign.js, and the call it is for.</summary>
    private async Task<JsonNode> Prepare(string page, int groupId, int id, Options o, Action<Dictionary<string, object?>> more, CancellationToken ct)
    {
        // The protocol number is printed on the document, so it is given before the file is signed.
        if (SignPage.ProtocolFirst(page))
        {
            var given = await v1.Json(HttpMethod.Post, "services/document/draft/assign-protocol", new { userId = user.Required.Id, groupId, documentId = id }, ct);
            if (given?["Success"]?.GetValue<bool>() != true) throw new ApiException("Δεν δόθηκε αριθμός πρωτοκόλλου στο σχέδιο, οπότε η υπογραφή δεν έγινε.");
        }
        var body = new Dictionary<string, object?>
        {
            ["ids"] = new[] { id }, ["comment"] = o.Comment ?? "", ["groupId"] = groupId, ["isRemote"] = false, ["userTokenId"] = 0, ["convertPdfToOutgoing"] = false,
            ["signAsFinalSigner"] = SignPage.HasFinalSigner(page) && (o.AsFinal ?? true), ["signForApproval"] = SignPage.ForApproval(page),
            ["appendSignature"] = SignPage.Append(page) is { } append && (o.Append ?? append.Default), ["useUserImageOnSign"] = SignPage.UserImage(page) is { } image && (o.UserImage ?? image.Default),
            ["nonDigitalSignature"] = false, ["isDiavivastiko"] = false, ["signatureArea"] = null,
        };
        // Where the stamp goes is not asked here: the place the mobile application uses.
        if (SignPage.NeedsArea(page))
        {
            var hidden = await settings.Bool("AllowSignatureWithoutAreaAndMakeItInvisible", false, ct);
            body["signatureArea"] = new { pageNum = 1, x = hidden ? 0 : 10, y = hidden ? 0 : 20, w = 82.01680672268908, h = 82.02253655409349, pageW = 488, pageH = 690.6297577854672 };
        }
        more(body);
        var url = HtmlForm.Tags(page, "input").First(i => i["id"] == "SingAjaxUrl")["value"] ?? "";
        // Only the two calls of the form, whatever the page says.
        var action = url.Split('?')[0].Split('/').Last();
        if (action is not ("RetrieveDraftHash" or "GetHashForVerifiedDocument")) throw new ApiException("Η φόρμα της υπογραφής δεν διαβάστηκε από το Docutracks.");
        var r = await classic.PostBody(classic.Page("SigningApplet/" + action), body, ct) ?? throw new ApiException("Το Docutracks δεν απάντησε όπως αναμενόταν.");
        if (r["Success"]?.GetValue<bool>() != true)
            throw new ApiException(V1Mobile.Clean(r["Error"]?.ToString()) ?? "Η υπογραφή δεν ολοκληρώθηκε.");
        return r;
    }

    public async Task<SignHashPayload> Hash(SignHashRequest req, CancellationToken ct)
    {
        var code = Known(req.Code);
        var page = await Page(code, req.GroupId, req.DocumentId, ct);
        if (!SignPage.HasUsb(page)) throw new ApiException("Δεν έχετε ορίσει USB token στον λογαριασμό σας.");
        var r = await Prepare(page, req.GroupId, req.DocumentId, new Options(req.Comment, req.AppendSignature, req.SignAsFinalSigner, req.UseUserImage), body =>
        {
            body["hostVersion"] = req.HostVersion;
            if (!string.IsNullOrEmpty(req.Certificate)) body["certificate"] = req.Certificate;
        }, ct);
        var (hash, file) = (r["Hash"]?.ToString(), r["FileName"]?.ToString());
        if (string.IsNullOrEmpty(hash) || string.IsNullOrEmpty(file)) throw new ApiException("Το αρχείο δεν ετοιμάστηκε για υπογραφή.");
        var ticket = Guid.NewGuid().ToString("N");
        cache.Set("sign:" + ticket, new Pending(user.Required.Id, req.GroupId, req.DocumentId, code, file, HtmlForm.Value(page, "lastUpdatedAt"), req.Comment ?? ""), TimeSpan.FromMinutes(15));
        return new SignHashPayload(ticket, hash, r["Certificate"]?.ToString() is { Length: > 0 } certificate ? certificate : null);
    }

    public async Task<RunActionPayload> Complete(SignCompleteRequest req, CancellationToken ct)
    {
        if (!cache.TryGetValue("sign:" + req.Ticket, out Pending? p) || p is null || p.UserId != user.Required.Id || p.GroupId != req.GroupId)
            throw new ApiException("Η υπογραφή άργησε πολύ. Ξεκινήστε την από την αρχή.");
        // The page of the classic UI takes shorter answers of the extension for errors.
        if (req.Signature.Trim().Length <= 50) throw new ApiException("Το token δεν έδωσε υπογραφή. Ελέγξτε ότι είναι συνδεδεμένο και δοκιμάστε ξανά.");
        cache.Remove("sign:" + req.Ticket);
        return new RunActionPayload([await Submit(p, req.Signature.Trim(), ct)]);
    }

    /// <summary>«Έγκριση» without a token, or with a remote provider: both steps here.</summary>
    private async Task<ActionResult> ApproveOne(SignRequest req, int id, CancellationToken ct)
    {
        var page = await Page(Approve, req.GroupId, id, ct);
        if (!req.Digital && SignPage.IsMandatory(page)) throw new ApiException("Η έγκριση αυτού του εγγράφου χρειάζεται ψηφιακή υπογραφή.");
        var r = await Prepare(page, req.GroupId, id, new Options(req.Comment, req.AppendSignature, req.SignAsFinalSigner, req.UseUserImage), body =>
        {
            body["nonDigitalSignature"] = !req.Digital;
            if (!req.Digital) return;
            body["isRemote"] = true;
            body["userTokenId"] = req.TokenId;
            body["username"] = req.Username;
            body["password"] = req.Password;
            body["otp"] = req.Otp;
        }, ct);
        return await Submit(new Pending(user.Required.Id, req.GroupId, id, Approve, r["FileName"]?.ToString() ?? "", HtmlForm.Value(page, "lastUpdatedAt"), req.Comment ?? ""), "", ct);
    }

    private async Task<ActionResult> Submit(Pending p, string signature, CancellationToken ct)
    {
        var r = await writer.Action(p.GroupId, p.DocumentId, p.Code, SignPage.Fields(p.LastUpdatedAt, p.Comment, p.FileName, signature, p.GroupId), ct);
        return new ActionResult { DocumentId = p.DocumentId, Success = r.Success, Message = r.Success ? null : r.Message ?? "Η υπογραφή δεν ολοκληρώθηκε." };
    }
}

/// <summary>What _UiSignPartial.cshtml says about the signature of this document.</summary>
internal static partial class SignPage
{
    private static HtmlForm.Tag? Input(string html, string id) => HtmlForm.Tags(html, "input").FirstOrDefault(i => i["id"] == id);

    private static bool On(string html, string variable) => HtmlForm.Variable(html, variable) is JsonValue v && v.ToString() == "true";

    public static bool HasUsb(string html) => On(html, "hasUsbToken");
    public static bool ProtocolFirst(string html) => On(html, "assignProtocolBeforeSign");
    public static bool HasFinalSigner(string html) => HtmlForm.Select(html, "sign-as-final-signer") is not null;
    public static bool ForApproval(string html) => Input(html, "sign-for-approval")?["value"] == "true";
    /// <summary>The checkbox «Επιλογή θέσης υπογραφής» is ticked and cannot be unticked.</summary>
    public static bool NeedsArea(string html) => Input(html, "signing-area-preview-checkbox") is { } box && box.Has("checked") && box.Has("disabled");
    public static DefaultFlag? Append(string html) => Input(html, "append-signature") is { } box ? new DefaultFlag(box.Has("checked")) : null;
    public static DefaultFlag? UserImage(string html) => Input(html, "UseUserImageOnSign-checkbox") is { } box ? new DefaultFlag(box.Has("checked")) : null;
    /// <summary>`if (a || b || c) { dv.utils.sign.setDigitalSignMandatory(); }`</summary>
    public static bool IsMandatory(string html) => Mandatory().Match(html) is { Success: true } m && m.Groups[1].Value.Contains("true", StringComparison.Ordinal);

    public static RazorFields Fields(string? lastUpdatedAt, string comment, string fileName, string signature, int groupId) =>
        new RazorFields().Add("lastUpdatedAt", lastUpdatedAt).Add("SkipServerTimestamp", "false").Add(Classic.Params + "Comment.Comment", comment)
            .Add("sessionId", fileName).Add("DigSignature", signature).Add("groupId", groupId).Add("documentactionexec", "Sign");

    [GeneratedRegex(@"if\s*\(([^)]*)\)\s*\{\s*dv\.utils\.sign\.setDigitalSignMandatory")] private static partial Regex Mandatory();
}
