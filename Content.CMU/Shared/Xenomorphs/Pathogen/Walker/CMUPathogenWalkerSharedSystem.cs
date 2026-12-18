using System.Linq;
using Content.Shared._RMC14.Slow;
using Content.Shared._RMC14.Stun;
using Content.Shared._RMC14.Xenonids;
using Content.Shared._RMC14.Xenonids.Hive;
using Content.Shared.Body;
using Content.Shared.Body.Part;
using Content.Shared.Body.Systems;
using Content.Shared.Damage;
using Content.Shared.Damage.Events;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.Doors.Components;
using Content.Shared.FixedPoint;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Systems;
using Content.Shared.Popups;
using Content.Shared.Prying.Components;
using Content.Shared.Weapons.Melee.Events;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Shared.CMU14.Xenomorphs.Pathogen.Walker;

public sealed partial class CMUPathogenWalkerSharedSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IPrototypeManager _prototypes = default!;
    [Dependency] private readonly SharedBodySystem _body = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly SharedXenoHiveSystem _hive = default!;
    [Dependency] private readonly RMCDazedSystem _daze = default!;
    [Dependency] private readonly RMCSlowSystem _slow = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly MovementSpeedModifierSystem _movementSpeed = default!;

    private static readonly ProtoId<DamageGroupPrototype> BruteGroup = "Brute";
    private static readonly ProtoId<DamageGroupPrototype> BurnGroup = "Burn";
    private const float FrenzySpeedPerMult = 0.06f;
    private const float FrenzyDamagePerMult = 2f;
    private const float WardingReductionPerMult = 0.06f;
    private const float MaxWardingReduction = 0.15f;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<MobStateChangedEvent>(OnMobStateChanged);

        SubscribeLocalEvent<CMUPathogenWalkerComponent, ComponentStartup>(OnWalkerStartup);
        SubscribeLocalEvent<CMUPathogenWalkerComponent, ComponentShutdown>(OnWalkerShutdown);
        SubscribeLocalEvent<CMUPathogenWalkerComponent, DamageModifyEvent>(OnWalkerDamageModify);
        SubscribeLocalEvent<CMUPathogenWalkerComponent, BeforeStaminaDamageEvent>(OnWalkerBeforeStaminaDamage);
        SubscribeLocalEvent<CMUPathogenWalkerComponent, RefreshMovementSpeedModifiersEvent>(OnWalkerRefreshSpeed);

        SubscribeLocalEvent<HiveMemberComponent, DamageModifyEvent>(OnHiveMemberDamageModifyFromWalkerClaws);
        SubscribeLocalEvent<CMUPathogenWalkerClawsComponent, MeleeHitEvent>(OnWalkerClawsMeleeHit);
        SubscribeLocalEvent<CMUPathogenWalkerClawsComponent, GetMeleeDamageEvent>(OnWalkerClawsGetMeleeDamage);
        SubscribeLocalEvent<TransformComponent, GetPryTimeModifierEvent>(OnAirlockGetPryTimeModifier);
    }

    private void OnAirlockGetPryTimeModifier(Entity<TransformComponent> ent, ref GetPryTimeModifierEvent args)
    {
        if (!TryComp<AirlockComponent>(ent.Owner, out var airlock) || !airlock.Powered)
            return;

        if (!TryComp<CMUPathogenWalkerComponent>(args.User, out var walker))
            return;

        args.PryTimeModifier *= walker.PoweredPryTimeMultiplier;
    }

    private void OnMobStateChanged(MobStateChangedEvent args)
    {
        var ent = args.Target;
        if (args.NewMobState == MobState.Dead)
        {
            var age = EnsureComp<CMUWalkerCorpseAgeComponent>(ent);
            age.DeadSince = _timing.CurTime;
            Dirty(ent, age);
            return;
        }

        if (TryComp<CMUWalkerCorpseAgeComponent>(ent, out var existing) && existing.DeadSince != null)
        {
            existing.DeadSince = null;
            Dirty(ent, existing);
        }
    }

    public bool IsCorpseTooDegraded(EntityUid target, TimeSpan maxCorpseDeadTime)
    {
        if (TryComp<BodyComponent>(target, out var body) &&
            !_body.BodyHasPartType(target, BodyPartType.Head, body))
        {
            return true;
        }

        if (_mobState.IsDead(target) &&
            TryComp<CMUWalkerCorpseAgeComponent>(target, out var age) &&
            age.DeadSince is { } deadSince &&
            _timing.CurTime - deadSince >= maxCorpseDeadTime)
        {
            return true;
        }

        return false;
    }

    private void OnWalkerStartup(Entity<CMUPathogenWalkerComponent> ent, ref ComponentStartup args)
    {
        _movementSpeed.RefreshMovementSpeedModifiers(ent.Owner);
    }

    private void OnWalkerShutdown(Entity<CMUPathogenWalkerComponent> ent, ref ComponentShutdown args)
    {
        if (!TerminatingOrDeleted(ent))
            _movementSpeed.RefreshMovementSpeedModifiers(ent.Owner);
    }

    private void OnWalkerRefreshSpeed(Entity<CMUPathogenWalkerComponent> ent, ref RefreshMovementSpeedModifiersEvent args)
    {
        if (ent.Comp.LifeStage > ComponentLifeStage.Running)
            return;

        var frenzyBoost = 1f + MathF.Max(0f, ent.Comp.FrenzyMultiplier) * FrenzySpeedPerMult;
        var speed = ent.Comp.MoveSpeedMultiplier * frenzyBoost;
        args.ModifySpeed(speed, speed);
    }

    private void OnWalkerBeforeStaminaDamage(Entity<CMUPathogenWalkerComponent> ent, ref BeforeStaminaDamageEvent args)
    {
        args.Cancelled = true;
    }

    private void OnWalkerDamageModify(Entity<CMUPathogenWalkerComponent> ent, ref DamageModifyEvent args)
    {
        if (args.Tool is { } tool &&
            HasComp<CMUPathogenWalkerClawsComponent>(tool) &&
            args.Origin is { } origin &&
            IsPathogenAlly(origin, ent.Owner))
        {
            args.Damage = new DamageSpecifier();
            return;
        }

        ScaleGroup(args.Damage, BruteGroup, ent.Comp.BruteDamageMultiplier);
        ScaleGroup(args.Damage, BurnGroup, ent.Comp.BurnDamageMultiplier);

        if (ent.Comp.WardingMultiplier > 0f)
        {
            var reduction = MathF.Min(MaxWardingReduction, ent.Comp.WardingMultiplier * WardingReductionPerMult);
            var wardingScale = 1f - reduction;
            foreach (var key in args.Damage.DamageDict.Keys.ToArray())
            {
                if (args.Damage.DamageDict[key] > FixedPoint2.Zero)
                    args.Damage.DamageDict[key] *= wardingScale;
            }
        }
    }

    private void OnHiveMemberDamageModifyFromWalkerClaws(Entity<HiveMemberComponent> ent, ref DamageModifyEvent args)
    {
        if (args.Tool is { } tool &&
            HasComp<CMUPathogenWalkerClawsComponent>(tool) &&
            args.Origin is { } origin &&
            IsPathogenAlly(origin, ent.Owner))
        {
            args.Damage = new DamageSpecifier();
        }
    }

    private void OnWalkerClawsGetMeleeDamage(Entity<CMUPathogenWalkerClawsComponent> ent, ref GetMeleeDamageEvent args)
    {
        if (!TryComp<CMUPathogenWalkerComponent>(args.User, out var walker) || walker.FrenzyMultiplier <= 0f)
            return;

        var bonus = FixedPoint2.New(walker.FrenzyMultiplier * FrenzyDamagePerMult);
        args.Damage += new DamageSpecifier { DamageDict = { ["Slash"] = bonus } };
    }

    private void OnWalkerClawsMeleeHit(Entity<CMUPathogenWalkerClawsComponent> ent, ref MeleeHitEvent args)
    {
        if (!args.IsHit || args.Handled || args.HitEntities.Count == 0)
            return;

        var hasNonAlly = false;
        foreach (var target in args.HitEntities)
        {
            if (IsPathogenAlly(args.User, target))
                continue;

            hasNonAlly = true;

            if (ent.Comp.DazeDuration > TimeSpan.Zero)
                _daze.TryDaze(target, ent.Comp.DazeDuration, refresh: true);

            if (ent.Comp.SlowDuration > TimeSpan.Zero)
                _slow.TrySlowdown(target, ent.Comp.SlowDuration, refresh: true);
        }

        if (!hasNonAlly)
        {
            args.Handled = true;
            _popup.PopupClient(Loc.GetString("cmu14-walker-claws-no-harm-ally"), args.User, args.User, PopupType.SmallCaution);
        }
    }

    public bool IsPathogenAlly(EntityUid attacker, EntityUid target)
    {
        if (attacker == target)
            return true;

        if (_hive.FromSameHiveOrAlly(attacker, target))
            return true;

        if (HasComp<CMUPathogenWalkerComponent>(attacker) && HasComp<CMUPathogenWalkerComponent>(target))
            return true;

        return false;
    }

    private void ScaleGroup(DamageSpecifier damage, ProtoId<DamageGroupPrototype> groupId, float multiplier)
    {
        if (MathF.Abs(multiplier - 1f) < 0.0001f || !_prototypes.TryIndex(groupId, out var group))
            return;

        foreach (var type in group.DamageTypes)
        {
            if (damage.DamageDict.TryGetValue(type, out var value) && value > FixedPoint2.Zero)
                damage.DamageDict[type] = value * multiplier;
        }
    }
}
