using System.Text;
using Content.Client.Light;
using Content.Client.Viewport;
using Content.Shared.Mobs.Components;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Client.ComponentTrees;
using Robust.Client.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Physics;

namespace Content.Client.CMU14.Diagnostics.Performance;

public sealed partial class CMUClientPerformanceSystem
{
    private (long Reused, long Rebuilt, long Replaced, long Tiles, long Rects) _ambient;

    private void ResetAmbientCounters()
    {
        _ambient = _overlays.TryGetOverlay<BeforeLightTargetOverlay>(out var light)
            ? (light.Reused, light.Rebuilt, light.Replaced, light.TilesSubmitted, light.RectanglesDrawn)
            : default;
    }

    private void AppendSceneCounts(StringBuilder text)
    {
        var last = _ambient;
        ResetAmbientCounters();
        text.AppendLine($"ambient-window: reused={_ambient.Reused - last.Reused} rebuilt={_ambient.Rebuilt - last.Rebuilt} replaced={_ambient.Replaced - last.Replaced} roofTiles={_ambient.Tiles - last.Tiles} drawnRects={_ambient.Rects - last.Rects}");

        // One bounded spatial query per report, never in the regular frame path.
        // The sprite tree is the same source as Clyde's gather. This is a count
        // of nearby candidates, before clipping, FOV or per-layer visibility.
        var view = ScalingViewport.LastZRenderDebugStats;
        if (!view.UsedZRender || view.BaseMapId == MapId.Nullspace || view.ViewportWorldArea <= 0f)
            return;
        var scene = CountScene(view.BaseMapId, view.ViewportWorldAabb);
        text.AppendLine($"viewport-candidates: map={view.BaseMapId} sprites={scene.Sprites} anchored={scene.Anchored} mobs={scene.Mobs} spent={scene.Spent} live={scene.Live} playing={scene.Playing} truncated={scene.Truncated}");
    }

    internal SceneCounts CountScene(MapId map, Box2 bounds)
    {
        var scene = new SceneCounts(GetEntityQuery<MobStateComponent>(), GetEntityQuery<CartridgeAmmoComponent>(),
            GetEntityQuery<AnimationPlayerComponent>());
        EntityManager.System<SpriteTreeSystem>().QueryAabb(ref scene,
            static (ref SceneCounts state, in ComponentTreeEntry<SpriteComponent> entry) => state.Visit(entry),
            map, bounds, approx: true);
        return scene;
    }

    internal struct SceneCounts(EntityQuery<MobStateComponent> mobs, EntityQuery<CartridgeAmmoComponent> ammo,
        EntityQuery<AnimationPlayerComponent> players)
    {
        public int Sprites, Anchored, Mobs, Spent, Live, Playing;
        public bool Truncated;

        public bool Visit(in ComponentTreeEntry<SpriteComponent> entry)
        {
            if (Sprites >= 8192)
            {
                Truncated = true;
                return false;
            }
            Sprites++;
            if (entry.Transform.Anchored)
                Anchored++;
            if (mobs.HasComp(entry.Uid))
                Mobs++;
            if (ammo.TryComp(entry.Uid, out var cartridge))
            {
                if (cartridge.Spent)
                    Spent++;
                else
                    Live++;
            }
            if (players.TryComp(entry.Uid, out var player) && player.PlayingAnimationCount > 0)
                Playing++;
            return true;
        }
    }
}
