using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Docutracks.Api.Documents;

/// <summary>
/// UiEditSignatures.cshtml: the signers of a draft on its way. Which signatures are fixed (given,
/// skipped, next in turn) and which groups of signers can still change comes from the page.
/// </summary>
internal static class SignaturesForm
{
    public const string Code = "UiEditSignatures";
    private const string D = "CurrentDocument.";
    public const string Finals = "FinalSigners", Ratifiers = "Ratifiers", Cosigners = "ExtraCosigners", Authors = "CoAuthors";

    /// <summary>`if (true) { $('#usersignatures …` : the page disables the button of these signers.</summary>
    private static bool On(string html, string next) =>
        Regex.IsMatch(html, $@"if\s*\(true\)\s*\{{\s*{Regex.Escape(next)}", RegexOptions.CultureInvariant);

    public static bool AuthorsFixed(string html) => On(html, "$('#coauthorsignatures");
    public static bool CosignersFixed(string html) => On(html, "$('#endorsements");
    public static bool FinalsFixed(string html) => On(html, "$('#usersignatures");
    public static bool SingleFinal(string html) => On(html, "dv.utils.orgtreeview.lockSingleSelection");
    public static bool HasRatifiers(string html) => html.Contains("id='ratifierSignatures'", StringComparison.Ordinal) || html.Contains("id=\"ratifierSignatures\"", StringComparison.Ordinal);

    /// <summary>`disableCalculation` of the page: only the final signatures are calculated again.</summary>
    public static bool OnlyFinals(string html) => AuthorsFixed(html) && CosignersFixed(html);

    /// <summary>
    /// The ids of the signatures that stay. The page writes authors under the name of the endorsements
    /// («Cosignatures.Group.Id»), in their own block further down.
    /// </summary>
    public static HashSet<int> Locked(string html, string key)
    {
        var authorsAt = html.IndexOf("id=\"coauthorsignatures\"", StringComparison.Ordinal);
        var name = key switch { Finals => "Signatures.Group.Id", Ratifiers => "RatifierSignatures.Group.Id", _ => "Cosignatures.Group.Id" };
        return HtmlForm.Inputs(html, name)
            .Where(i => key switch { Cosigners => authorsAt < 0 || i.Index < authorsAt, Authors => authorsAt >= 0 && i.Index > authorsAt, _ => true })
            .Select(i => int.TryParse(i["value"], out var id) ? id : 0).Where(id => id > 0).ToHashSet();
    }

    public static string ExternalSigners(string html) =>
        HtmlForm.Tags(html, "textarea").FirstOrDefault(t => t["name"] == D + "ExternalSignatures") is { } t
            ? System.Net.WebUtility.HtmlDecode(HtmlForm.Inner(html, t)).Trim() : "";

    /// <summary>What the form posts, without the calculated chain (ClassicWriter adds it).</summary>
    public static RazorFields Fields(string html, int groupId, int documentId, Dictionary<string, JsonElement> v)
    {
        var f = new RazorFields();
        f.Add("lastUpdatedAt", RazorFields.Text(v, "LastUpdatedAt") ?? HtmlForm.Value(html, "lastUpdatedAt"));
        f.Add("SkipServerTimestamp", "false").Add("id", documentId).Add("ExecContext.CurrentGroupId", groupId);
        foreach (var name in new[] { "Type.Id", "Kind.Id", "SelectedKindId" }) f.Add(D + name, HtmlForm.Value(html, D + name));
        static string Group(PersonValue p) => p.GroupId.ToString(CultureInfo.InvariantCulture);
        f.AddAll(D + "Signatures.ToSign.Id", RazorFields.List<PersonValue>(v, Finals).Select(Group));
        f.Add(D + "ExternalSignatures", RazorFields.Has(v, "ExternalSigners") ? RazorFields.Text(v, "ExternalSigners") : ExternalSigners(html));
        if (HasRatifiers(html)) f.AddAll(D + "RatifierSignatures.ToSign.Id", RazorFields.List<PersonValue>(v, Ratifiers).Select(Group));
        f.AddAll(D + "Cosignatures.ToSign.Id", RazorFields.List<PersonValue>(v, Cosigners).Select(Group));
        f.AddAll(D + "CoAuthorsWithSignature.Signator.Id", RazorFields.List<PersonValue>(v, Authors).Where(p => p.UserId is not null).Select(RazorFields.UserInGroup));
        return f;
    }

    /// <summary>Fixed signatures must still be there; the diagram would drop them without a word.</summary>
    public static string? Missing(string html, Dictionary<string, JsonElement> v)
    {
        if (RazorFields.List<PersonValue>(v, Finals).Count == 0) return "Δεν έχει επιλεγεί τελικός υπογράφων.";
        foreach (var key in new[] { Finals, Ratifiers, Cosigners, Authors })
        {
            if (key == Ratifiers && !HasRatifiers(html)) continue;
            var people = RazorFields.List<PersonValue>(v, key);
            var sent = people.Select(p => key == Authors ? p.UserId ?? 0 : p.GroupId).ToHashSet();
            if (!Locked(html, key).IsSubsetOf(sent)) return "Οι υπογραφές που έχουν ήδη δοθεί, ή είναι οι επόμενες στη σειρά, δεν αφαιρούνται.";
        }
        return null;
    }
}
