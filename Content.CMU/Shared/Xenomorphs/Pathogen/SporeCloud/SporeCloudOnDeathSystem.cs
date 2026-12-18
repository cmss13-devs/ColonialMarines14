using Content.Shared._RMC14.Gibbing;
using Content.Shared._RMC14.Xenonids.Hive;
using Content.Shared.Mobs;

namespace Content.Shared.CMU14.Xenomorphs.Pathogen.SporeCloud;

public sealed partial class CMUSporeCloudOnDeathSystem : EntitySystem
{
    [Dependency] private SharedXenoHiveSystem _hive = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<CMUSporeCloudOnDeathComponent, MobStateChangedEvent>(
            OnPopperDeath,
            before: [typeof(RMCGibSystem)]);
    }

    private void OnPopperDeath(Entity<CMUSporeCloudOnDeathComponent> xeno, ref MobStateChangedEvent args)
    {
        if (args.NewMobState != MobState.Dead || TerminatingOrDeleted(xeno))
            return;

        var cloud = SpawnAtPosition(xeno.Comp.CloudPrototype, Transform(xeno).Coordinates);
        _hive.SetSameHive(xeno.Owner, cloud);
    }
}