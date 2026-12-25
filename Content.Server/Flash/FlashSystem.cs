using Content.Server.Administration;
using Content.Shared.Administration;
using Content.Shared.Flash;
using Content.Shared._RMC14.Xenonids.Screech;
using Content.Shared.Jittering;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.GameObjects.Components;
using Robust.Shared.Timing;
using Robust.Shared.Console;

namespace Content.Server.Flash;


public sealed partial class FlashSystem : SharedFlashSystem
{
    [Dependency] private SharedJitteringSystem _jitter = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private MovementModStatusSystem _movementMod = default!;
    [Dependency] private IConsoleHost _console = default!;

    public override void Initialize()
    {
        base.Initialize();
        _console.RegisterCommand("cmflashscreech", "Apply CMFlash first-hit screech effects to target", "cmflashscreech <uid>", CmFlashScreech);
    }

    [AdminCommand(AdminFlags.Fun)]
    private void CmFlashScreech(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length < 1 || !EntityUid.TryParse(args[0], out var uid))
        {
            shell.WriteError("Usage: cmflashscreech <uid>");
            return;
        }
        ApplyFlashMeleeScreechEffects(uid, null, null);
    }

    protected override bool ShouldSkipFlashDelay(EntityUid ent)
    {
        return TryComp<MetaDataComponent>(ent, out var meta) && meta.EntityPrototype?.ID == "CMFlash";
    }

    protected override void ApplyFlashMeleeScreechEffects(EntityUid target, EntityUid? user, EntityUid? used)
    {
        if (used != null && (!TryComp<MetaDataComponent>(used, out var meta) || meta.EntityPrototype?.ID != "CMFlash"))
            return;

        if (_mobState.IsDead(target))
            return;

        const float duration = 8f;
        var time = TimeSpan.FromSeconds(duration);

        // Character wiggle/jitter from queen screech
        _jitter.DoJitter(target, time, true, 3f, 8f);

        // Visual blindness + aimcone scatter from queen screech
        var blind = EnsureComp<ScreechBlindComponent>(target);
        blind.EndsAt = _timing.CurTime + time;
        Dirty(target, blind);

        // 25% slowdown for 8s
        _movementMod.TryUpdateMovementSpeedModDuration(target, MovementModStatusSystem.FlashSlowdown, time, 0.75f);
    }
}
