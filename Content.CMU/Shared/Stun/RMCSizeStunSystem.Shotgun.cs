using Content.Shared._RMC14.Xenonids;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared._RMC14.Stun;

/// <summary>Pellets and slugs share a recovery window on the struck xeno.</summary>
[RegisterComponent]
public sealed partial class CMUShotgunProjectileComponent : Component
{
    [DataField] public TimeSpan InitialRecovery = TimeSpan.FromSeconds(0.5);
    [DataField] public TimeSpan RecoveryStep = TimeSpan.FromSeconds(0.25);
    [DataField] public TimeSpan MaxRecovery = TimeSpan.FromSeconds(1.25);
    [DataField] public TimeSpan ResetAfter = TimeSpan.FromSeconds(10);
}

[RegisterComponent, AutoGenerateComponentPause]
public sealed partial class CMUShotgunRecoveryComponent : Component
{
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan Until;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan ResetAt;

    [DataField] public TimeSpan Duration;
}

public sealed partial class RMCSizeStunSystem
{
    private void ApplyProjectileStun(EntityUid target, TimeSpan stun, EntityUid? projectile)
    {
        if (!TryComp(projectile, out CMUShotgunProjectileComponent? shotgun) || !HasComp<XenoComponent>(target))
        {
            _stun.TryParalyze(target, stun, true);
            return;
        }

        var now = _timing.CurTime;
        if (TryComp(target, out CMUShotgunRecoveryComponent? recovery) && now < recovery.Until)
            return;

        // A blocked pellet neither lengthens the protection nor keeps the chain alive.
        if (stun <= TimeSpan.Zero || !_stun.TryParalyze(target, stun, true))
            return;

        recovery ??= EnsureComp<CMUShotgunRecoveryComponent>(target);
        recovery.Duration = now >= recovery.ResetAt
            ? shotgun.InitialRecovery
            : recovery.Duration + shotgun.RecoveryStep;
        if (recovery.Duration > shotgun.MaxRecovery)
            recovery.Duration = shotgun.MaxRecovery;

        recovery.Until = now + stun + recovery.Duration;
        recovery.ResetAt = now + shotgun.ResetAfter;
    }
}
