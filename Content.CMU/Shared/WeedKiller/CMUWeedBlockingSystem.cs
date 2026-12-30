using Robust.Shared.GameStates;
using Robust.Shared.Map;

namespace Content.Shared.CMU14.WeedKiller;

/// <summary>Temporary weed suppression left behind by Consecrate.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class CMUWeedBlockingZoneComponent : Component
{
    [DataField, AutoNetworkedField]
    public float Radius;
}

public sealed partial class CMUWeedBlockingSystem : EntitySystem
{
    [Dependency] private SharedTransformSystem _transform = default!;

    public bool IsWeedKilled(MapCoordinates coordinates)
    {
        if (coordinates.MapId == MapId.Nullspace)
            return false;

        var query = EntityQueryEnumerator<CMUWeedBlockingZoneComponent, TransformComponent>();
        while (query.MoveNext(out _, out var zone, out var xform))
        {
            if (xform.MapID == coordinates.MapId &&
                (_transform.GetWorldPosition(xform) - coordinates.Position).LengthSquared() <= zone.Radius * zone.Radius)
                return true;
        }

        return false;
    }
}
