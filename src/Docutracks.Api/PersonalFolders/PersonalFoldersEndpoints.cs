namespace Docutracks.Api.PersonalFolders;

/// <summary>Routes of `/v2/personal-folders/*`, one to one with docs/personal-folders-api.md. Every call names its GroupId and needs a role in it.</summary>
public static class PersonalFoldersEndpoints
{
    public static IServiceCollection AddPersonalFolders(this IServiceCollection s) => s.AddScoped<ClassicFolders>().AddScoped<PersonalFoldersService>();

    public static void MapPersonalFolders(this RouteGroupBuilder v2)
    {
        var g = v2.MapGroup("/personal-folders");

        g.MapGet("/tree", (int groupId, IGroupAccess a, PersonalFoldersService s, CancellationToken ct) => Run(a, groupId, () => s.Tree(groupId, ct), ct));
        g.MapGet("/{id:int}/items", (int id, int groupId, IGroupAccess a, PersonalFoldersService s, CancellationToken ct) => Run(a, groupId, () => s.Items(groupId, id, ct), ct));
        g.MapGet("/search", (int groupId, string? text, IGroupAccess a, PersonalFoldersService s, CancellationToken ct) => Run(a, groupId, () => s.Search(groupId, text, ct), ct));

        g.MapPost("/create", (CreateRequest r, IGroupAccess a, PersonalFoldersService s, CancellationToken ct) => Run(a, r.GroupId, () => s.Create(r, ct), ct));
        g.MapPost("/rename", (RenameRequest r, IGroupAccess a, PersonalFoldersService s, CancellationToken ct) => Run(a, r.GroupId, () => s.Rename(r, ct), ct));
        g.MapPost("/move", (FoldersRequest r, IGroupAccess a, PersonalFoldersService s, CancellationToken ct) => Run(a, r.GroupId, () => s.Move(r, ct), ct));
        g.MapPost("/delete", (FoldersRequest r, IGroupAccess a, PersonalFoldersService s, CancellationToken ct) => Run(a, r.GroupId, () => s.Delete(r, ct), ct));

        g.MapPost("/documents/add", (DocumentsRequest r, IGroupAccess a, PersonalFoldersService s, CancellationToken ct) => Run(a, r.GroupId, () => s.AddDocuments(r, ct), ct));
        g.MapPost("/documents/remove", (DocumentsRequest r, IGroupAccess a, PersonalFoldersService s, CancellationToken ct) => Run(a, r.GroupId, () => s.RemoveDocuments(r, ct), ct));
        g.MapPost("/documents/move", (DocumentsRequest r, IGroupAccess a, PersonalFoldersService s, CancellationToken ct) => Run(a, r.GroupId, () => s.MoveDocuments(r, ct), ct));

        g.MapGet("/{id:int}/share", (int id, int groupId, IGroupAccess a, PersonalFoldersService s, CancellationToken ct) => Run(a, groupId, () => s.Access(groupId, id, ct), ct));
        g.MapPost("/share", (ShareRequest r, IGroupAccess a, PersonalFoldersService s, CancellationToken ct) => Run(a, r.GroupId, () => s.Share(r, ct), ct));
    }

    private static async Task<Envelope<T>> Run<T>(IGroupAccess access, int groupId, Func<Task<T>> work, CancellationToken ct)
    {
        await access.Ensure(groupId, ct);
        return Envelope.Ok(await work());
    }
}
