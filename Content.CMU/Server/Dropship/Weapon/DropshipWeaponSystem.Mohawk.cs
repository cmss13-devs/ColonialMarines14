using Content.Shared._RMC14.Dropship.Weapon;
using Content.Shared.Popups;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._RMC14.Dropship.Weapon;

public sealed partial class DropshipWeaponSystem
{
    [Dependency] private IGameTiming _aimTiming = default!;
    [Dependency] private IRobustRandom _aimRandom = default!;
    [Dependency] private SharedPopupSystem _aimPopup = default!;
    private int _nextBurstId;

    public override void Initialize()
    {
        base.Initialize();
        Subs.BuiEvents<DropshipTerminalWeaponsComponent>(DropshipTerminalWeaponsUi.Key, subs =>
        {
            subs.Event<CMUMohawkAimMsg>(OnMohawkAim);
            subs.Event<CMUMohawkTriggerMsg>(OnMohawkTrigger);
        });
    }

    private void OnMohawkAim(Entity<DropshipTerminalWeaponsComponent> terminal, ref CMUMohawkAimMsg msg)
    {
        if (HasComp<CMUMohawkAimComponent>(terminal) ||
            !TryResolveMohawkShot(terminal, msg.Actor, msg.First, msg.Target, msg.Offset,
                out var weapon, out var ammo, out var point))
            return;

        AddComp(terminal.Owner, new CMUMohawkAimComponent
        {
            Id = ++_nextBurstId,
            First = msg.First,
            Gunner = msg.Actor,
            Target = msg.Target,
            Offset = msg.Offset,
            Point = point,
            Weapon = weapon,
            Ammo = ammo,
            StartedAt = _aimTiming.CurTime,
            WindowStart = TimeSpan.FromMilliseconds(_aimRandom.Next(550, 1201)),
        });
    }

    private void OnMohawkTrigger(Entity<DropshipTerminalWeaponsComponent> terminal, ref CMUMohawkTriggerMsg msg)
    {
        if (!TryComp<CMUMohawkAimComponent>(terminal, out var aim) ||
            aim.Id != msg.Id || aim.Gunner != msg.Actor)
            return;

        var elapsed = _aimTiming.CurTime - aim.StartedAt;
        ReleaseBurst(terminal, aim, elapsed >= aim.WindowStart && elapsed < aim.WindowStart + CMUMohawkAimComponent.Window);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var query = EntityQueryEnumerator<CMUMohawkAimComponent, DropshipTerminalWeaponsComponent>();
        while (query.MoveNext(out var uid, out var aim, out var terminal))
        {
            if (_aimTiming.CurTime >= aim.StartedAt + CMUMohawkAimComponent.Sweep)
                ReleaseBurst((uid, terminal), aim, false);
        }
    }

    private void ReleaseBurst(Entity<DropshipTerminalWeaponsComponent> terminal, CMUMohawkAimComponent aim, bool onTime)
    {
        RemComp<CMUMohawkAimComponent>(terminal);
        if (!TryResolveMohawkShot(terminal, aim.Gunner, aim.First, aim.Target, aim.Offset,
                out var weapon, out var ammo, out var point) ||
            weapon != aim.Weapon || ammo != aim.Ammo || point != aim.Point)
            return;

        if (TryFireWeapon(weapon, point, DropshipWeaponStrikeType.Direct, aim.Gunner, terminal.Comp,
                extraScatter: onTime ? 0 : CMUMohawkAimComponent.MissScatter))
        {
            var key = onTime ? "cmu-mohawk-aim-hit" : "cmu-mohawk-aim-miss";
            _aimPopup.PopupEntity(Loc.GetString(key), aim.Gunner, aim.Gunner);
        }
    }
}
