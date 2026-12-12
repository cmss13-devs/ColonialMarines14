using Content.Shared.CMU14.Threats.Mobs.Biomorph;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server.CMU14.Threats.Mobs.Biomorph;

/// <summary>
///     Each flesh nest independently spawns one non-mimic abomination on its
///     own fixed randomized 3–5 minute interval.
/// </summary>
public sealed partial class BiomorphNestSpawnSystem : EntitySystem
{
    [Dependency] private IRobustRandom _random = default!;

    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    public const int MinNestIntervalSeconds = 180;
    public const int MaxNestIntervalSeconds = 300;

    public static readonly EntProtoId[] SpawnPool =
    {
        "AU14BiomorphSpider",
        "AU14BiomorphGrunt",
        "AU14BiomorphSkitter"
    };

    public override void Initialize()
    {
        SubscribeLocalEvent<BiomorphFleshNestComponent, ComponentStartup>(OnNestStartup);
    }

    private void OnNestStartup(Entity<BiomorphFleshNestComponent> ent, ref ComponentStartup args)
    {
        ent.Comp.SpawnInterval = TimeSpan.FromSeconds(
            _random.Next(MinNestIntervalSeconds, MaxNestIntervalSeconds + 1));
        ent.Comp.NextSpawnAt = _timing.CurTime + ent.Comp.SpawnInterval;
        Dirty(ent);
    }

    public override void Update(float frameTime)
    {
        TimeSpan now = _timing.CurTime;

        EntityQueryEnumerator<BiomorphFleshNestComponent> query
            = EntityQueryEnumerator<BiomorphFleshNestComponent>();
        while (query.MoveNext(out EntityUid uid, out BiomorphFleshNestComponent? nest))
        {
            if (nest.NextSpawnAt > now)
                continue;

            EntProtoId proto = _random.Pick(SpawnPool);
            MapCoordinates coords = _transform.GetMapCoordinates(uid);
            Spawn(proto, coords);

            nest.NextSpawnAt = now + nest.SpawnInterval;
            Dirty(uid, nest);
        }
    }
}
