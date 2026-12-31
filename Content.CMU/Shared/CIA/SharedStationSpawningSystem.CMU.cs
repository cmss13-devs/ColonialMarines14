using Content.Shared.Roles;
using Content.Shared.Storage;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Shared.Station;

public abstract partial class SharedStationSpawningSystem
{
    private sealed class RolledEquipment(StartingGearPrototype gear) : IEquipmentLoadout
    {
        public Dictionary<string, EntProtoId> Equipment { get; set; } = new(gear.Equipment);
        public List<EntProtoId> Inhand { get; set; } = new(gear.Inhand);
        public Dictionary<string, List<EntProtoId>> Storage { get; set; } = gear.Storage;
        public EntProtoId? SpareAmmo { get; } = gear.CmuSpareAmmo;
    }

    private IEquipmentLoadout CMUSelectStartingGear(EntityUid entity, StartingGearPrototype gear)
    {
        if (TryComp<CMUGearVariantComponent>(entity, out var variant) && gear.ID == variant.BaseGear.Id)
            gear = ProtoMan.Index(variant.Variant);

        if (gear.CmuGearGroups is { Count: > 0 } groups)
        {
            var total = 0;
            foreach (var weight in groups.Keys)
                total += weight;
            var roll = _random.Next(total);
            foreach (var (weight, choices) in groups)
            {
                if ((roll -= weight) >= 0)
                    continue;
                gear = ProtoMan.Index(_random.Pick(choices));
                break;
            }
        }

        if (gear.CmuEquipmentChoices == null && gear.CmuHandChoices == null && gear.CmuSpareAmmo == null)
            return gear;

        // Never mutate the shared prototype when rolling individual slots.
        var rolled = new RolledEquipment(gear);
        if (gear.CmuEquipmentChoices != null)
        {
            foreach (var (slot, choices) in gear.CmuEquipmentChoices)
                rolled.Equipment[slot] = _random.Pick(choices);
        }
        if (gear.CmuHandChoices is { Count: > 0 } hand)
            rolled.Inhand.Add(_random.Pick(hand));
        return rolled;
    }

    private void CMUFillSpareAmmo(EntityUid entity, IEquipmentLoadout loadout)
    {
        if (loadout is not RolledEquipment { SpareAmmo: { } ammo })
            return;

        // CM13 spawn_weapon stops at the first round or magazine that doesn't fit.
        var holders = new List<EntityUid>();
        foreach (var slot in new[] { "jumpsuit", "outerClothing", "back" })
        {
            if (InventorySystem.TryGetSlotEntity(entity, slot, out var holder) && HasComp<StorageComponent>(holder))
                holders.Add(holder.Value);
        }
        for (var i = 0; i < 12; i++)
        {
            var item = SpawnAtPosition(ammo, Transform(entity).Coordinates);
            if (holders.Exists(holder => _storage.Insert(holder, item, out _, playSound: false)))
                continue;
            Del(item);
            break;
        }
    }
}
