using System.Text;
using Content.Client.CMU14.Audio;
using Content.Client.CMU14.Particles;
using Content.Client.CMU14.Weapons.Ranged;
using Content.Client.CMU14.ZLevels.Core;
using Content.Client.Light;
using Content.Client.UserInterface.Systems.Chat.Widgets;
using Content.Client.Viewport;
using Content.Shared._RMC14.Xenonids;
using Content.Shared.Body;
using Content.Shared.Effects;
using Content.Shared.Mobs.Components;
using Content.Shared.Movement.Components;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Client.ComponentTrees;
using Robust.Client.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Physics;

namespace Content.Client.CMU14.Diagnostics.Performance;

public sealed partial class CMUClientPerformanceSystem
{
    private (long Reused, long Rebuilt, long Replaced, long Tiles, long Rects) _ambient;
    private (long Reused, long Rebuilt) _occlusion;
    private (long Reused, long Built) _chatBodies;
    private (long Traced, long Reused) _audioRays;

    private void ResetAmbientCounters()
    {
        _audioRays = EntityManager.System<CMUAudioOcclusionSystem>().Counts;
        _chatBodies = CMUChatMessageLabel.Counts;
        _ambient = _overlays.TryGetOverlay<BeforeLightTargetOverlay>(out var light)
            ? (light.Reused, light.Rebuilt, light.Replaced, light.TilesSubmitted, light.RectanglesDrawn)
            : default;
        _occlusion = _overlays.TryGetOverlay<AmbientOcclusionOverlay>(out var ao)
            ? (ao.CMUReused, ao.CMURebuilt)
            : default;
    }

    private void AppendSceneCounts(StringBuilder text)
    {
        var last = _ambient;
        var previousAo = _occlusion;
        var previousRays = _audioRays;
        var streams = EntityManager.System<CMUAudioOcclusionSystem>().TakeStreamCounts();
        var previousChat = _chatBodies;
        ResetAmbientCounters();
        text.AppendLine($"chat-text-window: reused={_chatBodies.Reused - previousChat.Reused} built={_chatBodies.Built - previousChat.Built}");
        text.AppendLine($"audio-occlusion-window: traced={_audioRays.Traced - previousRays.Traced} reused={_audioRays.Reused - previousRays.Reused}");
        text.AppendLine($"audio-stream-window: updates={streams.Updates} visits={streams.Visits} projected={streams.Projections} inactive={streams.Finished} muted={streams.Muted} rangeReads={streams.RangeReads} playbackReads={streams.PlaybackReads} volumeWrites={streams.Volume} filterWrites={streams.Occlusion} positionWrites={streams.Position} velocityWrites={streams.Velocity}");
        text.AppendLine($"audio-workers-window: maxCallbackMs={F(streams.MaxCallbackMs)} maxFirstToLastMs={F(streams.MaxSpanMs)}");
        if (_reader is { PeakAudioFrame: >= 0 } reader)
        {
            var pass = reader.PeakPass;
            text.Append($"audio-peak: frame={reader.PeakAudioFrame} engineMs={F(reader.PeakAudioMs)}");
            if (pass.Visits > 0)
            {
                var outside = Math.Max(0, reader.PeakAudioMs - pass.SpanMs);
                text.Append($" visits={pass.Visits} projected={pass.Projections} inactive={pass.Inactive} submitted={pass.Submitted}");
                text.Append($" maxCallbackMs={F(pass.CallbackMs)} firstToLastMs={F(pass.SpanMs)} outsideCallbacksMs={F(outside)}");
                text.Append($" finishMs={F(pass.FinishMs)} combinedMs={F(reader.PeakAudioMs + pass.FinishMs)}");
            }
            text.AppendLine();
        }
        text.AppendLine($"occlusion-window: reused={_occlusion.Reused - previousAo.Reused} rebuilt={_occlusion.Rebuilt - previousAo.Rebuilt}");
        text.AppendLine($"ambient-window: reused={_ambient.Reused - last.Reused} rebuilt={_ambient.Rebuilt - last.Rebuilt} replaced={_ambient.Replaced - last.Replaced} roofTiles={_ambient.Tiles - last.Tiles} drawnRects={_ambient.Rects - last.Rects}");
        text.AppendLine($"actor-interpolation-latest: combinedMoves={EntityManager.System<CMUClientZLevelsSystem>().CombinedActorMoves}");

        // One bounded spatial query per report, never in the regular frame path.
        // The sprite tree is the same source as Clyde's gather. This is a count
        // of nearby candidates, before clipping, FOV or per-layer visibility.
        var view = ScalingViewport.LastZRenderDebugStats;
        if (!view.UsedZRender || view.BaseMapId == MapId.Nullspace || view.ViewportWorldArea <= 0f)
            return;
        var scene = CountScene(view.BaseMapId, view.ViewportWorldAabb);
        text.AppendLine($"combat-candidates: directionalInput={scene.DirectionalInput} hitFlashes={scene.Hits} muzzleFlashes={scene.Flashes} impactFlicks={scene.Flicks} globalLiveParticles={EntityManager.System<ParticleSystem>().LiveParticleCount}");
        text.AppendLine($"actor-sprite-candidates: humanoids={scene.Humanoids} humanoidLayers={scene.HumanoidLayers} limbGroups={scene.LimbGroups} xenos={scene.Xenos} xenoLayers={scene.XenoLayers} combinedWounds={scene.CombinedWounds} layersSaved={scene.BodySavings + scene.CombinedWounds}");
        text.AppendLine($"sprite-layer-candidates: layers={scene.Layers} drawable={scene.Drawable} shaderLayers={scene.ShaderLayers} combinedWalls={scene.CombinedWalls} emptySprites={scene.EmptySprites}");
        text.AppendLine($"viewport-candidates: map={view.BaseMapId} sprites={scene.Sprites} anchored={scene.Anchored} mobs={scene.Mobs} spent={scene.Spent} live={scene.Live} playing={scene.Playing} truncated={scene.Truncated}");
    }

    internal SceneCounts CountScene(MapId map, Box2 bounds)
    {
        var scene = new SceneCounts(GetEntityQuery<MobStateComponent>(), GetEntityQuery<CartridgeAmmoComponent>(),
            GetEntityQuery<AnimationPlayerComponent>(), GetEntityQuery<VisualBodyComponent>(), GetEntityQuery<XenoComponent>(),
            GetEntityQuery<InputMoverComponent>(), GetEntityQuery<ColorFlashEffectComponent>(), GetEntityQuery<CMUCombatEffectComponent>());
        EntityManager.System<SpriteTreeSystem>().QueryAabb(ref scene,
            static (ref SceneCounts state, in ComponentTreeEntry<SpriteComponent> entry) => state.Visit(entry),
            map, bounds, approx: true);
        return scene;
    }

    internal struct SceneCounts(EntityQuery<MobStateComponent> mobs, EntityQuery<CartridgeAmmoComponent> ammo,
        EntityQuery<AnimationPlayerComponent> players, EntityQuery<VisualBodyComponent> bodies, EntityQuery<XenoComponent> xenos,
        EntityQuery<InputMoverComponent> movers, EntityQuery<ColorFlashEffectComponent> hits, EntityQuery<CMUCombatEffectComponent> effects)
    {
        public int Sprites, Anchored, Mobs, Spent, Live, Playing;
        public int DirectionalInput, Hits, Flashes, Flicks;
        public int Layers, Drawable, ShaderLayers, CombinedWalls, EmptySprites;
        public int Humanoids, HumanoidLayers, LimbGroups, BodySavings, Xenos, XenoLayers, CombinedWounds;
        public bool Truncated;

        public bool Visit(in ComponentTreeEntry<SpriteComponent> entry)
        {
            if (Sprites >= 8192)
            {
                Truncated = true;
                return false;
            }
            Sprites++;
            var layers = entry.Component.LayerData;
            var xeno = xenos.HasComp(entry.Uid);
            var humanoid = !xeno && bodies.HasComp(entry.Uid);
            Layers += layers.Count;
            var before = Drawable;
            for (var i = 0; i < layers.Count; i++)
            {
                var layer = layers[i];
                if (!layer.Visible || layer.Blank || layer.CopyToShaderParameters != null)
                    continue;
                Drawable++;
                if (layer.Shader != null)
                    ShaderLayers++;
                if (layer.State.Name?.StartsWith("CMUwall_", StringComparison.Ordinal) == true)
                    CombinedWalls++;
                else if (humanoid && layer.State.Name is "CMUlimbs_arms" or "CMUlimbs_hands"
                         or "CMUbody_limbs" or "CMUbody_ends" or "CMUbody_m" or "CMUbody_f")
                {
                    LimbGroups++;
                    BodySavings += layer.State.Name switch
                    {
                        "CMUbody_limbs" or "CMUbody_ends" => 3,
                        "CMUbody_m" or "CMUbody_f" => 1,
                        _ => 2,
                    };
                }
                else if (xeno && layer.State.Name?.StartsWith("CMUinjured_", StringComparison.Ordinal) == true)
                    CombinedWounds++;
            }
            if (xeno)
            {
                Xenos++;
                XenoLayers += Drawable - before;
            }
            else if (humanoid)
            {
                Humanoids++;
                HumanoidLayers += Drawable - before;
            }
            if (before == Drawable)
                EmptySprites++;
            if (entry.Transform.Anchored)
                Anchored++;
            if (mobs.HasComp(entry.Uid))
            {
                Mobs++;
                if (movers.TryComp(entry.Uid, out var mover) && mover.HasDirectionalMovement)
                    DirectionalInput++;
            }
            if (hits.HasComp(entry.Uid))
                Hits++;
            if (effects.TryComp(entry.Uid, out var effect))
            {
                if (effect.MuzzleFlash)
                    Flashes++;
                else
                    Flicks++;
            }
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
