using Content.Shared.CMU14.ZLevels.Ordnance;
using Robust.Shared.Map;

namespace Content.Shared._RMC14.Dropship.Weapon;

public abstract partial class SharedDropshipWeaponSystem
{
    [Dependency] private CMUTopDownOrdnanceSystem _topDownOrdnance = default!;

    /// <summary>Dispersed shots land on the first solid surface in their column.</summary>
    public bool CMUTryResolveRoofStrike(EntityCoordinates landing, MapCoordinates target, out MapCoordinates strikeAt)
    {
        strikeAt = target;
        if (!_area.CMUIsOnZNetwork(landing, out _))
            return false;

        strikeAt = _topDownOrdnance.GetTopSurface(target);
        return strikeAt.MapId != target.MapId;
    }
}
