namespace Content.Shared._RMC14.Pulling;

[ByRefEvent]
// CMU14: public record struct PullSlowdownAttemptEvent(EntityUid Target, bool Cancelled = false);
public record struct PullSlowdownAttemptEvent(EntityUid Target, bool Cancelled = false, float? OverrideMultiplier = null, float SlowdownReduction = 0f); // CMU14
