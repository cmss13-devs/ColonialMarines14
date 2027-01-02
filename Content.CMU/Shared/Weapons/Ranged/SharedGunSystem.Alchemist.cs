using Content.Shared._RMC14.Xenonids.Alchemist;

namespace Content.Shared.Weapons.Ranged.Systems;

public abstract partial class SharedGunSystem
{
    private TimeSpan CMUShotInterval(EntityUid user, TimeSpan interval)
    {
        return TryComp(user, out CMUAlchemistEffectsComponent? effects) && effects.CholinineUntil > Timing.CurTime
            ? interval * 1.3
            : interval;
    }

    // Use the same predicted sample as vanilla spread. The sample is in [-0.5, 0.5].
    private double CMUExtraSpread(EntityUid? user, int shot, float sample)
    {
        if (!TryComp(user, out CMUAlchemistEffectsComponent? effects))
            return 0;

        var now = Timing.CurTime;
        var degrees = effects.SagunineUntil > now ? 4 : 0;
        if (effects.PyrinineUntil > now)
            degrees += 2 * Math.Clamp(shot - 1, 0, 3);

        return Angle.FromDegrees(degrees * 2 * sample).Theta;
    }
}
