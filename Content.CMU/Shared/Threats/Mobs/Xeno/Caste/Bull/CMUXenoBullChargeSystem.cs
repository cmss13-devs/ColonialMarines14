using Content.Shared._RMC14.Actions;
using Content.Shared._RMC14.Armor;
using Content.Shared._RMC14.Slow;
using Content.Shared._RMC14.Stun;
using Content.Shared._RMC14.Xenonids;
using Content.Shared._RMC14.Xenonids.Charge;
using Content.Shared.Actions;
using Content.Shared.Actions.Components;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Examine;
using Content.Shared.FixedPoint;
using Content.Shared.Popups;
using Content.Shared.Stunnable;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Timing;

namespace Content.Shared.CMU14.Threats.Mobs.Xeno.Caste.Bull;

public sealed partial class CMUXenoBullChargeSystem : EntitySystem
{
    [Dependency] private CMArmorSystem _armor = default!;
    [Dependency] private INetManager _net = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedActionsSystem _actions = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private DamageableSystem _damageable = default!;
    [Dependency] private RMCDazedSystem _daze = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedRMCActionsSystem _rmcActions = default!;
    [Dependency] private RMCSizeStunSystem _size = default!;
    [Dependency] private RMCSlowSystem _slow = default!;
    [Dependency] private SharedSolutionContainerSystem _solution = default!;
    [Dependency] private SharedStunSystem _stun = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private XenoSystem _xeno = default!;
    [Dependency] private XenoChargeSystem _xenoCharge = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<CMUXenoBullChargeComponent, CMUXenoBullChargeActionEvent>(OnBullChargeAction);
        // Read the stage before generic collision handlers spend momentum.
        SubscribeLocalEvent<CMUXenoBullChargeTargetComponent, XenoToggleChargingCollideEvent>(OnBullChargeCollide,
            before: [typeof(XenoChargeSystem)]);
        SubscribeLocalEvent<CMUXenoBullChargeComponent, CMGetArmorEvent>(OnGetArmor);
        SubscribeLocalEvent<CMUXenoBullChargeComponent, ExaminedEvent>(OnExamined);
    }

    private void OnBullChargeAction(Entity<CMUXenoBullChargeComponent> bull, ref CMUXenoBullChargeActionEvent args)
    {
        if (args.Handled)
            return;

        bull.Comp.Mode = args.Mode;
        Dirty(bull);
        UpdateModeActions(bull, args.Mode);
        _popup.PopupEntity(Loc.GetString(CMUXenoBullChargeSystem.GetModePopup(args.Mode)), bull, bull);
        args.Handled = true;
    }

    private void OnBullChargeCollide(Entity<CMUXenoBullChargeTargetComponent> target,
        ref XenoToggleChargingCollideEvent args)
    {
        if (args.Charger.Comp.Stage <= 0
            || !TryComp(args.Charger, out CMUXenoBullChargeComponent? bull)
            || !_xeno.CanAbilityAttackTarget(args.Charger.Owner, target.Owner))
            return;

        int maxStage = TryComp(args.Charger, out XenoToggleChargingComponent? charging)
            ? charging.MaxStage
            : args.Charger.Comp.Stage;

        DamageSpecifier scaledDamage = CMUXenoBullChargeSystem.ScaleDamage(
            CMUXenoBullChargeSystem.GetDamage(bull, bull.Mode), args.Charger.Comp.Stage, maxStage);
        _damageable.TryChangeDamage(target, scaledDamage, origin: args.Charger, tool: args.Charger);
        args.Handled = CMUXenoBullChargeSystem.ShouldHandleImpact(bull.Mode);
        if (CMUXenoBullChargeSystem.ShouldPlayImpactSound(bull.Mode))
            _audio.PlayPredicted(CMUXenoBullChargeSystem.GetImpactSound(bull, bull.Mode), target, args.Charger);

        if (_net.IsServer && ShouldStopAfterImpact(bull.Mode) && maxStage > 0)
        {
            // Capture the stage before ending the rush. A new hit replaces the bonus, never stacks it.
            bull.ImpactArmor = bull.MaxImpactArmor * Math.Min(args.Charger.Comp.Stage, maxStage) / maxStage;
            bull.ImpactArmorUntil = _timing.CurTime + bull.ImpactArmorDuration;
            Dirty(args.Charger.Owner, bull);
            _armor.UpdateArmorValue((args.Charger.Owner, null));
        }

        MapCoordinates origin = _transform.GetMapCoordinates(args.Charger);
        switch (bull.Mode)
        {
            case CMUXenoBullChargeMode.Plow:
                _size.KnockBack(target, origin, bull.PlowKnockback, bull.PlowKnockback, bull.KnockbackSpeed, true);
                break;
            case CMUXenoBullChargeMode.Headbutt:
                _stun.TryParalyze(target,
                    TimeSpan.FromSeconds(CMUXenoBullChargeSystem.GetStageScaledSeconds(bull.HeadbuttParalyze,
                        args.Charger.Comp.Stage, maxStage)), true);
                _size.KnockBack(target, origin, bull.HeadbuttKnockback, bull.HeadbuttKnockback, bull.KnockbackSpeed,
                    true);
                _xenoCharge.CMUEndToggleCharging(args.Charger, false);
                break;
            case CMUXenoBullChargeMode.Gore:
                _slow.TrySlowdown(target,
                    TimeSpan.FromSeconds(CMUXenoBullChargeSystem.GetStageScaledSeconds(bull.GoreSlowdown,
                        args.Charger.Comp.Stage, maxStage)));
                _daze.TryDaze(target,
                    TimeSpan.FromSeconds(CMUXenoBullChargeSystem.GetGoreStaggerSeconds(args.Charger.Comp.Stage,
                        maxStage, bull.GoreStagger)), true, stutter: true);
                bool injected = TryInjectGoreReagent(target, bull);
                _size.KnockBack(target, origin, bull.GoreKnockback, bull.GoreKnockback, bull.KnockbackSpeed, true);
                if (CMUXenoBullChargeSystem.ShouldPlayGoreSpraySound(injected))
                    _audio.PlayPredicted(bull.GoreSpraySound, target, args.Charger);
                _xenoCharge.CMUEndToggleCharging(args.Charger, false);
                break;
        }
    }

    private void OnGetArmor(Entity<CMUXenoBullChargeComponent> bull, ref CMGetArmorEvent args)
    {
        if (_timing.CurTime < bull.Comp.ImpactArmorUntil)
            args.RearArmor += bull.Comp.ImpactArmor;
    }

    private void OnExamined(Entity<CMUXenoBullChargeComponent> bull, ref ExaminedEvent args)
    {
        if (_timing.CurTime < bull.Comp.ImpactArmorUntil)
            args.PushMarkup(Loc.GetString("cmu-examine-armor-xeno-rear", ("armor", bull.Comp.ImpactArmor)));
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        if (!_net.IsServer)
            return;

        var query = EntityQueryEnumerator<CMUXenoBullChargeComponent>();
        while (query.MoveNext(out var uid, out var bull))
        {
            if (bull.ImpactArmor == 0 || _timing.CurTime < bull.ImpactArmorUntil)
                continue;

            bull.ImpactArmor = 0;
            Dirty(uid, bull);
            _armor.UpdateArmorValue((uid, null));
        }
    }

    private bool TryInjectGoreReagent(EntityUid target, CMUXenoBullChargeComponent bull)
    {
        if (bull.GoreReagentAmount <= FixedPoint2.Zero
            || !_solution.TryGetInjectableSolution(target, out Entity<SolutionComponent>? solutionEnt, out _))
            return false;

        FixedPoint2 available = solutionEnt.Value.Comp.Solution.AvailableVolume;
        if (available < bull.GoreReagentAmount)
            _solution.SplitSolution(solutionEnt.Value, bull.GoreReagentAmount - available);

        return _solution.TryAddReagent(solutionEnt.Value, bull.GoreReagent, bull.GoreReagentAmount);
    }

    private void UpdateModeActions(EntityUid bull, CMUXenoBullChargeMode mode)
    {
        foreach (Entity<ActionComponent> action in _rmcActions.GetActionsWithEvent<CMUXenoBullChargeActionEvent>(bull))
        {
            if (_actions.GetEvent(action) is CMUXenoBullChargeActionEvent bullAction)
                _actions.SetToggled((action, action), bullAction.Mode == mode);
        }
    }

    public static bool ShouldStopAfterImpact(CMUXenoBullChargeMode mode) => mode != CMUXenoBullChargeMode.Plow;
    public static bool ShouldHandleImpact(CMUXenoBullChargeMode mode) => true;
    public static bool ShouldPlayImpactSound(CMUXenoBullChargeMode mode) => true;
    public static bool ShouldPlayGoreSpraySound(bool injectionSucceeded) => injectionSucceeded;

    public static double GetGoreStaggerSeconds(int stage, int maxStage, TimeSpan duration)
        => CMUXenoBullChargeSystem.GetStageScaledSeconds(duration, stage, maxStage);

    public static double GetStageScaledSeconds(TimeSpan duration, int stage, int maxStage)
    {
        if (stage <= 0 || maxStage <= 0)
            return 0;

        return duration.TotalSeconds * Math.Min(stage, maxStage) / maxStage;
    }

    private static DamageSpecifier GetDamage(CMUXenoBullChargeComponent bull, CMUXenoBullChargeMode mode)
    {
        return mode switch
        {
            CMUXenoBullChargeMode.Plow => bull.PlowDamage, CMUXenoBullChargeMode.Headbutt => bull.HeadbuttDamage,
            CMUXenoBullChargeMode.Gore => bull.GoreDamage, _                              => bull.PlowDamage
        };
    }

    private static SoundSpecifier GetImpactSound(CMUXenoBullChargeComponent bull, CMUXenoBullChargeMode mode)
        => mode == CMUXenoBullChargeMode.Gore
            ? bull.GoreImpactSound
            : bull.ImpactSound;

    private static DamageSpecifier ScaleDamage(DamageSpecifier damage, int stage, int maxStage)
    {
        FixedPoint2 scale = maxStage <= 0
            ? FixedPoint2.Zero
            : FixedPoint2.New(Math.Min(stage, maxStage)) / FixedPoint2.New(maxStage);

        return damage * scale;
    }

    private static string GetModePopup(CMUXenoBullChargeMode mode)
    {
        return mode switch
        {
            CMUXenoBullChargeMode.Plow     => "cmu-xeno-bull-mode-plow-popup",
            CMUXenoBullChargeMode.Headbutt => "cmu-xeno-bull-mode-headbutt-popup",
            CMUXenoBullChargeMode.Gore     => "cmu-xeno-bull-mode-gore-popup", _ => "cmu-xeno-bull-mode-plow-popup"
        };
    }
}
