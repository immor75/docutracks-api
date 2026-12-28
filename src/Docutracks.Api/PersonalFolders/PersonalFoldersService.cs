using Docutracks.Api.Documents;

namespace Docutracks.Api.PersonalFolders;

/// <summary>«Ο φάκελός μου»: reads with SQL, writes through <see cref="ClassicFolders"/> after the checks of <see cref="FolderTree"/>.</summary>
public sealed class PersonalFoldersService(IDb db, ClassicFolders classic, ISettings settings, IReference reference, UserContext user)
{
    private const int MaxItems = 500;
    /// <summary>SQL Server takes up to 2100 parameters.</summary>
    private const int Chunk = 1000;

    private const string Prototype = "KtpFolder";
    /// <summary>AppSettings.LIMIT_CENTRAL_PERSONAL_FOLDERS_MODIFICATION_TO_ADMINISTRATORS.</summary>
    private const string LimitCentral = "LimitCentralPersonalFoldersModificationToAdministrators";

    private int UserId => user.Required.Id;

    /* ---------- the tree ---------- */

    private sealed class IdRow
    {
        public int Id { get; set; }
    }

    private async Task<FolderTree> Load(int groupId, CancellationToken ct)
    {
        if (await db.Scalar<int?>("SELECT OBJECT_ID('PersonalFolders.FolderCategory')", ct: ct) is null)
            throw new ApiException("Οι προσωπικοί φάκελοι δεν είναι ενεργοί σε αυτή την εγκατάσταση.");

        // What is the user's (the classic list compares IdAsignee, the key of the line, with the user; here the user of the line),
        // what others share with them, and the central folders; then everything under them.
        var seen = (await db.Query<IdRow>(
            """
            SELECT f.IdFolder AS Id FROM Folder.Folder f
             INNER JOIN PersonalFolders.FolderCategory c ON c.IdFolder = f.IdFolder
             WHERE c.CategoryType = 'Central' OR f.CreatedByUser = @UserId
                OR EXISTS (SELECT 1 FROM Folder.Asignee a WHERE a.IdFolder = f.IdFolder AND a.IdOrgUser = @UserId)
                OR EXISTS (SELECT 1 FROM PersonalFolders.FolderAccess x WHERE x.IdFolder = f.IdFolder AND x.IdOrgUser = @UserId)
            """, new { UserId }, ct)).Select(r => r.Id).ToHashSet();
        var relations = new List<RelationRow>();
        for (var level = seen.ToList(); level.Count > 0;)
        {
            var next = new List<int>();
            foreach (var Ids in level.Chunk(Chunk))
            {
                var found = await db.Query<RelationRow>(
                    "SELECT r.IdParentFolder AS ParentId, r.IdChildFolder AS ChildId FROM Folder.FolderRelation r WHERE r.IdParentFolder IN @Ids ORDER BY r.IdFolderRelation",
                    new { Ids }, ct);
                relations.AddRange(found);
                next.AddRange(found.Select(r => r.ChildId).Where(seen.Add));
            }
            level = next;
        }

        var rows = new List<FolderRow>();
        foreach (var Ids in seen.Chunk(Chunk))
            rows.AddRange(await db.Query<FolderRow>(
                """
                SELECT f.IdFolder AS Id, f.FolderName AS Name, ISNULL(f.UpdatedDate, f.CreatedDate) AS Modified, f.IdFolderTypeInstance AS TypeInstanceId,
                       CASE WHEN EXISTS (SELECT 1 FROM PersonalFolders.FolderCategory c WHERE c.IdFolder = f.IdFolder AND c.CategoryType = 'Central') THEN 1 ELSE 0 END AS IsCentral,
                       CASE WHEN f.CreatedByUser = @UserId THEN 1 ELSE 0 END AS IsCreator,
                       CASE WHEN EXISTS (SELECT 1 FROM Folder.Asignee a WHERE a.IdFolder = f.IdFolder AND a.IdOrgUser = @UserId) THEN 1 ELSE 0 END AS IsAssignee,
                       CASE WHEN EXISTS (SELECT 1 FROM PersonalFolders.FolderAccess x WHERE x.IdFolder = f.IdFolder AND x.IdOrgUser = @UserId) THEN 1 ELSE 0 END AS HasAccess,
                       CASE WHEN EXISTS (SELECT 1 FROM PersonalFolders.FolderAccess x WHERE x.IdFolder = f.IdFolder) THEN 1 ELSE 0 END AS IsShared,
                       NULLIF(LTRIM(RTRIM(ISNULL(u.Surname, '') + ' ' + ISNULL(u.Name, ''))), '') AS Owner,
                       (SELECT COUNT(DISTINCT fd.IdDocument) FROM Folder.FolderDocument fd WHERE fd.IdFolder = f.IdFolder) AS Count
                  FROM Folder.Folder f
                 INNER JOIN Folder.FolderTypeInstance ti ON ti.IdFolderTypeInstance = f.IdFolderTypeInstance
                 INNER JOIN Folder.FolderType t ON t.IdFolderType = ti.IdFolderType AND t.PrototypeName = @Prototype
                  LEFT JOIN Organization.OrgUser u ON u.IdOrgUser = f.CreatedByUser
                 WHERE f.IdFolder IN @Ids AND ISNULL(f.IsDeleted, 0) = 0
                """, new { UserId, Prototype, Ids }, ct));
        var limited = await settings.Bool(LimitCentral, false, ct);
        return new FolderTree(rows, relations, centralAllowed: !limited || (await reference.Role(UserId, groupId, ct)).IsAdministratorUser);
    }

    public async Task<TreePayload> Tree(int groupId, CancellationToken ct)
    {
        var t = await Load(groupId, ct);
        return new TreePayload(t.ToList(), CanCreate: true, t.CanCreateCentral);
    }

    /* ---------- content ---------- */

    private sealed class DocumentRow
    {
        public int FolderId { get; set; }
        public int CopyId { get; set; }
        public int DocumentId { get; set; }
        public int GroupId { get; set; }
        public int Type { get; set; }
        public string? Title { get; set; }
        public string? ProtocolText { get; set; }
        public DateTime? Date { get; set; }
    }

    /// <summary>The group of the copy, when the user has a role there; else the group of the request.</summary>
    private const string Documents =
        """
        SELECT DISTINCT TOP (@Take) fd.IdFolder AS FolderId, dc.IdDocumentCopy AS CopyId, d.IdDocument AS DocumentId, d.IdDocumentType AS Type, d.Title,
               CASE WHEN EXISTS (SELECT 1 FROM Organization.UserRoleGroupRelationship ur
                                  INNER JOIN Organization.OrgRole ro ON ro.IdOrgRole = ur.IdOrgRole AND ro.IsAssignable = 1
                                  WHERE ur.IdOrgUser = @UserId AND ur.IdOrgGroup = ISNULL(dc.IdOwnedByGroup, dc.IdCreatedByGroup))
                    THEN ISNULL(dc.IdOwnedByGroup, dc.IdCreatedByGroup) ELSE @GroupId END AS GroupId,
               CASE WHEN d.EnableAltProtocol = 1 THEN ab.AltProtocolText ELSE p.ProtocolText END AS ProtocolText, dc.CreationDate AS Date
          FROM Folder.FolderDocument fd
         INNER JOIN Document.DocumentCopy dc ON dc.IdDocumentCopy = fd.IdDocument
         INNER JOIN Document.Document d ON d.IdDocument = dc.IdDocument AND ISNULL(d.IsDeleted, 0) = 0
          LEFT JOIN Document.Protokollo p ON p.IdProtokollo = dc.IdProtokollo
          LEFT JOIN Document.AltProtocolBook ab ON ab.IdDocument = d.IdDocument
        """;

    private static FolderDocument Map(DocumentRow d) => new()
    {
        FolderId = d.FolderId, CopyId = d.CopyId, DocumentId = d.DocumentId, GroupId = d.GroupId, Type = d.Type, Title = d.Title ?? "",
        ProtocolText = d.ProtocolText, Date = Json.Iso(d.Date),
    };

    private sealed class FileRow
    {
        public int Id { get; set; }
        public string Path { get; set; } = "";
        public DateTime? Date { get; set; }
    }

    public async Task<ItemsPayload> Items(int groupId, int id, CancellationToken ct)
    {
        (await Load(groupId, ct)).Get(id);
        var documents = await db.Query<DocumentRow>(Documents + " WHERE fd.IdFolder = @id ORDER BY dc.CreationDate DESC", new { id, UserId, GroupId = groupId, Take = MaxItems + 1 }, ct);
        var files = await db.Query<FileRow>(
            "SELECT IdFolderFile AS Id, FileRelativePath AS Path, AttachDate AS Date FROM Folder.FolderFile WHERE IdFolder = @id AND DeletedDate IS NULL ORDER BY AttachDate",
            new { id }, ct);
        return new ItemsPayload(
            documents.Take(MaxItems).Select(Map).ToList(),
            files.Select(f => new FolderFile(f.Id, id, f.Path.Split('\\', '/')[^1], Json.Iso(f.Date))).ToList(),
            documents.Count > MaxItems);
    }

    public async Task<ItemsPayload> Search(int groupId, string? text, CancellationToken ct)
    {
        var words = (text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(5).Select(Like).ToArray();
        if (words.Length == 0) return new ItemsPayload([], [], false);
        var all = new List<DocumentRow>();
        string? W(int i) => words.ElementAtOrDefault(i);
        foreach (var Ids in (await Load(groupId, ct)).Ids.Chunk(Chunk))
        {
            if (all.Count > MaxItems) break;
            var where = string.Join(" AND ", words.Select((_, i) => $"(d.Title LIKE @W{i} ESCAPE '~' OR p.ProtocolText LIKE @W{i} ESCAPE '~' OR ab.AltProtocolText LIKE @W{i} ESCAPE '~')"));
            all.AddRange(await db.Query<DocumentRow>($"{Documents} WHERE fd.IdFolder IN @Ids AND {where} ORDER BY dc.CreationDate DESC",
                new { Ids, UserId, GroupId = groupId, Take = MaxItems + 1, W0 = W(0), W1 = W(1), W2 = W(2), W3 = W(3), W4 = W(4) }, ct));
        }
        return new ItemsPayload(all.Take(MaxItems).Select(Map).ToList(), [], all.Count > MaxItems);
    }

    /// <summary>The word as typed, anywhere in the text (`%`, `_`, `[` are not wildcards).</summary>
    internal static string Like(string word) => "%" + word.Replace("~", "~~").Replace("%", "~%").Replace("_", "~_").Replace("[", "~[") + "%";

    /* ---------- folders ---------- */

    public async Task<IdPayload> Create(CreateRequest r, CancellationToken ct)
    {
        var t = await Load(r.GroupId, ct);
        var name = (r.Name ?? "").Trim();
        if (r.ParentId is int p && !t.CanEdit(p)) throw new ApiException(FolderTree.NoRight);
        var root = r.ParentId is int parent ? t.RootOf(parent) : r.Root;
        if (r.ParentId is null && root != Roots.Personal && !(root == Roots.Central && t.CanCreateCentral)) throw new ApiException(FolderTree.NoRight);
        if (t.NameProblem(name, r.ParentId, root!) is { } problem) throw new ApiException(problem);

        var type = r.ParentId is int from ? t.Get(from).TypeInstanceId : await db.Scalar<int?>(
            """
            SELECT TOP 1 ti.IdFolderTypeInstance FROM Folder.FolderTypeInstance ti
             INNER JOIN Folder.FolderType t ON t.IdFolderType = ti.IdFolderType WHERE t.PrototypeName = @Prototype ORDER BY ti.IdFolderTypeInstance
            """, new { Prototype }, ct) ?? throw new ApiException("Δεν έχει οριστεί τύπος για τους προσωπικούς φακέλους.");
        var before = await NewestOf(name, ct);
        await classic.Create(r.GroupId, type, root == Roots.Central, name, ct);
        // From the database, not from the address of the redirect: the id is about to be moved.
        if (await NewestOf(name, ct) is not int made || made == before) throw new ApiException("Ο φάκελος δεν δημιουργήθηκε.");
        if (r.ParentId is int to)
            try
            {
                await classic.Move(r.GroupId, made, null, to, ct);
            }
            catch (ApiException)
            {
                throw new ApiException("Ο φάκελος δημιουργήθηκε, αλλά έμεινε στο πρώτο επίπεδο. Μετακινήστε τον στη θέση του.");
            }
        return new IdPayload(made);
    }

    private Task<int?> NewestOf(string name, CancellationToken ct) =>
        db.Scalar<int?>("SELECT MAX(IdFolder) FROM Folder.Folder WHERE CreatedByUser = @UserId AND FolderName = @name", new { UserId, name }, ct);

    public async Task<IdPayload> Rename(RenameRequest r, CancellationToken ct)
    {
        var t = await Load(r.GroupId, ct);
        var name = (r.Name ?? "").Trim();
        if (!t.CanEdit(r.Id)) throw new ApiException(FolderTree.NoRight);
        if (t.NameProblem(name, t.ParentOf(r.Id), t.RootOf(r.Id), r.Id) is { } problem) throw new ApiException(problem);
        await classic.Rename(r.GroupId, t.Get(r.Id), name, ct);
        return new IdPayload(r.Id);
    }

    public Task<ChangePayload> Move(FoldersRequest r, CancellationToken ct) => Each(r.Ids, async id =>
    {
        // Read again each time: one move may rule out the next (two folders of the same name).
        var t = await Load(r.GroupId, ct);
        if (t.MoveProblem(id, r.ParentId) is { } problem) throw new ApiException(problem);
        await classic.Move(r.GroupId, id, t.ParentOf(id), r.ParentId, ct);
    });

    /// <summary>Docutracks deletes only a folder without documents, so they leave it first; subfolders go before their parent.</summary>
    public Task<ChangePayload> Delete(FoldersRequest r, CancellationToken ct) => Each(r.Ids, async id =>
    {
        var t = await Load(r.GroupId, ct);
        if (t.DeleteProblem(id) is { } problem) throw new ApiException(problem);
        foreach (var f in t.BottomUp(id))
        {
            if ((await Filed(f, ct)).Count > 0) await classic.SetDocuments(r.GroupId, t.Get(f), [], ct);
            await classic.Delete(r.GroupId, UserId, f, ct);
        }
    });

    /* ---------- documents in folders ---------- */

    private Task<List<FiledRow>> Filed(int folderId, CancellationToken ct) => db.Query<FiledRow>(
        """
        SELECT fd.IdDocument AS CopyId, ISNULL(fd.IdFolderTypeDocumentKind, 0) AS KindId, dc.IdDocument AS DocumentId, ft.IdTag AS TagId
          FROM Folder.FolderDocument fd
          LEFT JOIN Document.DocumentCopy dc ON dc.IdDocumentCopy = fd.IdDocument
          LEFT JOIN Folder.FolderDocumentTag ft ON ft.IdFolderDocument = fd.IdFolderDocument
         WHERE fd.IdFolder = @folderId ORDER BY fd.IdFolderDocument
        """, new { folderId }, ct);

    private static FolderRow Editable(FolderTree t, int id) => t.CanEdit(id) ? t.Get(id) : throw new ApiException(FolderTree.NoRight);

    public async Task<ChangePayload> AddDocuments(DocumentsRequest r, CancellationToken ct)
    {
        var folder = Editable(await Load(r.GroupId, ct), r.FolderId);
        if (r.DocumentIds is not { Count: > 0 }) return await Add(r.GroupId, folder, Wanted(r), null, ct);
        var copies = await CopiesOf(r.GroupId, r.DocumentIds.Distinct().Take(MaxItems + 1).ToList(), ct);
        return await Add(r.GroupId, folder, Wanted(r with { CopyIds = [.. r.CopyIds ?? [], .. copies] }), null, ct);
    }

    public async Task<ChangePayload> RemoveDocuments(DocumentsRequest r, CancellationToken ct)
    {
        var folder = Editable(await Load(r.GroupId, ct), r.FolderId);
        return await Remove(r.GroupId, folder, Wanted(r), ct);
    }

    /// <summary>Into the target first, so a failure in between leaves the document in both and never in none.</summary>
    public async Task<ChangePayload> MoveDocuments(DocumentsRequest r, CancellationToken ct)
    {
        var t = await Load(r.GroupId, ct);
        var from = Editable(t, r.FolderId);
        var to = Editable(t, r.TargetId ?? 0);
        if (from.Id == to.Id) throw new ApiException("Βρίσκονται ήδη σε αυτόν τον φάκελο.");
        var added = await Add(r.GroupId, to, Wanted(r), from.Id, ct);
        if (added.Done.Count == 0) return added;
        var removed = await Remove(r.GroupId, from, added.Done, ct);
        return new ChangePayload(removed.Done, [.. added.Failed, .. removed.Failed]);
    }

    /// <summary>The group's copy of each document: the one it owns, else the one it created (as ViewService.Copies).</summary>
    private async Task<List<int>> CopiesOf(int GroupId, List<int> DocumentIds, CancellationToken ct)
    {
        var copies = (await db.Query<CopyRow>(
            """
            SELECT dc.IdDocumentCopy AS CopyId, dc.IdDocument AS DocumentId FROM Document.DocumentCopy dc
             WHERE dc.IdDocument IN @DocumentIds AND (dc.IdOwnedByGroup = @GroupId OR dc.IdCreatedByGroup = @GroupId)
             ORDER BY CASE WHEN dc.IdOwnedByGroup = @GroupId THEN 0 ELSE 1 END, dc.CreationDate, dc.IdDocumentCopy
            """, new { DocumentIds, GroupId }, ct)).GroupBy(c => c.DocumentId).ToDictionary(g => g.Key, g => g.First().CopyId);
        return copies.Count == DocumentIds.Count ? DocumentIds.Select(d => copies[d]).ToList()
            : throw new ApiException("Το έγγραφο δεν ανήκει στην υπηρεσία που έχετε επιλέξει.");
    }

    private static List<int> Wanted(DocumentsRequest r) =>
        (r.CopyIds ?? []).Distinct().ToList() is { Count: > 0 and <= MaxItems } ids ? ids : throw new ApiException($"Επιλέξτε από ένα έως {MaxItems} έγγραφα.");

    private sealed class CopyRow
    {
        public int CopyId { get; set; }
        public int DocumentId { get; set; }
    }

    private async Task<ChangePayload> Add(int groupId, FolderRow folder, List<int> CopyIds, int? sourceId, CancellationToken ct)
    {
        // Only what the user can already see may be filed: a document of a group of theirs, or of the folder it comes from.
        var known = (await db.Query<CopyRow>(
            """
            SELECT dc.IdDocumentCopy AS CopyId, dc.IdDocument AS DocumentId FROM Document.DocumentCopy dc
             INNER JOIN Document.Document d ON d.IdDocument = dc.IdDocument AND ISNULL(d.IsDeleted, 0) = 0
             WHERE dc.IdDocumentCopy IN @CopyIds
               AND (EXISTS (SELECT 1 FROM Organization.UserRoleGroupRelationship ur
                             INNER JOIN Organization.OrgRole ro ON ro.IdOrgRole = ur.IdOrgRole AND ro.IsAssignable = 1
                             WHERE ur.IdOrgUser = @UserId AND ur.IdOrgGroup IN (dc.IdOwnedByGroup, dc.IdCreatedByGroup)))
            """, new { CopyIds, UserId }, ct)).ToDictionary(c => c.CopyId, c => c.DocumentId);
        if (known.Count < CopyIds.Count)
            foreach (var c in await Seen(groupId, sourceId, CopyIds.Where(c => !known.ContainsKey(c)).ToList(), ct)) known[c.CopyId] = c.DocumentId;

        var kind = await db.Scalar<int?>(
            """
            SELECT TOP 1 k.IdFolderTypeDocumentKind FROM Folder.FolderTypeDocumentKind k
             INNER JOIN Folder.FolderTypeInstance ti ON ti.IdFolderType = k.IdFolderType
             WHERE ti.IdFolderTypeInstance = @TypeInstanceId ORDER BY k.IdFolderTypeDocumentKind
            """, new { folder.TypeInstanceId }, ct) ?? 0;
        var filed = await Filed(folder.Id, ct);
        var (next, change) = Adding(filed, CopyIds, known, kind, folder.Name ?? "");
        if (change.Done.Count > 0) await classic.SetDocuments(groupId, folder, next, ct);
        return change;
    }

    /// <summary>Documents that are in folders the user sees, though of groups they have no role in.</summary>
    private async Task<List<CopyRow>> Seen(int groupId, int? sourceId, List<int> CopyIds, CancellationToken ct)
    {
        var folders = sourceId is int s ? [s] : (await Load(groupId, ct)).Ids.ToList();
        var found = new List<CopyRow>();
        foreach (var Ids in folders.Chunk(Chunk))
            found.AddRange(await db.Query<CopyRow>(
                """
                SELECT DISTINCT dc.IdDocumentCopy AS CopyId, dc.IdDocument AS DocumentId FROM Folder.FolderDocument fd
                 INNER JOIN Document.DocumentCopy dc ON dc.IdDocumentCopy = fd.IdDocument
                 WHERE fd.IdFolder IN @Ids AND dc.IdDocumentCopy IN @CopyIds
                """, new { Ids, CopyIds }, ct));
        return found;
    }

    /// <summary>The new list of a folder. A document is filed once, whichever copy of it.</summary>
    internal static (List<FiledRow> Next, ChangePayload Change) Adding(List<FiledRow> filed, List<int> copyIds, IReadOnlyDictionary<int, int> known, int kind, string folder)
    {
        var next = filed.ToList();
        var change = new ChangePayload([], []);
        foreach (var copy in copyIds)
        {
            if (!known.TryGetValue(copy, out var document)) change.Failed.Add(new Failure(copy, "Το έγγραφο δεν βρέθηκε ή δεν έχετε πρόσβαση σε αυτό."));
            else if (next.Exists(d => d.DocumentId == document)) change.Failed.Add(new Failure(copy, $"Το έγγραφο υπάρχει ήδη στον φάκελο «{folder}»."));
            else
            {
                next.Add(new FiledRow { CopyId = copy, KindId = kind, DocumentId = document });
                change.Done.Add(copy);
            }
        }
        return (next, change);
    }

    private async Task<ChangePayload> Remove(int groupId, FolderRow folder, List<int> copyIds, CancellationToken ct)
    {
        var filed = await Filed(folder.Id, ct);
        var done = copyIds.Where(c => filed.Exists(d => d.CopyId == c)).ToList();
        if (done.Count > 0) await classic.SetDocuments(groupId, folder, filed.Where(d => !done.Contains(d.CopyId)).ToList(), ct);
        return new ChangePayload(done, copyIds.Except(done).Select(c => new Failure(c, "Το έγγραφο δεν είναι πια στον φάκελο.")).ToList());
    }

    /* ---------- sharing ---------- */

    public async Task<List<AccessUser>> Access(int groupId, int id, CancellationToken ct)
    {
        if (!(await Load(groupId, ct)).CanShare(id)) throw new ApiException("Μόνο ο κάτοχος του φακέλου ορίζει την κοινή χρήση.");
        var rows = await db.Query<UserRow>(
            """
            SELECT DISTINCT u.IdOrgUser AS Id, LTRIM(RTRIM(ISNULL(u.Surname, '') + ' ' + ISNULL(u.Name, ''))) AS DisplayName
              FROM PersonalFolders.FolderAccess x INNER JOIN Organization.OrgUser u ON u.IdOrgUser = x.IdOrgUser
             WHERE x.IdFolder = @id ORDER BY DisplayName
            """, new { id }, ct);
        return rows.Select(u => new AccessUser(u.Id, u.DisplayName)).ToList();
    }

    private sealed class UserRow
    {
        public int Id { get; set; }
        public string DisplayName { get; set; } = "";
    }

    public async Task<IdPayload> Share(ShareRequest r, CancellationToken ct)
    {
        if (!(await Load(r.GroupId, ct)).CanShare(r.Id)) throw new ApiException("Μόνο ο κάτοχος του φακέλου ορίζει την κοινή χρήση.");
        await classic.Share(r.GroupId, r.Id, (r.UserIds ?? []).Where(u => u > 0 && u != UserId).Distinct(), ct);
        return new IdPayload(r.Id);
    }

    /* ---------- several at once ---------- */

    /// <summary>One by one: what cannot be done says why, the rest goes on.</summary>
    private static async Task<ChangePayload> Each(List<int>? ids, Func<int, Task> work)
    {
        var change = new ChangePayload([], []);
        foreach (var id in (ids ?? []).Distinct())
            try
            {
                await work(id);
                change.Done.Add(id);
            }
            catch (ApiException e) when (e.Status != System.Net.HttpStatusCode.Unauthorized)
            {
                change.Failed.Add(new Failure(id, e.Message));
            }
        return change;
    }
}
