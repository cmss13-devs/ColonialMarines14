using Content.Shared._RMC14.CameraShake;
using Content.Shared._RMC14.Shields;
using Content.Shared._RMC14.Slow;
using Content.Shared._RMC14.Stun;
using Content.Shared._RMC14.Xenonids;
using Content.Shared._RMC14.Xenonids.Plasma;
using Content.Shared._RMC14.Xenonids.Rotate;
using Content.Shared.ActionBlocker;
using Content.Shared.Coordinates;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.DoAfter;
using Content.Shared.Effects;
using Content.Shared.FixedPoint;
using Content.Shared.Interaction;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Events;
using Content.Shared.Popups;
using Content.Shared.Stunnable;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Shared.CMU14.Xenomorphs.Pathogen.Cyclone;

public sealed partial class CMUXenoCycloneSystem : EntitySystem
{
    [Dependency] private ActionBlockerSystem _actionBlocker = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private RMCCameraShakeSystem _cameraShake = default!;
    [Dependency] private SharedColorFlashEffectSystem _colorFlash = default!;
    [Dependency] private DamageableSystem _damageable = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private INetManager _net = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private SharedDoAfterSystem _doAfter = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private RMCSizeStunSystem _size = default!;
    [Dependency] private RMCSlowSystem _slow = default!;
    [Dependency] private SharedStunSystem _stun = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private XenoPlasmaSystem _xenoPlasma = default!;
    [Dependency] private XenoShieldSystem _xenoShield = default!;
    [Dependency] private XenoSystem _xeno = default!;
    [Dependency] private XenoRotateSystem _rotate = default!;
    [Dependency] private SharedInteractionSystem _interact = default!;

    private readonly HashSet<Entity<MobStateComponent>> _hits = new();

    public override void Initialize()
    {
        SubscribeLocalEvent<CMUXenoCycloneComponent, CMUXenoCycloneActionEvent>(OnAction);
        SubscribeLocalEvent<CMUXenoCycloneComponent, CMUXenoCycloneDoAfterEvent>(OnDoAfter);
        SubscribeLocalEvent<CMUXenoCycloneWindupComponent, UpdateCanMoveEvent>(OnWindupCanMove);
        SubscribeLocalEvent<CMUXenoCycloneWindupComponent, ComponentStartup>(OnWindupStartup);
        SubscribeLocalEvent<CMUXenoCycloneWindupComponent, ComponentShutdown>(OnWindupShutdown);
        SubscribeLocalEvent<CMUXenoCycloneWindupComponent, MobStateChangedEvent>(OnWindupMobStateChanged);
    }

    private void OnWindupCanMove(Entity<CMUXenoCycloneWindupComponent> ent, ref UpdateCanMoveEvent args)
    {
        if (ent.Comp.LifeStage > ComponentLifeStage.Running)
            return;

        args.Cancel();
    }

    private void OnWindupStartup(Entity<CMUXenoCycloneWindupComponent> ent, ref ComponentStartup args)
    {
        _actionBlocker.UpdateCanMove(ent);
    }

    private void OnWindupShutdown(Entity<CMUXenoCycloneWindupComponent> ent, ref ComponentShutdown args)
    {
        _actionBlocker.UpdateCanMove(ent);
    }

    private void OnWindupMobStateChanged(Entity<CMUXenoCycloneWindupComponent> ent, ref MobStateChangedEvent args)
    {
        if (args.NewMobState != MobState.Alive)
            RemCompDeferred<CMUXenoCycloneWindupComponent>(ent);
    }

    private void OnAction(Entity<CMUXenoCycloneComponent> xeno, ref CMUXenoCycloneActionEvent args)
    {
        if (args.Handled)
            return;

        if (xeno.Comp.PlasmaCost > 0f &&
            !_xenoPlasma.TryRemovePlasmaPopup((xeno.Owner, null), xeno.Comp.PlasmaCost))
        {
            return;
        }

        args.Handled = true;

        _audio.PlayPredicted(xeno.Comp.WindupSound, xeno, xeno);

        _popup.PopupEntity(
            Loc.GetString("cmu14-xeno-cyclone-charge"),
            Loc.GetString("cmu14-xeno-cyclone-charge-others", ("xeno", xeno.Owner)),
            xeno, xeno, PopupType.MediumCaution);

        if (xeno.Comp.ImmobilizeDuringWindup)
            EnsureComp<CMUXenoCycloneWindupComponent>(xeno);

        if (xeno.Comp.CycleShieldValue > 0f && _net.IsServer)
        {
            var cycles = Math.Max(1, xeno.Comp.ExtraCycles);
            var totalShield = FixedPoint2.New(xeno.Comp.CycleShieldValue * cycles);
            var reduction = TimeSpan.FromSeconds(Math.Min(0.5 * cycles, 2.0));
            var totalDuration = xeno.Comp.CycleShieldDuration * cycles - reduction;
            if (totalDuration < TimeSpan.FromSeconds(1))
                totalDuration = TimeSpan.FromSeconds(1);

            _xenoShield.ApplyShield(
                xeno.Owner,
                XenoShieldSystem.ShieldType.Generic,
                totalShield,
                duration: totalDuration,
                decay: totalShield.Double() * 100.0,
                maxShield: totalShield.Double());
        }

        var doAfter = new DoAfterArgs(EntityManager, xeno, xeno.Comp.ActivationDelay,
            new CMUXenoCycloneDoAfterEvent(), xeno)
        {
            BreakOnMove = false,
            BreakOnDamage = false,
            BlockDuplicate = true,
        };

        if (!_doAfter.TryStartDoAfter(doAfter))
        {
            RemComp<CMUXenoCycloneWindupComponent>(xeno);
            _actionBlocker.UpdateCanMove(xeno);
        }
    }

    private void OnDoAfter(Entity<CMUXenoCycloneComponent> xeno, ref CMUXenoCycloneDoAfterEvent args)
    {
        RemComp<CMUXenoCycloneWindupComponent>(xeno);
        _actionBlocker.UpdateCanMove(xeno);

        if (args.Cancelled || args.Handled || _mobState.IsDead(xeno))
            return;

        args.Handled = true;

        // Execute the first cycle as a series of rapid spin ticks
        ExecuteCycleSpins(xeno, xeno.Comp.BaseRange, xeno.Comp.BaseDamage,
            xeno.Comp.SpinsPerCycle, firstCycle: true);
    }

    /// <summary>
    /// Schedules SpinCount spin ticks spaced SpinInterval apart.
    /// After the last tick, checks if extra cycles should fire.
    /// </summary>
    private bool IsIncapacitatedForCyclone(EntityUid xeno)
    {
        return TerminatingOrDeleted(xeno) ||
               _mobState.IsIncapacitated(xeno) ||
               HasComp<StunnedComponent>(xeno) ||
               HasComp<KnockedDownComponent>(xeno);
    }

    private void ExecuteCycleSpins(
        Entity<CMUXenoCycloneComponent> xeno,
        float range,
        float totalDamage,
        int spinCount,
        bool firstCycle)
    {
        var damagePerSpin = totalDamage / spinCount;
        var targets = firstCycle ? new HashSet<EntityUid>() : null;

        for (var i = 0; i < spinCount; i++)
        {
            var spinIndex = i;
            var isLastSpin = spinIndex == spinCount - 1;
            var delay = xeno.Comp.SpinInterval * spinIndex;

            Timer.Spawn(delay, () =>
            {
                if (IsIncapacitatedForCyclone(xeno))
                    return;

                SpinHit(xeno, range, damagePerSpin, targets,
                    firstCycle: firstCycle,
                    spinCount: spinCount);

                // After last spin of the first cycle, decide on extra cycles
                if (firstCycle && isLastSpin && _net.IsServer)
                {
                    if (targets!.Count >= xeno.Comp.MinHitsForCycles)
                        ScheduleExtraCycles(xeno, 0, range);
                }
            });
        }
    }

    private void SpinHit(
        Entity<CMUXenoCycloneComponent> xeno,
        float range,
        float damage,
        HashSet<EntityUid>? targets,
        bool firstCycle,
        int spinCount)
    {
        if (_net.IsServer)
        {
            // Spin the xeno's facing a fixed amount per tick so it visibly rotates
            var anglePerSpin = Angle.FromDegrees(360.0 / spinCount);
            var currentAngle = _transform.GetWorldRotation(xeno) + anglePerSpin;
            _rotate.RotateXeno(xeno, currentAngle.GetDir());

            // Play a spin/slash animation on the xeno itself, not just on targets hit
            if (xeno.Comp.SpinAnimationId != null)
                SpawnAttachedTo(xeno.Comp.SpinAnimationId, xeno.Owner.ToCoordinates());
        }

        _hits.Clear();
        _lookup.GetEntitiesInRange(_transform.GetMapCoordinates(xeno), range, _hits);

        var armorPen = firstCycle ? xeno.Comp.ArmorPenetration : xeno.Comp.ArmorPenetration / 2;

        foreach (var target in _hits)
        {
            if (!_xeno.CanAbilityAttackTarget(xeno, target))
                continue;

            if (_mobState.IsDead(target))
                continue;

            if (!_interact.InRangeUnobstructed(xeno.Owner, target.Owner, range))
                continue;

            targets?.Add(target.Owner);

            // Client: just flash
            var filter = Filter.Pvs(target, entityManager: EntityManager);
            _colorFlash.RaiseEffect(Color.Red, new List<EntityUid> { target }, filter);
            _cameraShake.ShakeCamera(target, 2, 1);

            if (!_net.IsServer)
                continue;

            _damageable.TryChangeDamage(target, new DamageSpecifier
            {
                DamageDict = { [xeno.Comp.DamageType] = damage },
            }, armorPiercing: armorPen, origin: xeno);

            if (firstCycle && (!_size.TryGetSize(target, out var size) || size < RMCSizes.Big))
                _stun.TryParalyze(target, xeno.Comp.KnockdownTime, true);
            else if (!firstCycle && xeno.Comp.CycleSlowTime > TimeSpan.Zero)
                _slow.TrySlowdown(target, xeno.Comp.CycleSlowTime);

            _audio.PlayPvs(xeno.Comp.SpinHitSound, target);
            SpawnAttachedTo(xeno.Comp.HitEffect, target.Owner.ToCoordinates());
        }

        // Play spin popup text on each spin tick, not just the first
        _popup.PopupEntity(
            Loc.GetString("cmu14-xeno-cyclone-spin"),
            Loc.GetString("cmu14-xeno-cyclone-spin-others", ("xeno", xeno.Owner)),
            xeno, xeno, PopupType.LargeCaution);

        if (_net.IsServer)
            _audio.PlayPvs(xeno.Comp.SpinHitSound, xeno);
    }

    private void ScheduleExtraCycles(Entity<CMUXenoCycloneComponent> xeno, int cycleIndex, float currentRange)
    {
        if (cycleIndex >= xeno.Comp.ExtraCycles)
            return;

        // Each subsequent cycle fires a bit faster and wider (CMSS13: 2 -> 3 -> 4 -> 4).
        var delay = xeno.Comp.CycleDelay - xeno.Comp.CycleDelayReduction * cycleIndex;
        if (delay < xeno.Comp.MinCycleDelay)
            delay = xeno.Comp.MinCycleDelay;

        var cycleRange = Math.Min(currentRange, xeno.Comp.MaxRange);
        var nextRange = Math.Min(currentRange + xeno.Comp.RangeGrowthPerCycle, xeno.Comp.MaxRange);
        var nextDamage = xeno.Comp.CycleDamage ?? xeno.Comp.BaseDamage * xeno.Comp.CycleDamageMultiplier;

        Timer.Spawn(delay, () =>
        {
            if (IsIncapacitatedForCyclone(xeno))
                return;

            ExecuteCycleSpins(xeno, cycleRange, nextDamage,
                xeno.Comp.SpinsPerCycle, firstCycle: false);

            ScheduleExtraCycles(xeno, cycleIndex + 1, nextRange);
        });
    }
}
