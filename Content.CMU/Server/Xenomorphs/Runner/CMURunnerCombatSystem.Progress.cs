using System.Numerics;
using Content.Server.NPC.Components;
using Content.Shared._RMC14.Xenonids.Leap;
using Content.Shared._RMC14.Xenonids.Lunge;
using Content.Shared._RMC14.Xenonids.Rest;
using Content.Shared.DoAfter;
using Content.Shared.Stunnable;
using Robust.Shared.Map;

namespace Content.Server.CMU14.Xenomorphs.Runner;

public sealed partial class CMURunnerCombatComponent
{
    public EntityCoordinates? ProgressPoint;
    public TimeSpan LastStride, LastReversal, BreakStallUntil;
    public Vector2 LastDirection, FailedSide;
    public int Reversals;
    public string? TraceFailure;
    public Dictionary<string, (int Attempts, TimeSpan Last, TimeSpan RetryAt)>? CastFailures;
}

public sealed partial class CMURunnerCombatSystem
{
    // Only count native attempts. Availability probes, invalid ranges and
    // actions that actually started a channel are not failed casts.
    private bool RetryLater(CMURunnerCombatComponent brain, string id) =>
        brain.CastFailures != null && brain.CastFailures.TryGetValue(id, out var failure) && _time.CurTime < failure.RetryAt;

    private void FailedCast(CMURunnerCombatComponent brain, string id)
    {
        // Alternating between two rejected abilities must not reset either
        // one's failure count or prevent an unrelated ready attack.
        var now = _time.CurTime;
        brain.TraceFailure = id;
        var failures = brain.CastFailures ??= new();
        var entry = failures.GetValueOrDefault(id);
        var count = now - entry.Last > TimeSpan.FromSeconds(2) ? 1 : entry.Attempts + 1;
        if (count < 3)
        {
            failures[id] = (count, now, now + TimeSpan.FromSeconds(.2));
            return;
        }
        brain.PendingIncidents |= XenoIncident.FailedAbility;
        failures[id] = (0, now, now + TimeSpan.FromSeconds(1.5));
        brain.NextThink = now;
    }

    // Sample actual motion instead of the steering goal: two different
    // orders can still drive a fighter back and forth over the same step.
    private void CheckProgress(EntityUid uid, CMURunnerCombatComponent brain, CMUCasteCoordinationComponent? member,
        EntityCoordinates here, NPCSteeringComponent? steering, TimeSpan now)
    {
        var exiting = member?.Withdrawing == true || brain.Disengaging || brain.EscapePoint != null;
        if (now < brain.BreakStallUntil || brain.TraceOutgoing > 0 || brain.MovingFromFire ||
            (!exiting && brain.Target == null) || member is { Bombarding: true } or { BracedForBattery: true } ||
            HasComp<StunnedComponent>(uid) || HasComp<ActiveDoAfterComponent>(uid) ||
            HasComp<XenoRestingComponent>(uid) || HasComp<XenoLeapingComponent>(uid) || HasComp<XenoActiveLungeComponent>(uid))
        {
            brain.ProgressPoint = null;
            brain.Reversals = 0;
            return;
        }
        var trying = steering != null && steering.Coordinates.EntityId == here.EntityId &&
            steering.Status is SteeringStatus.Moving or SteeringStatus.NoPath &&
            Vector2.Distance(here.Position, steering.Coordinates.Position) > steering.Range + .2f;
        var blocked = member?.ReturnRoute?.Blocked == true;
        if (brain.ProgressPoint is not {} from || from.EntityId != here.EntityId)
        {
            brain.ProgressPoint = here;
            brain.LastStride = now;
            brain.LastDirection = default;
            brain.Reversals = 0;
            return;
        }
        var delta = here.Position - from.Position;
        if (now - brain.LastReversal > TimeSpan.FromSeconds(1.25)) brain.Reversals = 0;
        if (delta.LengthSquared() > .16f)
        {
            var direction = Bearing(delta);
            if (now - brain.LastStride <= TimeSpan.FromSeconds(.8) && Vector2.Dot(direction, brain.LastDirection) < -.65f)
            {
                brain.LastReversal = now;
                brain.Reversals++;
            }
            brain.LastDirection = direction;
            brain.LastStride = now;
            brain.ProgressPoint = here;
        }
        if (!trying && !blocked) brain.LastStride = now;
        var reversing = brain.Reversals >= 3;
        if (!reversing && now - brain.LastStride < TimeSpan.FromSeconds(1.5)) return;

        brain.PendingIncidents |= reversing ? XenoIncident.Reversing : XenoIncident.Stalled;
        brain.BreakStallUntil = now + TimeSpan.FromSeconds(1.5);
        brain.ProgressPoint = null;
        brain.NextThink = brain.SurroundReview = brain.NextPositionReview = now;
        // The flanking planner owns its rejected angles. Expire the
        // current leg so it records the failed bearing before replanning.
        if (!exiting && brain.FlankDestination != null)
        {
            brain.ProgressDeadline = now;
            return;
        }
        brain.SurroundTarget = null;
        brain.FailedSide = brain.Target is {} target && !TerminatingOrDeleted(target)
            ? Bearing(_xform.GetWorldPosition(uid) - _xform.GetWorldPosition(target)) : default;
        // Only a real obstruction belongs in the shared hive map. A
        // contested approach angle is a personal, short-lived avoidance.
        if (trying && steering!.Status == SteeringStatus.NoPath)
            ReportFailure(uid, here, steering.Coordinates, now);
        if (member != null)
        {
            member.NextSupport = member.NextDetour = now;
            member.ExitPreview = null;
            if (member.Withdrawing && member.ReturnRoute is {} route)
            {
                if (route.Next < route.Steps.Count) route.FailedStep = route.Steps[route.Next];
                route.RetryAfter = brain.BreakStallUntil;
                route.Review = now;
                route.Shelter = member.Shelter = null;
                route.Steps.Clear();
                route.Next = 0;
            }
        }
        if (!exiting) brain.NeedsNewApproach = true;
        else if (brain.EscapePoint != null) brain.PreviousRetreat = brain.EscapePoint;
        ClearManeuver(brain);
        _steering.Unregister(uid);
        brain.PlanReason = exiting ? "Replan the blocked exit" : "Change the stalled attack angle";
    }
}
