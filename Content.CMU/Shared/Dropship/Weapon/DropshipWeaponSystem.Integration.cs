using Content.Shared.CMU14.Round;

namespace Content.Shared._RMC14.Dropship.Weapon;

public abstract partial class SharedDropshipWeaponSystem
{
    // Fire missions can already have zero travel. Only adjust time between release and the final marker.
    private static TimeSpan AdjustTravelTime(DropshipAmmoComponent ammo, TimeSpan travel)
    {
        var adjusted = travel + ammo.ImpactDelayAdjustment;
        return adjusted > TimeSpan.Zero ? adjusted : TimeSpan.Zero;
    }

    public string? GetConsoleFaction(EntityUid console)
    {
        if (TryComp(console, out WhitelistedShuttleComponent? whitelist) &&
            !string.IsNullOrWhiteSpace(whitelist.Faction))
        {
            return whitelist.Faction;
        }

        return _dropship.TryGetGridFaction(console, out var faction) ? faction : null;
    }

    public void SetTerminalTarget(Entity<DropshipTerminalWeaponsComponent> terminal, EntityUid? target)
    {
        SetTarget(terminal, target);
        RefreshWeaponsUI(terminal);
    }
}
