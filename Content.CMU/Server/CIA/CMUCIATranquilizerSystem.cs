using Content.Shared._RMC14.Synth;
using Content.Shared.Bed.Sleep;
using Content.Shared.Humanoid;
using Content.Shared.Mobs.Systems;
using Content.Shared.Projectiles;
using Content.Shared.StatusEffectNew;

namespace Content.Server.CMU14.CIA;

[RegisterComponent]
public sealed partial class CMUCIATranquilizerComponent : Component
{
    [DataField(required: true)]
    public TimeSpan Duration;
}

/// <summary>Only wake a patient if this dart initiated sleep.</summary>
[RegisterComponent]
public sealed partial class CMUCIADartWakeComponent : Component;

public sealed partial class CMUCIATranquilizerSystem : EntitySystem
{
    [Dependency] private MobStateSystem _mobs = default!;
    [Dependency] private SleepingSystem _sleep = default!;
    [Dependency] private StatusEffectsSystem _effects = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<CMUCIATranquilizerComponent, ProjectileHitEvent>(OnHit);
        SubscribeLocalEvent<CMUCIADartWakeComponent, StatusEffectRemovedEvent>(OnExpired);
    }

    private void OnHit(Entity<CMUCIATranquilizerComponent> ent, ref ProjectileHitEvent args)
    {
        var target = args.Target;
        if (args.Handled || !HasComp<HumanoidProfileComponent>(target) || HasComp<SynthComponent>(target)
            || !_mobs.IsAlive(target))
            return;

        var asleep = HasComp<SleepingComponent>(target);
        if (_effects.TryUpdateStatusEffectDuration(target, SleepingSystem.StatusEffectForcedSleeping,
                out var effect, ent.Comp.Duration) && !asleep && HasComp<SleepingComponent>(target))
            EnsureComp<CMUCIADartWakeComponent>(effect.Value);
    }

    private void OnExpired(Entity<CMUCIADartWakeComponent> ent, ref StatusEffectRemovedEvent args)
    {
        if (!TerminatingOrDeleted(args.Target) && _mobs.IsAlive(args.Target))
            _sleep.TryWaking(args.Target);
    }
}
