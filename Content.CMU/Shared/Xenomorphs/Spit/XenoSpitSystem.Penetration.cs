using Content.Shared._RMC14.Armor;
using Content.Shared.Projectiles;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared._RMC14.Xenonids.Projectile.Spit;

/// <summary>Bonus on the firing caste so shared projectile prototypes retain their original effects.</summary>
[RegisterComponent]
public sealed partial class CMUSpitPenetrationComponent : Component
{
    [DataField] public int AcidPiercing = 5;
}

/// <summary>Only standard Sentinel slowing spit can build up to a knockdown through hard armor.</summary>
[RegisterComponent]
public sealed partial class CMUSentinelSpitComponent : Component
{
    [DataField] public TimeSpan HitWindow = TimeSpan.FromSeconds(8);
    [DataField] public TimeSpan Knockdown = TimeSpan.FromSeconds(1.5);
}

/// <summary>The server checks the target's last qualifying hit when another Sentinel connects.</summary>
[RegisterComponent, AutoGenerateComponentPause]
public sealed partial class CMUSentinelSpitMarkComponent : Component
{
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan ExpiresAt;
}

public sealed partial class XenoSpitSystem
{
    private void InitializeSpitPenetration()
    {
        SubscribeLocalEvent<XenoAcidProjectileComponent, CMGetArmorPiercingEvent>(OnAcidPiercing);
    }

    private void OnAcidPiercing(Entity<XenoAcidProjectileComponent> spit, ref CMGetArmorPiercingEvent args)
    {
        if (TryComp(spit, out ProjectileComponent? projectile) &&
            TryComp(projectile.Shooter, out CMUSpitPenetrationComponent? bonus))
            args.Piercing += bonus.AcidPiercing;
    }

    private void ApplyArmoredSpitKnockdown(EntityUid spit, EntityUid target)
    {
        if (_projectileQuery.CompOrNull(spit)?.Shooter is not { } shooter ||
            !TryComp(shooter, out CMUSentinelSpitComponent? sentinel))
            return;

        var now = _timing.CurTime;
        if (TryComp(target, out CMUSentinelSpitMarkComponent? mark) && now < mark.ExpiresAt)
        {
            RemComp<CMUSentinelSpitMarkComponent>(target);
            _stun.TryParalyze(target, sentinel.Knockdown, true);
            return;
        }

        mark ??= EnsureComp<CMUSentinelSpitMarkComponent>(target);
        mark.ExpiresAt = now + sentinel.HitWindow;
        var message = Loc.GetString("cmu-sentinel-spit-first-hit", ("seconds", sentinel.HitWindow.TotalSeconds));
        _popup.PopupEntity(message, target, shooter);
    }
}
