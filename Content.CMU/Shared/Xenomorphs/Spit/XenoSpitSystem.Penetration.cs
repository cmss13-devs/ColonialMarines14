using Content.Shared._RMC14.Armor;
using Content.Shared.Projectiles;
using Robust.Shared.Random;

namespace Content.Shared._RMC14.Xenonids.Projectile.Spit;

/// <summary>Bonus on the firing caste so shared projectile prototypes retain their original effects.</summary>
[RegisterComponent]
public sealed partial class CMUSpitPenetrationComponent : Component
{
    [DataField] public int AcidPiercing = 5;
    [DataField] public float HardArmorBypass;
}

public sealed partial class XenoSpitSystem
{
    [Dependency] private IRobustRandom _spitRandom = default!;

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

    // Ordinary Sentinel spit has no damage roll. Only the hard armor knockdown veto is bypassed.
    private bool BypassesHardArmor(EntityUid spit)
    {
        return TryComp(spit, out ProjectileComponent? projectile) &&
               TryComp(projectile.Shooter, out CMUSpitPenetrationComponent? bonus) &&
               bonus.HardArmorBypass > 0 && _spitRandom.Prob(bonus.HardArmorBypass);
    }
}
