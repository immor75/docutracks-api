using System.Globalization;
using Docutracks.Api.Documents;

namespace Docutracks.Api.PersonalFolders;

/// <summary>A line of Folder.FolderDocument, with its tags.</summary>
public sealed class FiledRow
{
    public int CopyId { get; set; }
    public int KindId { get; set; }
    public int DocumentId { get; set; }
    public int? TagId { get; set; }
}

/// <summary>
/// The writes of the classic PersonalFoldersModule, posted as the user: its forms (new, edit) and its
/// helper calls (relations, sharing). Fields as FolderModelBinder reads them: a section is changed only
/// when its flag (`DocumentsSet`, `UpdateMetadata`, …) is posted, so the rest of the folder stays as it is.
/// </summary>
public sealed class ClassicFolders(ClassicClient classic, V1Client v1)
{
    private const string New = "PersonalFoldersModule_UiNew", Edit = "PersonalFoldersModule_UiEdit", View = "PersonalFoldersModule_UiViewDoc";

    private static string S(int i) => i.ToString(CultureInfo.InvariantCulture);

    private string Url(int groupId, string rest) => classic.Url("PersonalFoldersModule", groupId, rest);

    private static RazorFields Run(string code, int typeInstanceId) => new RazorFields()
        .Add("CurrentFolder.FolderTypeInstance.Id", typeInstanceId)
        .Add("uiactionexec", code).Add("uiactionsuccess", View).Add("puiactionsuccess", View);

    /* ---------- new folder ---------- */

    internal static RazorFields StartFields(int typeInstanceId, bool central) => new RazorFields()
        .Add("CurrentFolder.FolderTypeInstance.Id", typeInstanceId).Add("PersonalFolderCategoryType", central ? "central" : "personal");

    internal static RazorFields NewFields(int typeInstanceId, string name) =>
        Run(New, typeInstanceId).Add("UpdateMetadata", true).Add("CurrentFolder.FolderName", name);

    /// <summary>Two posts, as the classic page: the first opens the form and leaves the category in the session, the second saves.</summary>
    public async Task Create(int groupId, int typeInstanceId, bool central, string name, CancellationToken ct)
    {
        var path = Url(groupId, $"{New}/{New}");
        var index = Url(groupId, "");
        await classic.PostRead(path, StartFields(typeInstanceId, central).Fields, index, ct);
        var r = await classic.Post(path, NewFields(typeInstanceId, name).Fields, null, index, ct);
        if (!r.Success) throw new ApiException(r.Message ?? "Ο φάκελος δεν δημιουργήθηκε.");
    }

    /* ---------- edit form ---------- */

    internal static RazorFields RenameFields(FolderRow f, string name) => Run(Edit, f.TypeInstanceId).Add("CurrentFolder.FolderName", name);

    /// <summary>The whole list of documents: those that are not in it leave the folder.</summary>
    internal static RazorFields DocumentFields(FolderRow f, IReadOnlyList<FiledRow> documents)
    {
        // The name goes along, or the form would be saved without it.
        var r = Run(Edit, f.TypeInstanceId).Add("CurrentFolder.FolderName", f.Name ?? "").Add("DocumentsSet", true);
        var lines = documents.Select(d => $"{S(d.CopyId)},{S(d.KindId)}").Distinct().ToList();
        if (lines.Count == 0) r.Add("CurrentFolder.FolderDocuments.Id", "");
        r.AddAll("CurrentFolder.FolderDocuments.Id", lines);
        return r.AddAll("CurrentFolder.FolderDocuments.Tags.Id", documents.Where(d => d.TagId is not null).Select(d => $"{S(d.CopyId)},{S(d.KindId)},{S(d.TagId!.Value)}").Distinct());
    }

    public Task Rename(int groupId, FolderRow f, string name, CancellationToken ct) => PostEdit(groupId, f.Id, RenameFields(f, name), ct);

    public Task SetDocuments(int groupId, FolderRow f, IReadOnlyList<FiledRow> documents, CancellationToken ct) =>
        PostEdit(groupId, f.Id, DocumentFields(f, documents), ct);

    private async Task PostEdit(int groupId, int id, RazorFields fields, CancellationToken ct)
    {
        var r = await classic.Post(Url(groupId, $"{Edit}/{S(id)}"), fields.Fields, null, Url(groupId, ""), ct, Url(groupId, $"{View}/{S(id)}"));
        if (!r.Success) throw new ApiException(r.Message ?? "Ο φάκελος δεν αποθηκεύτηκε.");
    }

    /* ---------- helper calls ---------- */

    public async Task Move(int groupId, int id, int? from, int? to, CancellationToken ct)
    {
        var text = await classic.PostRead(classic.Page("PersonalFoldersModuleHelper/UpdateFoldersRelations"), new RazorFields()
            .Add("currentFolderId", id).Add("previewsParentFolderId", from ?? 0).Add("newParentFolderId", to ?? 0).Fields, Url(groupId, ""), ct);
        if (Result(text) != "OK") throw new ApiException("Το Docutracks δεν μετακίνησε τον φάκελο.");
    }

    public async Task Share(int groupId, int id, IEnumerable<int> userIds, CancellationToken ct)
    {
        var text = await classic.PostRead(classic.Page("PersonalFoldersModuleHelper/ShareFolder"), new RazorFields()
            .Add("folderId", id).Add("userIds", string.Join(',', userIds.Select(S))).Fields, Url(groupId, ""), ct);
        if (Result(text) != "SUCCESS") throw new ApiException("Η κοινή χρήση δεν αποθηκεύτηκε για όλους τους χρήστες.");
    }

    internal static string? Result(string text) => HtmlForm.Json(text)?["Result"]?.GetValue<string>();

    /// <summary>The delete of the FoldersModule (its API v2), which the classic module uses too. Only for an empty folder.</summary>
    public async Task Delete(int groupId, int userId, int id, CancellationToken ct)
    {
        var r = await v1.Json(HttpMethod.Post, "services/v2/folders/action/", new
        {
            UserId = userId, GroupId = groupId, FolderId = id, ActionCode = "FoldersModule_UiDelete",
            ActionParams = new { Comment = "", SelectedTargetOwningGroupId = 0, CustomData = Array.Empty<object>() },
        }, ct);
        if (r?["Success"]?.GetValue<bool>() == false)
            throw new ApiException(r["ErrorInfo"]?["ExceptionMessage"]?.GetValue<string>() is { Length: > 0 } m ? m : "Ο φάκελος δεν διαγράφηκε.");
    }
}
