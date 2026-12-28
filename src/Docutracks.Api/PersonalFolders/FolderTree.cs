namespace Docutracks.Api.PersonalFolders;

/// <summary>A folder as it is in the database, with what the user is to it.</summary>
public sealed class FolderRow
{
    public int Id { get; set; }
    public string? Name { get; set; }
    public DateTime? Modified { get; set; }
    public int TypeInstanceId { get; set; }
    public bool IsCentral { get; set; }
    public bool IsCreator { get; set; }
    public bool IsAssignee { get; set; }
    /// <summary>«Κοινή χρήση» of this very folder with the user.</summary>
    public bool HasAccess { get; set; }
    /// <summary>«Κοινή χρήση» with anyone.</summary>
    public bool IsShared { get; set; }
    public string? Owner { get; set; }
    public int Count { get; set; }
}

public sealed class RelationRow
{
    public int ParentId { get; set; }
    public int ChildId { get; set; }
}

/// <summary>
/// The folders a user can see, with the rules of the classic module: editing as
/// EditFromPersonalFoldersModule (assignee, or shared directly or through a parent; central folders only by
/// administrators when the setting says so), sharing as ShareFolder, deleting as DeleteFolderAction (the creator).
/// The endpoints that move folders in the classic module check nothing, so the checks are here.
/// </summary>
public sealed class FolderTree
{
    public const string NoRight = "Δεν έχετε δικαίωμα αλλαγών σε αυτόν τον φάκελο.";
    public const string Missing = "Ο φάκελος δεν υπάρχει πια ή δεν έχετε πρόσβαση σε αυτόν.";

    private readonly Dictionary<int, FolderRow> rows;
    private readonly Dictionary<int, int> parents = [];
    private readonly bool centralAllowed;

    public FolderTree(IEnumerable<FolderRow> folders, IEnumerable<RelationRow> relations, bool centralAllowed)
    {
        rows = folders.DistinctBy(f => f.Id).ToDictionary(f => f.Id);
        this.centralAllowed = centralAllowed;
        // The relations allow more than one parent; the explorer shows a folder once, in the oldest.
        foreach (var r in relations)
            if (rows.ContainsKey(r.ParentId) && rows.ContainsKey(r.ChildId) && !parents.ContainsKey(r.ChildId) && !Inside(r.ParentId, r.ChildId))
                parents[r.ChildId] = r.ParentId;
    }

    public bool CanCreateCentral => centralAllowed;

    public FolderRow Get(int id) => rows.GetValueOrDefault(id) ?? throw new ApiException(Missing, code: "not_found");

    public bool Has(int id) => rows.ContainsKey(id);

    public IEnumerable<int> Ids => rows.Keys;

    public int? ParentOf(int id) => parents.TryGetValue(id, out var p) ? p : null;

    /// <summary>The folder and its parents, up to the top.</summary>
    private IEnumerable<int> Up(int id)
    {
        for (int? at = id; at is int f; at = ParentOf(f)) yield return f;
    }

    /// <summary>The folder is `ancestor` or somewhere under it.</summary>
    public bool Inside(int id, int ancestor) => Up(id).Contains(ancestor);

    public string RootOf(int id)
    {
        var top = rows[Up(id).Last()];
        return top.IsCentral ? Roots.Central : top.IsCreator || top.IsAssignee ? Roots.Personal : Roots.Shared;
    }

    public bool CanEdit(int id)
    {
        var f = Get(id);
        return (f.IsAssignee || Up(id).Any(a => rows[a].HasAccess)) && (centralAllowed || !f.IsCentral);
    }

    public bool CanDelete(int id) => Get(id).IsCreator && CanEdit(id);

    public bool CanShare(int id) => Get(id) is { IsCentral: false } f && (f.IsCreator || f.IsAssignee);

    /// <summary>The folder and everything under it, children before their parents (the order to delete in).</summary>
    public List<int> BottomUp(int id)
    {
        var children = parents.ToLookup(p => p.Value, p => p.Key);
        var list = new List<int>();
        void Walk(int at)
        {
            foreach (var c in children[at]) Walk(c);
            list.Add(at);
        }
        Walk(id);
        return list;
    }

    public string? NameProblem(string name, int? parentId, string root, int? self = null)
    {
        if (name.Length == 0) return "Γράψτε ένα όνομα.";
        if (name.Length > 250) return "Το όνομα είναι πολύ μεγάλο (έως 250 χαρακτήρες).";
        var same = rows.Values.Any(f => f.Id != self && ParentOf(f.Id) == parentId && RootOf(f.Id) == root
                                        && string.Equals(f.Name?.Trim(), name, StringComparison.CurrentCultureIgnoreCase));
        return same ? $"Υπάρχει ήδη φάκελος με το όνομα «{name}» εδώ." : null;
    }

    /// <summary>Why the folder cannot go into `parentId` (null: the top of its root), or null.</summary>
    public string? MoveProblem(int id, int? parentId)
    {
        if (!Has(id)) return Missing;
        if (!CanEdit(id)) return NoRight;
        var root = RootOf(id);
        if (parentId is int p)
        {
            if (!Has(p)) return Missing;
            if (!CanEdit(p)) return NoRight;
            if (Inside(p, id)) return "Ένας φάκελος δεν μπαίνει μέσα στον εαυτό του.";
            if (RootOf(p) != root) return "Οι φάκελοι μετακινούνται μόνο μέσα στην ίδια ενότητα.";
        }
        // At the top it must still be the user's own, or it would disappear from what they see.
        else if (root == Roots.Shared || (root == Roots.Personal && Get(id) is { IsCreator: false, IsAssignee: false }))
            return "Ο φάκελος ανήκει σε άλλον χρήστη και μένει μέσα στον κοινόχρηστο φάκελο.";
        return ParentOf(id) == parentId ? "Βρίσκεται ήδη εκεί." : NameProblem((Get(id).Name ?? "").Trim(), parentId, root, id);
    }

    /// <summary>Why the folder cannot be deleted with what is under it, or null.</summary>
    public string? DeleteProblem(int id)
    {
        if (!Has(id)) return Missing;
        if (!CanDelete(id)) return "Μόνο όποιος δημιούργησε τον φάκελο μπορεί να τον διαγράψει.";
        var other = BottomUp(id).FirstOrDefault(f => !CanDelete(f));
        return other == 0 ? null : $"Ο υποφάκελος «{Get(other).Name}» δημιουργήθηκε από άλλον χρήστη. Μετακινήστε τον πρώτα.";
    }

    public List<Folder> ToList() => rows.Values.Select(f => new Folder
    {
        Id = f.Id, ParentId = ParentOf(f.Id), Root = RootOf(f.Id), Name = f.Name ?? "", Modified = Json.Iso(f.Modified), Count = f.Count,
        Shared = f.IsShared, Owner = f.Owner, CanEdit = CanEdit(f.Id), CanDelete = CanDelete(f.Id), CanShare = CanShare(f.Id),
    }).OrderBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
}
