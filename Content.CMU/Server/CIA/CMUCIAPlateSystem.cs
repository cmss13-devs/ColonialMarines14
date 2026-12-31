using Content.Shared._RMC14.Xenonids.Projectile;
using Content.Shared.CMU14.CIA;
using Content.Shared.Damage.Systems;
using Content.Shared.Examine;
using Content.Shared.Humanoid;
using Content.Shared.Inventory;
using Content.Shared.NPC.Systems;
using Content.Shared.Popups;
using Content.Shared.Projectiles;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Audio;
using Robust.Shared.Containers;

namespace Content.Server.CMU14.CIA;

public sealed partial class CMUCIAPlateSystem : EntitySystem
{
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private SharedContainerSystem _containers = default!;
    [Dependency] private NpcFactionSystem _factions = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedPopupSystem _popup = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<HumanoidProfileComponent, BeforeDamageChangedEvent>(OnHit);
        SubscribeLocalEvent<CMUCIAPlateComponent, ExaminedEvent>(OnExamine);
    }

    private void OnExamine(Entity<CMUCIAPlateComponent> ent, ref ExaminedEvent args)
    {
        args.PushMarkup(Loc.GetString("cmu-cia-durability", ("count", (int)MathF.Ceiling(ent.Comp.Durability))));
    }

    private void OnHit(Entity<HumanoidProfileComponent> ent, ref BeforeDamageChangedEvent args)
    {
        if (args.Cancelled || !TryComp<ProjectileComponent>(args.Source, out var projectile) ||
            projectile.IgnoreResistances || HasComp<XenoAcidProjectileComponent>(args.Source) ||
            !_inventory.TryGetSlotEntity(ent.Owner, "jumpsuit", out var uniform) ||
            !_containers.TryGetContainer(uniform.Value, "rmc_uniform_accessories", out var container))
            return;

        foreach (var accessory in container.ContainedEntities)
        {
            if (!TryComp<CMUCIAPlateComponent>(accessory, out var plate) || plate.Durability <= 0)
                continue;
            var damage = args.Damage.GetTotal().Float();
            if (damage <= 0)
                return;
            // CM13: even the last hit is fully stopped, and friendly fire only costs 30% durability.
            if (args.Origin is { } shooter && (shooter == ent.Owner || _factions.IsEntityFriendly(ent.Owner, shooter)))
                damage *= 0.3f;
            plate.Durability = MathF.Max(0, plate.Durability - damage);
            Dirty(accessory, plate);
            args.Cancelled = true;
            if (plate.Durability == 0)
            {
                _popup.PopupEntity(Loc.GetString("cmu-cia-shatter"), ent, ent.Owner);
                _audio.PlayPvs(new SoundPathSpecifier("/Audio/Effects/glass_break1.ogg"), ent.Owner);
            }
            else
                _audio.PlayPvs(new SoundPathSpecifier("/Audio/_RMC14/Structures/metalhit.ogg"), ent.Owner);
            return;
        }
    }
}
