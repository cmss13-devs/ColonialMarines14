using Content.Shared.Tag;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Shared.CMU14.Vehicle.Flood;

public sealed class CMUSharedDrowningWaterSystem : EntitySystem
{
    private static readonly ProtoId<TagPrototype> CatwalkTag = "Catwalk";

    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private TagSystem _tag = default!;

    /// <summary>
    /// True when a catwalk or a laid bridge span sits over this water, so anyone on it is above the water rather
    /// than in it.
    /// </summary>
    public bool IsBridged(EntityUid water)
    {
        var xform = Transform(water);
        if (xform.GridUid is not { } grid || !TryComp(grid, out MapGridComponent? gridComp))
            return false;

        var anchored = _map.GetAnchoredEntitiesEnumerator(grid, gridComp, _map.TileIndicesFor(grid, gridComp, xform.Coordinates));
        while (anchored.MoveNext(out var uid))
        {
            if (_tag.HasTag(uid.Value, CatwalkTag))
                return true;
        }

        return false;
    }
}
