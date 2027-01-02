using Content.Shared._RMC14.Xenonids;
using Content.Shared.CMU14.Xenomorphs.Larva;
using Robust.Client.GameObjects;

namespace Content.Client._RMC14.Xenonids;

public sealed partial class XenoVisualizerSystem
{
    // The engine takes System.Enum. Box each key once instead of once per xeno per check.
    internal static readonly Enum BaseKey = XenoVisualLayers.Base;
    private static readonly Enum FortifyKey = XenoVisualLayers.Fortify;
    private static readonly Enum CrestKey = XenoVisualLayers.Crest;
    private static readonly Enum BurrowKey = XenoVisualLayers.Burrow;
    private static readonly Enum OvipositorKey = XenoVisualLayers.Ovipositor;
    private static readonly Enum BloodyKey = BloodyLarvaVisuals.Bloody;
    private bool _refreshPoses = true;

    private void RefreshPredictedPoses()
    {
        if (!_refreshPoses)
            return;

        _refreshPoses = false;
        var query = EntityQueryEnumerator<XenoComponent, SpriteComponent, AppearanceComponent>();
        while (query.MoveNext(out var uid, out _, out var sprite, out var appearance))
        {
            if (!_animateQuery.HasComp(uid))
                UpdateSprite((uid, sprite, null, appearance, null, null));
        }
    }
}
