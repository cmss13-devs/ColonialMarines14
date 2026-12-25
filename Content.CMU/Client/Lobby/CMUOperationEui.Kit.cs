using System.Linq;
using Content.Shared.CMU14.Lobby;
using Robust.Shared.Prototypes;

namespace Content.Client.CMU14.Lobby;

public sealed partial class CMUOperationEui
{
    private CMUOperationKitWindow? _kit;
    private string _itemEdits = "";
    private string[]? _itemIds;

    private void SetItems(string edits)
    {
        _itemEdits = edits;
        var count = edits.Split(',', StringSplitOptions.RemoveEmptyEntries).Length;
        _ui.Customize.Text = Loc.GetString("cmu-kit-edit", ("count", count));
    }

    private void OpenKit()
    {
        _kit?.Close();
        var window = _kit = new CMUOperationKitWindow();
        var changes = _itemEdits.Split(',', StringSplitOptions.RemoveEmptyEntries).ToList();
        var slots = CMUOperationKit.Slots(_prototypes);
        var ids = _itemIds ??= _prototypes.EnumeratePrototypes<EntityPrototype>()
            .Where(p => CMUOperationKit.IsItem(p, _factory)).Select(p => p.ID).Order().ToArray();
        string[] matches = [];
        var selected = -1;
        var removal = -1;

        void Search()
        {
            window.Matches.Clear();
            window.AddItem.Disabled = true;
            selected = -1;
            var query = window.Query.Text.Trim();
            matches = ids.Where(id => id.Contains(query, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(id => id.Equals(query, StringComparison.OrdinalIgnoreCase)).Take(80).ToArray();
            foreach (var id in matches)
                window.Matches.AddItem(id).TooltipText = _prototypes.Index<EntityPrototype>(id).Name;
        }

        void RenderChanges()
        {
            window.Changes.Clear();
            window.RemoveItem.Disabled = true;
            removal = -1;
            foreach (var edit in changes)
                window.Changes.AddItem(edit).TooltipText = edit;
            window.Count.Text = Loc.GetString("cmu-kit-count", ("count", changes.Count), ("max", CMUOperationKit.MaxItems));
            window.ApplyKit.Disabled = !CMUOperationKit.Valid(string.Join(",", changes), _prototypes, _factory);
        }

        for (var i = 0; i < slots.Length; i++)
            window.Slot.AddItem(slots[i], i);
        window.Slot.SelectId(Array.IndexOf(slots, CMUOperationKit.Hand));
        window.Slot.OnItemSelected += e => window.Slot.SelectId(e.Id);
        window.Query.OnTextChanged += _ => Search();
        window.Matches.OnItemSelected += e =>
        {
            selected = e.ItemIndex;
            window.AddItem.Disabled = false;
        };
        window.Changes.OnItemSelected += e =>
        {
            removal = e.ItemIndex;
            window.RemoveItem.Disabled = false;
        };
        window.AddItem.OnPressed += _ =>
        {
            if (selected < 0 || selected >= matches.Length)
                return;
            var slot = slots[window.Slot.SelectedId];
            if (slot is not (CMUOperationKit.Hand or CMUOperationKit.Pack))
                changes.RemoveAll(edit => edit.StartsWith(slot + "=", StringComparison.Ordinal));
            if (changes.Count < CMUOperationKit.MaxItems)
                changes.Add($"{slot}={matches[selected]}");
            RenderChanges();
        };
        window.RemoveItem.OnPressed += _ =>
        {
            if (removal >= 0 && removal < changes.Count)
                changes.RemoveAt(removal);
            RenderChanges();
        };
        window.ResetKit.OnPressed += _ =>
        {
            changes.Clear();
            RenderChanges();
        };
        window.ApplyKit.OnPressed += _ =>
        {
            SetItems(string.Join(",", changes));
            window.Close();
        };
        window.OnClose += () => _kit = null;
        Search();
        RenderChanges();
        window.OpenCentered();
    }
}
