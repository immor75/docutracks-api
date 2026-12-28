namespace Docutracks.Api.PersonalFolders;

/// <summary>Contracts of `/v2/personal-folders/*` (docs/personal-folders-api.md of docutracks-angular-ui).</summary>
public static class Roots
{
    public const string Personal = "personal", Shared = "shared", Central = "central";
}

public sealed record Folder
{
    public int Id { get; init; }
    /// <summary>Null at the top of its root, also when the parent is a folder the user cannot see.</summary>
    public int? ParentId { get; init; }
    public string Root { get; init; } = Roots.Personal;
    public string Name { get; init; } = "";
    public string? Modified { get; init; }
    public int Count { get; init; }
    public bool Shared { get; init; }
    public string? Owner { get; init; }
    public bool CanEdit { get; init; }
    public bool CanDelete { get; init; }
    public bool CanShare { get; init; }
}

public sealed record TreePayload(List<Folder> Folders, bool CanCreate, bool CanCreateCentral);

public sealed class FolderDocument
{
    public int FolderId { get; set; }
    public int CopyId { get; set; }
    public int DocumentId { get; set; }
    public int GroupId { get; set; }
    public int Type { get; set; }
    public string Title { get; set; } = "";
    public string? ProtocolText { get; set; }
    public string? Date { get; set; }
}

public sealed record FolderFile(int Id, int FolderId, string Name, string? Date);

public sealed record ItemsPayload(List<FolderDocument> Documents, List<FolderFile> Files, bool Truncated);

public sealed record Failure(int Id, string Reason);

public sealed record ChangePayload(List<int> Done, List<Failure> Failed);

public sealed record IdPayload(int Id);

public sealed record AccessUser(int Id, string DisplayName);

public sealed record CreateRequest(int GroupId, string? Root, int? ParentId, string? Name);

public sealed record RenameRequest(int GroupId, int Id, string? Name);

public sealed record FoldersRequest(int GroupId, List<int>? Ids, int? ParentId);

/// <summary>DocumentIds (only for adding): documents whose copy the page does not know, such as one just registered; the copy of the group is filed.</summary>
public sealed record DocumentsRequest(int GroupId, int FolderId, int? TargetId, List<int>? CopyIds, List<int>? DocumentIds = null);

public sealed record ShareRequest(int GroupId, int Id, List<int>? UserIds);
