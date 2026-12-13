using Content.Shared._RMC14.Synth;
using Content.Shared._RMC14.Xenonids;
using Content.Shared.CMU14.GasMask;
using Content.Shared.CMU14.Vehicle.Flood;
using Content.Shared.CMU14.Traits.Phobias;
using Content.Shared.IdentityManagement;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Player;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server.CMU14.Water;

/// <summary>
/// Warns players standing in <see cref="CMUDrowningWaterComponent"/> water that they are drowning: the water's own
/// suffocation damage is otherwise easy to miss.
/// </summary>
public sealed class CMUDrowningWaterSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly SharedPhysicsSystem _physics = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly SharedGasMaskSystem _gasMask = default!;
    [Dependency] private readonly CMUSharedDrowningWaterSystem _cover = default!;

    private static readonly TimeSpan CheckEvery = TimeSpan.FromSeconds(1);

    private readonly Dictionary<EntityUid, TimeSpan> _nextWarning = new();
    private TimeSpan _nextCheck;

    public override void Update(float frameTime)
    {
        var now = _timing.CurTime;
        if (now < _nextCheck)
            return;

        _nextCheck = now + CheckEvery;

        var query = EntityQueryEnumerator<CMUDrowningWaterComponent>();
        while (query.MoveNext(out var uid, out var water))
        {
            // Walking over it on a catwalk or bridge span keeps your head well above it.
            if (_cover.IsBridged(uid))
                continue;

            foreach (var contact in _physics.GetContactingEntities(uid, approximate: true))
            {
                if (!HasComp<ActorComponent>(contact) ||
                    !_mobState.IsAlive(contact) ||
                    HasComp<XenoComponent>(contact) ||
                    HasComp<SynthComponent>(contact) ||
                    HasComp<CMUCantSwimComponent>(contact) ||
                    _gasMask.IsBreathingOxygenInternals(contact) ||
                    _nextWarning.TryGetValue(contact, out var next) && now < next)
                {
                    continue;
                }

                // Just gone under: say so once, then keep reminding them while they stay down.
                var fresh = !_nextWarning.ContainsKey(contact);
                _nextWarning[contact] = now + water.WarnEvery;
                if (fresh)
                {
                    _popup.PopupEntity(Loc.GetString("cmu-drowning-water-under"), contact, contact, PopupType.LargeCaution);
                    continue;
                }

                var n = _random.Next(1, 4);
                _popup.PopupEntity(Loc.GetString($"cmu-drowning-water-self-{n}"), contact, contact, PopupType.LargeCaution);
                if (_random.Prob(0.5f))
                {
                    _popup.PopupEntity(Loc.GetString($"cmu-drowning-water-others-{_random.Next(1, 3)}", ("target", Identity.Entity(contact, EntityManager))),
                        contact, Filter.PvsExcept(contact), true, PopupType.MediumCaution);
                }
            }
        }

        // Forget anyone who has been out of the water a little while, so going back under warns them afresh.
        foreach (var (ent, next) in _nextWarning)
        {
            if (now - next > CheckEvery * 2)
                _nextWarning.Remove(ent);
        }
    }
}
