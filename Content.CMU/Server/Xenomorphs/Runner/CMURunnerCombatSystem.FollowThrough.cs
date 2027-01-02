using System.Numerics;
using Content.Shared._RMC14.Marines;
using Content.Shared._RMC14.Xenonids.Leap;
using Content.Shared._RMC14.Xenonids.Lunge;
using Content.Shared._RMC14.Xenonids.Plasma;
using Content.Shared._RMC14.Xenonids.Rest;
using Content.Shared._RMC14.Xenonids.ScissorCut;
using Content.Shared.DoAfter;
using Content.Shared.Mobs;
using Content.Shared.Movement.Components;
using Content.Shared.Stunnable;
using Robust.Shared.Map;

namespace Content.Server.CMU14.Xenomorphs.Runner;

public sealed partial class CMUCasteCoordinationComponent
{
    public EntityUid? ContactTarget;
    public bool PressingContact;
}

public sealed partial class CMURunnerCombatComponent
{
    public TimeSpan NextSwipe;
    public int ExitCounters;
    public NetEntity? TraceCounter;
}

public sealed partial class CMURunnerCombatSystem
{
    private void RecordContact(EntityUid uid, EntityUid marine, CMUCasteCoordinationComponent member)
    {
        var reach = TryComp<XenoScissorCutComponent>(uid, out var cut) ? cut.Range : 2.6f;
        if (!_interaction.InRangeUnobstructed(uid, marine, reach)) return;

        var now = _time.CurTime;
        // A sweep can hit several bodies. Keep the intended victim if hit,
        // but do not count every damage callback as a separate exchange.
        var fresh = member.PassContacts == 0 || now - member.LastContact > TimeSpan.FromSeconds(0.14);
        if (fresh || member.ContactTarget == null || Comp<CMURunnerCombatComponent>(uid).Target == marine)
            member.ContactTarget = marine;
        if (fresh) member.PassContacts++;
        member.LastContact = now;
        member.NextSupport = now;
    }

    // A fast pass can cross claw range between two steering decisions.
    // Do not let an escort order or a distant focus suppress an available
    // swing at a marine who steps directly into the lane.
    private void SwipeInPassing(EntityUid uid, CMURunnerCombatComponent brain,
        CMUCasteCoordinationComponent? member, TimeSpan now, bool retreat = false)
    {
        if (now < brain.NextSwipe || member is { Bombarding: true } or { BracedForBattery: true } ||
            !retreat && (member?.Nest == null || member.Withdrawing || member.Finish != null || member.StagingGas ||
                         member.PassContacts > 0 && member.ContactTarget == null) ||
            HasComp<StunnedComponent>(uid) || HasComp<ActiveDoAfterComponent>(uid) ||
            HasComp<XenoRestingComponent>(uid) || HasComp<XenoLeapingComponent>(uid) ||
            HasComp<XenoActiveLungeComponent>(uid) || !_melee.TryGetWeapon(uid, out var id, out var weapon))
            return;

        // Keep moving even when the way out is blocked. Never turn an exit
        // into a new chase, a channel or a leap towards a pursuer.
        var clawReady = weapon.NextAttack <= now;
        var kit = retreat ? CompOrNull<CMUCasteCombatComponent>(uid) : null;
        var canCounter = retreat && (kit != null ? now >= kit.NextAbility : IsRunner(uid));
        if (!clawReady && !canCounter) return;
        brain.NextSwipe = now + TimeSpan.FromSeconds(retreat ? .12 : .065);
        var here = _xform.GetMapCoordinates(uid);
        EntityUid? chosen = null;
        var best = float.MaxValue;
        var inReach = false;
        foreach (var marine in _lookup.GetEntitiesInRange<MarineComponent>(here, 2.5f))
        {
            var victim = marine.Owner;
            if (!_mob.IsAlive(victim)) continue;
            var reach = _range.GetUserLightAttackRange(uid, victim, weapon);
            var separation = here.Position - _xform.GetWorldPosition(victim);
            var gap = separation.Length();
            // A clean solo pass already hit this marine. Preserve the
            // evasive turn unless they follow, pin us or block our exit.
            if (retreat && member?.Withdrawing != true && now >= brain.BreakStallUntil &&
                (brain.LastClaw?.Target == victim || brain.Target == victim) && brain.UnansweredHits < 2 &&
                Vector2.Dot(_physics.GetMapLinearVelocity(victim), separation) <= .2f) continue;
            if (gap > reach && !canCounter || !_interaction.InRangeUnobstructed(uid, victim, canCounter ? 2.5f : reach))
                continue;
            var score = gap - (victim == brain.Target ? 3 : 0) - (victim == member?.ContactTarget ? 2 : 0)
                - (gap <= reach ? 8 : 0);
            if (score >= best) continue;
            chosen = victim;
            inReach = gap <= reach;
            best = score;
        }
        if (chosen is not {} target) return;
        var previous = brain.Target;
        var before = brain.LandedSlashes;
        if (clawReady && inReach)
        {
            brain.Target = target;
            Slash(uid, brain, target, id, weapon);
            if (retreat || brain.LandedSlashes == before || member is { Guarding: not null } or { BatteryDuty: true } or { Builder: true })
                brain.Target = previous;
        }
        if (!retreat) return;
        var countered = brain.LandedSlashes > before;
        if (canCounter && !TerminatingOrDeleted(target) && _mob.IsAlive(target))
        {
            if (kit != null)
            {
                foreach (var (action, range) in kit.Attacks)
                {
                    if (action.Id is not ("ActionXenoPunch" or "ActionXenoFling" or "ActionXenoTailSweep" or
                        "ActionXenoScissorCut" or "ActionXenoTailStab" or "ActionXenoTailStabCorrosive" or
                        "ActionXenoTailStabBoiler") && !ExitProjectile(action.Id) ||
                        action.Id.StartsWith("ActionXenoTailStab", StringComparison.Ordinal) && (inReach || !clawReady) ||
                        action.Id is "ActionXenoFling" or "ActionXenoTailSweep" && HasComp<StunnedComponent>(target) ||
                        !_interaction.InRangeUnobstructed(uid, target, range) ||
                        !TryCasteAction(uid, brain, target, action.Id)) continue;
                    kit.NextAbility = now + TimeSpan.FromSeconds(.2);
                    countered = true;
                    break;
                }
            }
            else if (IsRunner(uid))
                countered |= TryCasteAction(uid, brain, target, "ActionXenoBoneChips");
        }
        if (!countered) return;
        brain.TraceCounter = GetNetEntity(target);
        brain.ExitCounters++;
        brain.PlanReason = "Strike the pursuer without abandoning the exit";
    }

    // Compare the next reachable attack and the time to leave against the
    // damage we can still absorb. Re-evaluate on each step and each hit.
    private bool PressContact(EntityUid uid, CMURunnerCombatComponent brain, CMUCasteCoordinationComponent member,
        EntityCoordinates here, float wounds, float health, TimeSpan now)
    {
        if (member.Withdrawing || member.BreakApproach || member.StagingGas || member.BatteryDuty ||
            member.Guarding != null || member.Escort != null || member.Finish != null ||
            member.Opening != null || member.ArtilleryStep || member.Bombarding ||
            wounds >= 0.68f || HasComp<XenoLeapingComponent>(uid) || HasComp<ActiveDoAfterComponent>(uid) ||
            HasComp<StunnedComponent>(uid) || HasComp<XenoRestingComponent>(uid) || SevereFire(uid))
            return false;

        var landed = member.PassContacts > 0 && now - member.LastContact < TimeSpan.FromSeconds(1.85);
        var focus = landed ? member.ContactTarget : brain.Target ?? member.Strike?.Focus;
        // Carry the exchange over to a nearby standing marine. Only a
        // real hit extends LastContact, so switching cannot renew a chase.
        var switching = landed && focus is {} last && (TerminatingOrDeleted(last) || !_mob.IsAlive(last));
        if (switching)
        {
            focus = null;
            var best = float.MaxValue;
            var position = _xform.GetMapCoordinates(uid);
            foreach (var marine in _lookup.GetEntitiesInRange<MarineComponent>(position, 3.2f))
            {
                var next = marine.Owner;
                if (!_mob.IsAlive(next) || !CanHunt(uid, next) ||
                    !_interaction.InRangeUnobstructed(uid, next, 3.2f)) continue;
                var score = Vector2.Distance(position.Position, _xform.GetWorldPosition(next)) -
                    (MeleeAtLanding(uid, next, member) ? 1 : 0) - WoundFraction(next);
                if (score >= best) continue;
                best = score;
                focus = next;
            }
        }
        if (focus is not {} target || TerminatingOrDeleted(target) || !_mob.IsAlive(target) ||
            !HasComp<MarineComponent>(target) || !CanHunt(uid, target) ||
            !_interaction.InRangeUnobstructed(uid, target, landed ? 4.2f : 2.4f) ||
            !_melee.TryGetWeapon(uid, out var weaponId, out var weapon)) return false;

        TryComp<CMUCasteCombatComponent>(uid, out var kit);
        var brawler = kit?.PressMelee == true || IsRunner(uid);
        var offset = _xform.GetWorldPosition(uid) - _xform.GetWorldPosition(target);
        var gap = offset.Length();
        var reach = _range.GetUserLightAttackRange(uid, target, weapon);
        var step = Math.Max(0, gap - reach);
        // Support castes can punish a breach without chasing a marine out
        // of their position. Leave ordinary ranged attacks to their own AI.
        if (!brawler && (step > 0 || wounds >= 0.28f) || !landed && step > 0.55f) return false;
        var speed = Math.Max(1, Comp<MovementSpeedModifierComponent>(uid).CurrentSprintSpeed);
        var readyIn = Math.Max(0, (float)(weapon.NextAttack - now).TotalSeconds);
        var eta = Math.Max(readyIn, step / speed);
        var supported = member.Strike is {} strike && HasBackup(uid, strike) &&
            Vector2.DistanceSquared(here.Position, _xform.GetMoverCoordinates(strike.Partner(uid)).Position) <= 25;
        var finishing = _thresholds.TryGetThresholdForState(target, MobState.Critical, out var critical) &&
            critical.Value.Float() - _damage.GetTotalDamage(target).Float() <= weapon.Damage.GetTotal().Float();
        var screened = member.Strike?.Screen is {} plan && now - plan.Started < TimeSpan.FromSeconds(12) &&
            plan.Screens(NearbyGas(here), plan.Origin.Position);
        var escape = brain.LeapAction.Id is "ActionXenoAssault" or "ActionXenoLeap" && ReadyLeap(uid) != null &&
            TryComp<XenoLeapComponent>(uid, out var leap) && TryComp<XenoPlasmaComponent>(uid, out var plasma) &&
            _supportPlasma.HasPlasma((uid, plasma), leap.PlasmaCost);
        var guns = EstimateOpposition(uid, brain, now);
        var incoming = IncomingRate(brain.IncomingHits, now);
        var partner = MeleeAtLanding(uid, target, member);
        // A partner's disable or an immediately reachable finish is an
        // opening even when this fighter hasn't landed its first hit yet.
        var opening = finishing || partner || HasComp<StunnedComponent>(target);
        var advantage = brawler && (landed || opening && eta <= .45f) && incoming < health * 0.28f &&
            (guns <= 1 || screened || partner && guns <= 4 || guns <= 3 &&
                (supported || finishing || HasComp<StunnedComponent>(target)));
        if (switching && !advantage && step > 0) return false;
        var rate = Math.Max(incoming, guns * (screened ? 22 : partner ? 35 : supported ? 45 : 75));
        var leave = escape ? 0.32f : 0.58f + step / speed;
        var projected = wounds + rate * (eta + leave) / health;
        var budget = (brawler ? 0.63f : 0.44f) + (finishing ? 0.12f : 0) + (supported ? 0.06f : 0);
        if (advantage) budget = Math.Min(0.88f, budget + 0.16f);
        // A long exposed way out can consume more than a fixed half
        // second. Keep that reserve through the next swing, especially
        // when the other attacker has peeled off.
        if (!escape && landed && member.ExitPreview != null &&
            now - member.PreviewAt < TimeSpan.FromSeconds(1.5) &&
            Vector2.DistanceSquared(member.ExitPreview.Steps[0].Position, here.Position) < 9)
        {
            var reserve = Math.Max(0, member.ReturnCost - rate * 0.44f / health);
            if (wounds + reserve + rate * eta / health >= (finishing ? 0.92f : 0.84f)) return false;
        }
        if (projected >= budget || step > 0 && !advantage && !supported && !screened && !finishing && guns >= 3 ||
            step > 0 && !landed && (brain.Disengaging || brain.EscapePoint != null)) return false;

        var goal = _xform.GetMoverCoordinates(target);
        if (step > 0)
        {
            var (layer, mask) = _physics.GetHardCollision(uid);
            if (!ClearReturnStep(uid, here, goal, layer, mask)) return false;
            if (brawler && !escape && (switching || !landed || guns >= 3 && !partner && !screened) &&
                (member.ExitPreview == null || now - member.PreviewAt > TimeSpan.FromSeconds(0.35) ||
                 Vector2.DistanceSquared(member.ExitPreview.Steps[0].Position, goal.Position) > 1) &&
                !CanReturnFromAttack(uid, brain, target)) return false;
        }

        // Claws have their own weapon clock. Spend a ready swing before
        // using a tail (shared cooldown) or knocking prey out of reach.
        brain.Target = target;
        var claw = false;
        if (step <= 0 && weapon.NextAttack <= now)
        {
            brain.PassBearing = Bearing(offset);
            var before = brain.LandedSlashes;
            Slash(uid, brain, target, weaponId, weapon);
            claw = brain.LandedSlashes > before;
        }

        string? follow = null;
        if (_mob.IsAlive(target) && kit != null && now >= kit.NextAbility)
        {
            // A native ability can be used between swings. Do not spend
            // movement abilities here or push a victim away from a partner.
            foreach (var (ability, range) in kit.Attacks)
            {
                var id = ability.Id;
                if (gap > range || id is "ActionXenoFling" or "ActionXenoLunge" or "ActionXenoBombard" or
                    "ActionXenoToggleCharging" or "ActionXenoHighGallop" or "ActionXenoCharge" or "ActionXenoDeployTraps" ||
                    id is "ActionXenoTailStab" or "ActionXenoTailStabCorrosive" or
                        "ActionXenoTailStabBoiler" or "ActionXenoTailSlam" &&
                        (step == 0 || readyIn > 0 || !finishing && step < 0.65f) ||
                    id is "ActionXenoHeadbutt" or "ActionXenoTailSweep" && (supported || HasComp<StunnedComponent>(target)) ||
                    !UsefulAttack(uid, target, id) || !TryCasteAction(uid, brain, target, id)) continue;
                follow = id;
                kit.NextAbility = now + TimeSpan.FromSeconds(0.15);
                break;
            }
        }
        if (!claw && follow == null && (!brawler || !landed && !advantage && step <= 0 || eta > (advantage ? 1.7f : 1.1f))) return false;

        StopAmbush(uid, brain);
        ClearManeuver(brain);
        brain.Decision = RunnerDecision.Pressing;
        brain.Exchange = finishing ? ExchangeDecision.Finish : ExchangeDecision.Continue;
        brain.PlanReason = claw ? "Claw before the next ability" :
            follow != null ? "Chain a ready ability between swings" :
            switching ? "Turn on the next exposed marine" :
            advantage ? "Hold the advantage through claw recovery" :
            step > 0 ? "Close the last gap for a claw strike" : "Stay in claw reach through recovery";
        brain.TookHit = false;
        brain.NextThink = now + _time.TickPeriod;
        if (_mob.IsAlive(target) && brawler && !HasComp<ActiveDoAfterComponent>(uid) && gap > reach * 0.72f)
            Move(uid, goal, reach * 0.62f, immediate: true);
        else
            _steering.Unregister(uid);
        member.PressingContact = true;
        member.NextSupport = now + TimeSpan.FromSeconds(0.065);
        return true;
    }
}
