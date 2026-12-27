using Content.Shared._RMC14.Slow;
using Content.Shared._RMC14.Xenonids.Hive;
using Content.Shared.Standing;
using Content.Shared.Weapons.Melee.Events;

namespace Content.Shared.CMU14.Xenomorphs.Pathogen.Neophyte;

public sealed partial class CMUXenoDownedSlashSlowSystem : EntitySystem
{
    [Dependency] private readonly SharedXenoHiveSystem _hive = default!;
    [Dependency] private readonly StandingStateSystem _standing = default!;
    [Dependency] private readonly RMCSlowSystem _slow = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<CMUXenoDownedSlashSlowComponent, MeleeHitEvent>(OnMeleeHit);
    }

    private void OnMeleeHit(Entity<CMUXenoDownedSlashSlowComponent> ent, ref MeleeHitEvent args)
    {
        if (!args.IsHit || args.Handled || ent.Comp.SlowDuration <= TimeSpan.Zero)
            return;

        foreach (var target in args.HitEntities)
        {
            if (target == ent.Owner || _hive.FromSameHiveOrAlly(ent.Owner, target))
                continue;

            if (!_standing.IsDown(target))
                continue;

            _slow.TrySlowdown(target, ent.Comp.SlowDuration, refresh: true);
        }
    }
}
