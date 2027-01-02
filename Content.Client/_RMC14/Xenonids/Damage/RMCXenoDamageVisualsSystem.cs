using Content.Shared._RMC14.Xenonids;
using Content.Shared._RMC14.Xenonids.Damage;
using Robust.Client.GameObjects;

namespace Content.Client._RMC14.Xenonids.Damage;

public sealed partial class RMCXenoDamageVisualsSystem : VisualizerSystem<RMCXenoDamageVisualsComponent>
{
    [Dependency] private SpriteSystem _sprite = default!;
    // CMU14: reuse the existing wound traversal after pose and opacity changes.
    private static readonly Enum DamageKey = RMCDamageVisualLayers.Base;
    [Dependency] private CMU14.Sprite.CMUActorSpriteSystem _actors = default!;
    // CMU14. Only the visualizer writes the damage slot. Track its active lifetime
    // separately from sprite visibility so container exits and fades stay correct.
    private readonly Dictionary<EntityUid, (MetaDataComponent Meta, SpriteComponent Sprite)> _active = new();
    internal int ActiveWounds => _active.Count;

    public override void Initialize()
    {
        base.Initialize();
        UpdatesAfter.Add(typeof(AppearanceSystem));
        UpdatesAfter.Add(typeof(XenoVisualizerSystem));
        UpdatesAfter.Add(typeof(Content.Client._RMC14.Sprite.RMCSpriteFadeSystem));
        UpdatesAfter.Add(typeof(Content.Client.Sprite.SpriteFadeSystem));
        SubscribeLocalEvent<RMCXenoDamageVisualsComponent, ComponentShutdown>(OnWoundRemoved); // CMU14
    }

    // CMU14
    private void OnWoundRemoved(Entity<RMCXenoDamageVisualsComponent> entity, ref ComponentShutdown args)
    {
        _active.Remove(entity.Owner);
        _actors.RestoreWound(entity.Owner);
    }

    public static int GetDamageVisualState(int states, int level)
    {
        if (states <= 0)
            return 0;

        return Math.Clamp(states - level + 1, 1, states);
    }
    // CMU14

    public override void FrameUpdate(float frameTime)
    {
        // CMU14. Skip healthy xenos, including the layer map lookup and animation check.
        // var query = EntityQueryEnumerator<RMCXenoDamageVisualsComponent, SpriteComponent>();
        // while (query.MoveNext(out var uid, out _, out var sprite))
        foreach (var (uid, (meta, sprite)) in _active)
        {
            if (meta.EntityPaused || sprite.Deleted)
                continue;
            // CMU14: if (!_sprite.LayerMapTryGet((uid, sprite), RMCDamageVisualLayers.Base, out var layer, false))
            //     continue;
            // SyncDamageAnimation((uid, sprite), layer);
            UpdateWound((uid, sprite));
        }
    }

    // CMU14
    internal void UpdateWound(Entity<SpriteComponent> entity)
    {
        if (_actors.KeepWound(entity) || !_sprite.LayerMapTryGet(entity.AsNullable(), DamageKey, out var layer, false))
            return;

        if (entity.Comp.Visible && !entity.Comp.ContainerOccluded)
            _actors.TryCombineWound(entity, layer);

        SyncDamageAnimation(entity, layer);
    }

    protected override void OnAppearanceChange(EntityUid uid, RMCXenoDamageVisualsComponent component, ref AppearanceChangeEvent args)
    {
        var sprite = args.Sprite;
        if (sprite == null ||
            !AppearanceSystem.TryGetData(uid, RMCDamageVisuals.State, out int level) ||
            // CMU14: !_sprite.LayerMapTryGet((uid, sprite), RMCDamageVisualLayers.Base, out var layer, false))
            !_sprite.LayerMapTryGet((uid, sprite), DamageKey, out var layer, false))
        {
            return;
        }

        if (level == 0)
        {
            _active.Remove(uid); // CMU14
            _actors.RestoreWound(uid); // CMU14
            _sprite.LayerSetVisible((uid, sprite), layer, false);
            return;
        }

        _sprite.LayerSetVisible((uid, sprite), layer, true);

        // CMU14
        var state = GetDamageVisualState(component.States, level);
        // CMU14
        string rsiState;
        if (AppearanceSystem.TryGetData(uid, RMCXenoStateVisuals.Downed, out bool downed) && downed)
        {
            rsiState = $"{component.Prefix}_downed_{state}";
        }
        else if (AppearanceSystem.TryGetData(uid, RMCXenoStateVisuals.Fortified, out bool fortified) && fortified)
        {
            rsiState = $"{component.Prefix}_fortify_{state}";
        }
        else if (AppearanceSystem.TryGetData(uid, RMCXenoStateVisuals.Resting, out bool resting) && resting)
        {
            rsiState = $"{component.Prefix}_rest_{state}";
        }
        else
        {
            rsiState = $"{component.Prefix}_walk_{state}";
        }

        // CMU14
        _active[uid] = (MetaData(uid), sprite);
        if (_actors.HasCombinedWound(uid, rsiState))
            return;
        _actors.RestoreWound(uid);
        if (!HasDamageVisualState(sprite, layer, rsiState))
        {
            _active.Remove(uid);
            _sprite.LayerSetVisible((uid, sprite), layer, false);
            return;
        }
        // CMU14

        _sprite.LayerSetRsiState((uid, sprite), layer, rsiState);
        SyncDamageAnimation((uid, sprite), layer);
    }

    // CMU14
    private static bool HasDamageVisualState(SpriteComponent sprite, int layer, string rsiState)
    {
        var spriteLayer = sprite[layer];
        var rsi = spriteLayer.ActualRsi ?? sprite.BaseRSI;

        return rsi != null && rsi.TryGetState(rsiState, out _);
    }
    // CMU14

    private void SyncDamageAnimation(Entity<SpriteComponent> spriteEnt, int damageLayer)
    {
        // CMU14: A hidden or single-frame wound has no animation to synchronize.
        var wound = spriteEnt.Comp.LayerData[damageLayer];
        // if (!_sprite.LayerMapTryGet(spriteEnt.AsNullable(), XenoVisualLayers.Base, out var baseLayer, false))
        if (!wound.Visible || wound.ActualState is not { IsAnimated: true } ||
            !_sprite.LayerMapTryGet(spriteEnt.AsNullable(), XenoVisualizerSystem.BaseKey, out var baseLayer, false))
            return;

        var baseSpriteLayer = spriteEnt.Comp[baseLayer];
        var damageSpriteLayer = spriteEnt.Comp[damageLayer];
        if (!baseSpriteLayer.Visible ||
            !damageSpriteLayer.Visible ||
            MathHelper.CloseTo(baseSpriteLayer.AnimationTime, damageSpriteLayer.AnimationTime, 0.001f))
        {
            return;
        }

        _sprite.LayerSetAnimationTime(spriteEnt.AsNullable(), damageLayer, baseSpriteLayer.AnimationTime);
    }
}
