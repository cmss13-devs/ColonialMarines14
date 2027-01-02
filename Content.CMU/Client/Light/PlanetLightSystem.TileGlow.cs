using Robust.Shared.Prototypes;

namespace Content.Client.Light.EntitySystems;

public sealed partial class PlanetLightSystem
{
    // A second edit in the same tick can change a floor to lava.
    internal uint CMUTileRevision { get; private set; }

    private void InitializeCMUTileGlow()
    {
        SubscribeLocalEvent<TileChangedEvent>((ref TileChangedEvent _) => CMUTileRevision++);
        SubscribeLocalEvent<PrototypesReloadedEventArgs>(_ => CMUTileRevision++);
    }
}
