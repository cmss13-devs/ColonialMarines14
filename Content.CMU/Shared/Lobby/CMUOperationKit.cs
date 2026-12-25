using System.Linq;
using Content.Shared.Inventory;
using Content.Shared.Item;
using Content.Shared.Roles;
using Robust.Shared.Prototypes;

namespace Content.Shared.CMU14.Lobby;

/// <summary>Per-job edits are stored alongside the roster, never on the shared gear prototype.</summary>
public static class CMUOperationKit
{
    public const string Hand = "hand";
    public const string Pack = "pack";
    public const int MaxItems = 24;

    public static string[] Slots(IPrototypeManager prototypes) =>
        prototypes.Index<InventoryTemplatePrototype>("human").Slots.Select(slot => slot.Name)
            .Where(name => name != "id").Append(Hand).Append(Pack).ToArray();

    public static bool IsItem(EntityPrototype prototype, IComponentFactory factory) =>
        !prototype.Abstract && prototype.TryComp(out ItemComponent? _, factory);

    public static bool Valid(string? edits, IPrototypeManager prototypes, IComponentFactory factory)
    {
        if (edits is not { Length: <= 1536 })
            return false;
        if (edits.Length == 0)
            return true;

        var entries = edits.Split(',');
        if (entries.Length > MaxItems)
            return false;

        var slots = Slots(prototypes);
        var equipped = new HashSet<string>();
        foreach (var entry in entries)
        {
            var parts = entry.Split('=');
            if (parts.Length != 2 || !slots.Contains(parts[0]) ||
                (parts[0] is not (Hand or Pack) && !equipped.Add(parts[0])) ||
                parts[1].Length is 0 or > 128 || !prototypes.TryIndex<EntityPrototype>(parts[1], out var prototype) ||
                !IsItem(prototype, factory))
                return false;
        }
        return true;
    }

    // Called only for a server-validated plan. Clone nested storage lists so repeated spawns stay independent.
    public static StartingGearPrototype Apply(StartingGearPrototype? basis, string edits)
    {
        var gear = new StartingGearPrototype();
        if (basis != null)
        {
            gear.Equipment = new(basis.Equipment);
            gear.Inhand = new(basis.Inhand);
            foreach (var (name, contents) in basis.Storage)
                gear.Storage[name] = new(contents);
        }

        foreach (var entry in edits.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = entry.Split('=');
            var slot = parts[0];
            var item = new EntProtoId(parts[1]);
            if (slot == Hand)
                gear.Inhand.Add(item);
            else if (slot == Pack)
            {
                if (!gear.Storage.TryGetValue("back", out var contents))
                    gear.Storage["back"] = contents = new();
                contents.Add(item);
            }
            else
                gear.Equipment[slot] = item;
        }
        return gear;
    }
}
