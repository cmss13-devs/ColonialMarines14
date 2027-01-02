using Content.Shared._RMC14.Xenonids.Weeds;
using Content.Shared.Movement.Systems;
using Robust.Client.Physics;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Events;
using Robust.Shared.Physics.Systems;

namespace Content.Client._RMC14.Xenonids.Weeds;

public sealed partial class XenoWeedsSystem
{
    [Dependency] private MovementSpeedModifierSystem _cmuSpeed = default!;
    [Dependency] private SharedBroadphaseSystem _cmuBroadphase = default!;
    [Dependency] private SharedPhysicsSystem _cmuPhysics = default!;

    private void CMUInitializeWeedContacts()
    {
        SubscribeLocalEvent<XenoWeedsComponent, PreventCollideEvent>(CMUFilterRemoteWeeds);
        SubscribeLocalEvent<PredictedPhysicsComponent, ComponentStartup>(CMURefreshWeedContacts);
        SubscribeLocalEvent<PredictedPhysicsComponent, ComponentShutdown>(CMURefreshWeedContacts);
    }

    private void CMUFilterRemoteWeeds(Entity<XenoWeedsComponent> ent, ref PreventCollideEvent args)
    {
        // Only the ordinary floor weed trigger. Leave resin, special weeds,
        // projectiles, physical obstacles and all locally simulated actors alone.
        if (!args.Cancelled && !args.OurFixture.Hard && args.OurBody.BodyType == BodyType.Static &&
            Prototype(ent.Owner)?.ID == "XenoWeeds" &&
            _cmuSpeed.CMUUsesServerWeedContacts(args.OtherEntity, args.OtherBody))
            args.Cancelled = true;
    }

    private void CMURefreshWeedContacts<T>(Entity<PredictedPhysicsComponent> ent, ref T args)
    {
        // The prediction tag changes after the engine sets Predict. Only touch
        // fixtures when control actually changes, not on every prediction check.
        if (TerminatingOrDeleted(ent.Owner) || !HasComp<AffectableByWeedsComponent>(ent.Owner) ||
            !_physicsQuery.TryComp(ent.Owner, out var body) || !body.CanCollide ||
            body.BodyType != BodyType.KinematicController ||
            !TryComp(ent.Owner, out FixturesComponent? fixtures))
            return;

        // An asleep actor and a static sensor cannot start touching until one
        // wakes. A player can take control or start pulling while stationary.
        if (body.Predict && !body.Awake)
            _cmuPhysics.SetAwake((ent.Owner, body), true);

        foreach (var fixture in fixtures.Fixtures.Values)
            _cmuBroadphase.Refilter(ent.Owner, fixture);
    }
}
