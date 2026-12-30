using Content.Shared._RMC14.Xenonids;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared._RMC14.Stun;

/// <summary>Pellets and slugs share a recovery window on the struck xeno.</summary>
[RegisterComponent]
public sealed partial class CMUShotgunProjectileComponent : Component
{
    [DataField] public TimeSpan Recovery = TimeSpan.FromSeconds(1.25);
}

[RegisterComponent, AutoGenerateComponentPause]
public sealed partial class CMUShotgunRecoveryComponent : Component
{
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan Until;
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

        if (stun > TimeSpan.Zero && _stun.TryParalyze(target, stun, true))
            EnsureComp<CMUShotgunRecoveryComponent>(target).Until = now + stun + shotgun.Recovery;
    }
}
