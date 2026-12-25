using System.Linq;
using Content.Shared.CMU14.Lobby;
using Content.Shared.Roles;
using Robust.Client.GameObjects;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Prototypes;

namespace Content.Client.CMU14.Lobby;

public sealed partial class CMUOperationEui
{
    [Dependency] private IEntityManager _entities = default!;
    private SpriteSystem Sprites => _entities.System<SpriteSystem>();
    private CMUOperationKitWindow? _kit;
    private string _itemEdits = "";
    private string[]? _itemIds;

    private void SetItems(string edits)
    {
        _itemEdits = edits;
        PreviewGear();
        var count = edits.Split(',', StringSplitOptions.RemoveEmptyEntries).Length;
        _ui.Customize.Text = Loc.GetString("cmu-kit-edit", ("count", count));
    }

    private void PreviewGear()
    {
        var id = Selected(_ui.Gear, _gear);
        if (id.Length == 0 && _job.Length > 0 && _prototypes.TryIndex<JobPrototype>(_job, out var job))
            id = job.StartingGear?.Id ?? "";
        StartingGearPrototype? basis = null;
        if (id.Length > 0)
            _prototypes.TryIndex<StartingGearPrototype>(id, out basis);
        var gear = CMUOperationKit.Apply(basis, _itemEdits);
        var items = _itemEdits.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(edit => edit.Split('=')[1])
            .Concat(gear.Equipment.Values.Select(item => item.Id)).Concat(gear.Inhand.Select(item => item.Id));
        CMUKitIcons.Fill(_ui.GearIcons, items, Sprites, _prototypes);
        _ui.Gear.ToolTip = id;
    }

    private void OpenKit()
    {
        _kit?.Close();
        var window = _kit = new CMUOperationKitWindow();
        var changes = _itemEdits.Split(',', StringSplitOptions.RemoveEmptyEntries).ToList();
        var slots = CMUOperationKit.Slots(_prototypes);
        var ids = _itemIds ??= _prototypes.EnumeratePrototypes<EntityPrototype>()
            .Where(p => CMUOperationKit.IsItem(p, _factory)).Select(p => p.ID).Order().ToArray();
        var catalog = ids.Select(id => _prototypes.Index<EntityPrototype>(id)).ToArray();
        EntityPrototype[] matches = [];
        var selected = -1;
        var removal = -1;

        void Search()
        {
            window.Matches.Clear();
            window.AddItem.Disabled = true;
            selected = -1;
            var query = window.Query.Text.Trim();
            matches = catalog.Where(item => item.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    item.ID.Contains(query, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(item => item.ID.Equals(query, StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(item => item.Name.StartsWith(query, StringComparison.OrdinalIgnoreCase))
                .ThenBy(item => item.Name).Take(60).ToArray();
            foreach (var item in matches)
                AddItem(window.Matches, item, "");
        }

        void AddItem(ItemList list, EntityPrototype item, string prefix)
        {
            var icon = Sprites.GetPrototypeIcon(item).Default;
            var name = string.IsNullOrWhiteSpace(item.Name) ? Readable(item.ID) : item.Name;
            var scale = Math.Min(1f, 32f / Math.Max(1, Math.Max(icon.Width, icon.Height)));
            list.AddItem(Short(prefix + name, 35), icon, iconScale: scale).TooltipText = $"{name} · {item.ID}";
        }

        void RenderChanges()
        {
            window.Changes.Clear();
            window.RemoveItem.Disabled = true;
            removal = -1;
            foreach (var edit in changes)
            {
                var parts = edit.Split('=');
                AddItem(window.Changes, _prototypes.Index<EntityPrototype>(parts[1]), Readable(parts[0]) + " · ");
            }
            window.Count.Text = Loc.GetString("cmu-kit-count", ("count", changes.Count), ("max", CMUOperationKit.MaxItems));
            window.ApplyKit.Disabled = !CMUOperationKit.Valid(string.Join(",", changes), _prototypes, _factory);
        }

        for (var i = 0; i < slots.Length; i++)
            window.Slot.AddItem(Readable(slots[i]), i);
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
                changes.Add($"{slot}={matches[selected].ID}");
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

internal static class CMUKitIcons
{
    public static void Fill(BoxContainer row, IEnumerable<string> items, SpriteSystem sprites, IPrototypeManager prototypes)
    {
        row.RemoveAllChildren();
        foreach (var id in items.Distinct().Take(9))
        {
            if (!prototypes.TryIndex<EntityPrototype>(id, out var item))
                continue;
            row.AddChild(new TextureRect
            {
                Texture = sprites.GetPrototypeIcon(item).Default,
                CanShrink = true,
                Stretch = TextureRect.StretchMode.KeepAspectCentered,
                SetSize = new(32, 32),
                ToolTip = $"{item.Name} · {item.ID}",
                MouseFilter = Control.MouseFilterMode.Stop,
            });
        }
        row.Visible = row.ChildCount > 0;
    }
}
