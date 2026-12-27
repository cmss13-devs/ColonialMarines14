using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared.CMU14.Xenomorphs.Pathogen.FogPillar;

/// <summary>
/// Mycelial Fog Pillar structure (CMSS13 PR #13560 parity).
/// Spawns harmless vision-obscuring spore fog clouds in a radius around the pillar,
/// smothers burning mobs and tile fires inside the fog, and clears its clouds when destroyed.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class CMUPathogenFogPillarComponent : Component
{
    [DataField, AutoNetworkedField]
    public EntProtoId CloudPrototype = "CMUPathogenFogPillarCloud";

    /// <summary>Radius in tiles for fog cloud placement (CMSS13: 5).</summary>
    [DataField, AutoNetworkedField]
    public int CloudRadius = 5;

    /// <summary>How often the pillar suppresses fire and refreshes fog vision blur.</summary>
    [DataField]
    public TimeSpan TickInterval = TimeSpan.FromSeconds(1);

    /// <summary>Fire stacks removed per tick from burning mobs inside the fog (CMSS13: 3).</summary>
    [DataField]
    public float FireSuppressionLevel = 3f;

    /// <summary>Duration subtracted per tick from TileFireComponent flames inside the fog.</summary>
    [DataField]
    public TimeSpan TileFireSuppression = TimeSpan.FromSeconds(3);

    /// <summary>Short vision-obscuring blur refreshed while non-Pathogen mobs stand in the fog.</summary>
    [DataField]
    public TimeSpan BlurDuration = TimeSpan.FromSeconds(1.5);

    [ViewVariables]
    public TimeSpan NextTickAt;

    [ViewVariables]
    public List<EntityUid> SpawnedClouds = new();

    [ViewVariables]
    public HashSet<Vector2i> CoveredTiles = new();

    [ViewVariables]
    public EntityUid? GridUid;
}
