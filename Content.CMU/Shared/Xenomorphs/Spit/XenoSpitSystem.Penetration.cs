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
    [DataField] public int HitsRequired = 4;
    [DataField] public TimeSpan HitWindow = TimeSpan.FromSeconds(8);
    [DataField] public TimeSpan Knockdown = TimeSpan.FromSeconds(1);
    [DataField] public TimeSpan Recovery = TimeSpan.FromSeconds(6);
}

/// <summary>Sentinels share the hit count and recovery on each hard-armored target.</summary>
[RegisterComponent, AutoGenerateComponentPause]
public sealed partial class CMUSentinelSpitMarkComponent : Component
{
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan ExpiresAt;

    [DataField] public int Hits;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan ProtectedUntil;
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

        var mark = EnsureComp<CMUSentinelSpitMarkComponent>(target);
        var now = _timing.CurTime;
        if (now < mark.ProtectedUntil)
        {
            _popup.PopupEntity(Loc.GetString("cmu-sentinel-spit-protected"), target, shooter);
            return;
        }

        // Only the first hit starts the window. Follow-ups never extend it.
        if (mark.Hits == 0 || now >= mark.ExpiresAt)
        {
            mark.Hits = 0;
            mark.ExpiresAt = now + sentinel.HitWindow;
        }

        mark.Hits++;
        if (mark.Hits >= sentinel.HitsRequired)
        {
            mark.Hits = 0;
            if (_stun.TryParalyze(target, sentinel.Knockdown, true))
                mark.ProtectedUntil = now + sentinel.Knockdown + sentinel.Recovery;
            return;
        }

        var message = Loc.GetString("cmu-sentinel-spit-progress",
            ("hits", mark.Hits), ("required", sentinel.HitsRequired));
        _popup.PopupEntity(message, target, shooter);
    }
}
