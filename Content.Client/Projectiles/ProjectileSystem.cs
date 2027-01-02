using Content.Shared.Projectiles;
// CMU14: using Content.Shared.Weapons.Ranged.Systems;
// CMU14: using Robust.Client.Animations;
using Content.Client.CMU14.Weapons.Ranged;
using Robust.Client.GameObjects;
using TimedDespawnComponent = Robust.Shared.Spawners.TimedDespawnComponent;

namespace Content.Client.Projectiles;

public sealed partial class ProjectileSystem : SharedProjectileSystem
{
    // CMU14: [Dependency] private AnimationPlayerSystem _player = default!;
    // CMU14: [Dependency] private SpriteSystem _sprite = default!;
    [Dependency] private CMUCombatEffectSystem _combatEffects = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeAllEvent<ImpactEffectEvent>(OnProjectileImpact);
    }

    private void OnProjectileImpact(ImpactEffectEvent ev)
    {
        var coords = GetCoordinates(ev.Coordinates);

        if (Deleted(coords.EntityId))
            return;

        var ent = Spawn(ev.Prototype, coords);
        // CMU14: only add 3D presentation metadata while a 3D view is open.
        if (EntityManager.System<Content.Client.CMU14.ThreeD.Scene.CMU3DLiveSceneSystem>().IsOpen)
            EnsureComp<Content.Client.CMU14.ThreeD.Scene.CMU3DCombatVisualComponent>(ent);
        // CMU14

        if (TryComp<SpriteComponent>(ent, out var sprite))
        {
            // CMU14: sprite[EffectLayers.Unshaded].AutoAnimated = false;
            // _sprite.LayerMapTryGet((ent, sprite), EffectLayers.Unshaded, out var layer, false);
            // var state = _sprite.LayerGetRsiState((ent, sprite), layer);
            var lifetime = 0.5f;

            if (TryComp<TimedDespawnComponent>(ent, out var despawn))
                lifetime = despawn.Lifetime;

            _combatEffects.StartFlick((ent, sprite), lifetime); // CMU14
            /* CMU14: timed despawn can run before the animation completes.
            var anim = new Animation()
            {
                Length = TimeSpan.FromSeconds(lifetime),
                AnimationTracks =
                {
                    new AnimationTrackSpriteFlick()
                    {
                        LayerKey = EffectLayers.Unshaded,
                        KeyFrames =
                        {
                            new AnimationTrackSpriteFlick.KeyFrame(state.Name, 0f),
                        }
                    }
                }
            };

            _player.Play(ent, anim, "impact-effect");
            */
        }
    }
}
