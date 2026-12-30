using System.Linq;
using Content.Shared.Buckle.Components;
using Content.Shared.CMU14.Dropship.MultiDeck;
using Content.Shared.Coordinates.Helpers;
using Robust.Shared.Map;
using static Content.Shared._RMC14.Dropship.Weapon.DropshipTerminalWeaponsScreen;

namespace Content.Shared._RMC14.Dropship.Weapon;

public abstract partial class SharedDropshipWeaponSystem
{
    public bool IsMohawkSight(DropshipTerminalWeaponsComponent terminal, DropshipTerminalWeaponsComponent.Screen screen)
    {
        return terminal.Gunnery &&
               screen.FireMissionId == null &&
               screen.State is Target or Strike or StrikeWeapon or SelectingWeapon or StrikeVector &&
               TryGetEntity(screen.Weapon, out var weapon) &&
               TryComp<DropshipWeaponComponent>(weapon, out var mount) && mount.GunneryOnly;
    }

    protected bool TryResolveMohawkShot(
        Entity<DropshipTerminalWeaponsComponent> terminal,
        EntityUid gunner,
        bool first,
        NetEntity mark,
        Vector2i offset,
        out EntityUid weapon,
        out EntityUid ammo,
        out EntityCoordinates point)
    {
        weapon = ammo = default;
        point = default;
        var screen = first ? terminal.Comp.ScreenOne : terminal.Comp.ScreenTwo;
        if (!IsMohawkSight(terminal.Comp, screen) ||
            !_ui.IsUiOpen(terminal.Owner, DropshipTerminalWeaponsUi.Key, gunner) ||
            !_dropship.TryGetGridDropship(terminal, out var ship) ||
            !TryGetEntity(screen.Weapon, out var selected) ||
            !TryComp<DropshipWeaponComponent>(selected, out var mount) ||
            !_dropship.IsWeaponAttached((selected.Value, mount)) ||
            !_dropship.TryGetGridDropship(selected.Value, out var weaponShip) || weaponShip.Owner != ship.Owner)
            return false;

        if (!TryComp<BuckleComponent>(gunner, out var buckle) ||
            buckle.BuckledTo is not { } seat || !HasComp<MohawkGunnerySeatComponent>(seat) ||
            !_dropship.TryGetGridDropship(seat, out var seatShip) || seatShip.Owner != ship.Owner)
        {
            _popup.PopupCursor(Loc.GetString("cmu-mohawk-gunnery-seat"), gunner);
            return false;
        }

        if (!HasComp<DropshipInFlyByComponent>(ship))
        {
            _popup.PopupCursor(Loc.GetString("cmu-mohawk-aim-flyby"), gunner);
            return false;
        }

        if (terminal.Comp.Target is not { } target || target != terminal.Comp.CameraTarget ||
            GetNetEntity(target) != mark || !terminal.Comp.Targets.Any(t => t.Id == mark) ||
            !IsValidTarget(target) || !TryGetTargetEye(terminal, target, out _) ||
            ClampOffset(terminal, offset) != offset)
            return false;

        point = _transform.GetMoverCoordinates(target).SnapToGrid(EntityManager).Offset(offset);
        if (!CasDebug && !_area.CMUCanCASTarget(point))
        {
            _popup.PopupCursor(Loc.GetString("rmc-laser-designator-not-cas"), gunner);
            return false;
        }

        if (!CasDebug && mount.Skills != null && !_skills.HasSkills(gunner, mount.Skills))
        {
            _popup.PopupCursor(Loc.GetString("rmc-laser-designator-not-skilled"), gunner);
            return false;
        }

        weapon = selected.Value;
        if (_timing.CurTime < mount.NextFireAt)
        {
            _popup.PopupCursor(Loc.GetString("rmc-dropship-weapons-fire-cooldown", ("weapon", weapon)), gunner);
            return false;
        }

        if (!CanFire(weapon, DropshipWeaponStrikeType.Direct, gunner, weapon: mount) ||
            !TryGetWeaponAmmo((weapon, mount), out var loaded))
            return false;

        ammo = loaded.Owner;
        return true;
    }
}
