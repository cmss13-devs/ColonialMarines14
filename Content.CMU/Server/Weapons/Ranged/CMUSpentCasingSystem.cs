using Content.Shared.CMU14.Weapons.Ranged;
using Content.Shared.CMU14.ZLevels.Core.Components;
using Content.Shared.CCVar;
using Content.Shared.Throwing;
using Robust.Shared.Configuration;
using Robust.Shared.Containers;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Timing;

namespace Content.Server.CMU14.Weapons.Ranged;

/// <summary>
/// Settle spent brass after its throw and keep the item and forensic evidence
/// until the normal cleanup deadline. Stored and falling cases are left alone.
/// </summary>
public sealed partial class CMUSpentCasingSystem : EntitySystem
{
    [Dependency] private SharedContainerSystem _containers = default!;
    [Dependency] private SharedPhysicsSystem _physics = default!;
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IGameTiming _timing = default!;

    private static readonly TimeSpan SweepInterval = TimeSpan.FromSeconds(5);

    // The sweep also catches manual ejections and cases that crossed floors.
    private static readonly TimeSpan StripDelay = TimeSpan.FromSeconds(3);

    private readonly HashSet<EntityUid> _landed = new();
    private TimeSpan _nextSweep;

    public override void Initialize()
    {
        base.Initialize();
        _nextSweep = _timing.CurTime + SweepInterval;
        SubscribeLocalEvent<CMUSpentCasingComponent, StopThrowEvent>(OnStopThrow);
    }

    private void OnStopThrow(Entity<CMUSpentCasingComponent> ent, ref StopThrowEvent args)
    {
        // Do not rebuild physics contacts from inside a collision/throw callback.
        _landed.Add(ent.Owner);
    }

    private void Settle(EntityUid uid)
    {
        if (!TryComp(uid, out PhysicsComponent? body) ||
            (body.BodyType == BodyType.Static && !body.CanCollide) ||
            HasComp<ThrownItemComponent>(uid) || HasComp<CMUZFallingComponent>(uid))
            return;

        // Retain fixtures for clients applying the body-type change.
        _physics.SetBodyType(uid, BodyType.Static, body: body);
        _physics.SetCanCollide(uid, false, body: body);
    }

    public override void Update(float frameTime)
    {
        if (_landed.Count != 0)
        {
            if (_cfg.GetCVar(CCVars.SpentCasingDespawnTime) > 0)
            {
                foreach (var uid in _landed)
                {
                    if (HasComp<CMUSpentCasingComponent>(uid) && !_containers.IsEntityInContainer(uid))
                        Settle(uid);
                }
            }
            _landed.Clear();
        }

        if (_timing.CurTime < _nextSweep)
            return;

        _nextSweep += SweepInterval;

        var despawn = TimeSpan.FromSeconds(_cfg.GetCVar(CCVars.SpentCasingDespawnTime));
        if (despawn <= TimeSpan.Zero)
            return;

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<CMUSpentCasingComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (_containers.IsEntityInContainer(uid))
                continue;

            var age = now - comp.EjectedAt;
            if (age >= despawn)
                QueueDel(uid);
            else if (age >= StripDelay)
                Settle(uid);
        }
    }
}
