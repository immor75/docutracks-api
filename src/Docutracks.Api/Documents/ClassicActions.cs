using System.Text.RegularExpressions;

namespace Docutracks.Api.Documents;

/// <summary>
/// Which actions a document has, read from the buttons the classic UI draws for the user
/// (UIActionsHelper: every IUiAction with the result of CanExecute). v1 `document/get/formobile` knows
/// only a fixed list of 26 actions, so unassignment, freezing, opinion, approval, ΚΗΜΔΗΣ, cloning,
/// politis.gov.gr and others would never appear. If a page cannot be read, v1's list is used.
/// </summary>
public sealed partial class ClassicActions(ClassicClient classic, V1Mobile mobile, ILogger<ClassicActions> log)
{
    /// <summary>
    /// All actions of a document that is open on screen (UiViewDoc). As in the classic UI, showing the
    /// page marks the document as read, so this is never called for documents of a list.
    /// </summary>
    public Task<List<DocumentAction>> OfOpen(int documentId, int groupId, CancellationToken ct) =>
        Read(documentId, groupId, () => classic.GetPage(classic.Url("Document", groupId, $"UiViewDoc/{documentId}"), ct), massOnly: false, ct);

    /// <summary>The mass actions of a document selected in a list (Massive → UiMassiveDoc); it stays unread.</summary>
    public Task<List<DocumentAction>> OfSelected(int documentId, int groupId, CancellationToken ct) =>
        Read(documentId, groupId, () => classic.PostRead(classic.Url("Massive", groupId, ""),
            new Dictionary<string, List<string>> { ["documentIdsAsString"] = [documentId.ToString(System.Globalization.CultureInfo.InvariantCulture)] }, null, ct), massOnly: true, ct);

    private async Task<List<DocumentAction>> Read(int documentId, int groupId, Func<Task<string>> page, bool massOnly, CancellationToken ct)
    {
        try
        {
            var actions = Parse(await page(), massOnly);
            if (actions.Count > 0) return actions;
            log.LogWarning("No actions in the classic page of document {Id}; using v1", documentId);
        }
        catch (ApiException e) when (e.Status != System.Net.HttpStatusCode.Unauthorized)
        {
            log.LogWarning("Classic page of document {Id} not read ({Message}); using v1", documentId, e.Message);
        }
        var r = await mobile.Get(documentId, groupId, ct);
        return r.CanSee ? r.Actions : [];
    }

    /// <summary>
    /// `&lt;a class='t-btn uiaction CODE uiaction-child [disabled] [hiddenbyrequest [hiddenbytoggle]]' title='reason'&gt;&lt;span&gt;Name`.
    /// `hiddenbyrequest` alone: the action does not concern the user (e.g. forwarding, at the protocol
    /// itself); with `hiddenbytoggle` it is only folded under «Περισσότερα».
    /// </summary>
    internal static List<DocumentAction> Parse(string html, bool massOnly)
    {
        var list = new List<DocumentAction>();
        foreach (var a in HtmlForm.Tags(html, "a"))
        {
            if (!a.Classes.Contains("uiaction")) continue;
            if (a.Classes.Contains("hiddenbyrequest") && !a.Classes.Contains("hiddenbytoggle")) continue;
            var code = a.Classes.FirstOrDefault(c => ActionCode().IsMatch(c));
            if (code is null || list.Exists(x => x.Code == code)) continue;
            var mass = V1Mobile.Mass.Contains(code);
            if (massOnly && !mass) continue;
            var enabled = !a.Classes.Contains("disabled");
            var name = HtmlForm.Text(HtmlForm.Inner(html, a));
            list.Add(new DocumentAction
            {
                Code = code, Name = name.Length > 0 ? name : code, Enabled = enabled, Mass = mass ? true : null,
                Reason = enabled ? null : V1Mobile.Clean(a["title"])?.TrimEnd(',', ' '),
            });
        }
        return list;
    }

    /// <summary>`UiSend`, or an action of a module: `ProtocolApp_FoldersModule_UiCreateFolder`.</summary>
    [GeneratedRegex("^(?:ProtocolApp_[A-Za-z]+_)?Ui[A-Z]")] private static partial Regex ActionCode();
}
