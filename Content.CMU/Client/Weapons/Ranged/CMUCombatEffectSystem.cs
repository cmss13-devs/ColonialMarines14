using Content.Client.Effects;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Client.GameObjects;

namespace Content.Client.CMU14.Weapons.Ranged;

/// <summary>
/// One-shot client effects. Their state dies with the entity even when a timed
/// despawn or a map change removes it before the last animation frame.
/// </summary>
[RegisterComponent]
public sealed partial class CMUCombatEffectComponent : Component
{
    public float Duration;
    public float Elapsed;
    public bool MuzzleFlash;
    public int Layer = -1;
    public float LastFrame;
}

public sealed partial class CMUCombatEffectSystem : EntitySystem
{
    [Dependency] private SpriteSystem _sprites = default!;
    [Dependency] private SharedPointLightSystem _lights = default!;

    public void StartFlash(EntityUid uid, float duration)
    {
        var effect = AddComp<CMUCombatEffectComponent>(uid);
        effect.Duration = duration;
        effect.MuzzleFlash = true;
    }

    public void StartFlick(Entity<SpriteComponent> ent, float duration)
    {
        var effect = AddComp<CMUCombatEffectComponent>(ent);
        effect.Duration = duration;
        if (!_sprites.LayerMapTryGet(ent.AsNullable(), EffectLayers.Unshaded, out var layer, false))
            return;

        _sprites.LayerSetAutoAnimated(ent.AsNullable(), layer, false);
        var stateId = _sprites.LayerGetRsiState(ent.AsNullable(), layer);
        if (_sprites.LayerGetEffectiveRsi(ent.AsNullable(), layer) is not { } rsi || !rsi.TryGetState(stateId, out var state))
            return;

        // The layer is already on the requested state. Stop on its last frame
        // just as AnimationTrackSpriteFlick does, without reassigning it every frame.
        effect.Layer = layer;
        effect.LastFrame = Math.Max(0f, state.AnimationLength - 0.01f);
    }

    public override void FrameUpdate(float frameTime)
    {
        var query = EntityQueryEnumerator<CMUCombatEffectComponent, SpriteComponent>();
        while (query.MoveNext(out var uid, out var effect, out var sprite))
        {
            var previous = effect.Elapsed;
            effect.Elapsed += frameTime;
            var finished = effect.Elapsed >= effect.Duration;
            if (effect.MuzzleFlash)
            {
                var alpha = finished ? 0f : 1f - effect.Elapsed / effect.Duration;
                _sprites.SetColor((uid, sprite), Color.White.WithAlpha(alpha));
                if (TryComp(uid, out PointLightComponent? light))
                {
                    _lights.SetEnergy(uid, 5f * alpha, light);
                    if (finished)
                        _lights.SetEnabled(uid, false, light);
                }
            }
            else if (effect.Layer >= 0 && previous < effect.LastFrame)
            {
                _sprites.LayerSetAnimationTime((uid, sprite), effect.Layer, Math.Min(effect.LastFrame, effect.Elapsed));
            }

            if (!finished)
                continue;

            // Match EffectVisualizerSystem's AnimationCompletedEvent handling.
            if (HasComp<EffectVisualsComponent>(uid))
                QueueDel(uid);
            else
                RemCompDeferred<CMUCombatEffectComponent>(uid);
        }
    }
}
