using System.Numerics;
using Content.Client._RMC14.Xenonids;
using Content.Client.Body;
using Content.Client.Damage;
using Content.Shared._RMC14.Xenonids;
using Content.Shared._RMC14.Xenonids.Damage;
using Content.Shared.Body;
using Content.Shared.CMU14.Surrender;
using Content.Shared.Humanoid;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Graphics.RSI;
using static Robust.Client.GameObjects.SpriteComponent;

namespace Content.Client.CMU14.Sprite;

/// <summary>
/// Use only combinations certified by the package builder. Keep every original map key,
/// layer index, marking and clothing slot. Restore the original before a body editor uses it.
/// </summary>
public sealed partial class CMUActorSpriteSystem : EntitySystem
{
    [Dependency] private SpriteSystem _sprites = default!;

    private static readonly Triplet Arms = new(HumanoidVisualLayers.RArm, HumanoidVisualLayers.LArm,
        HumanoidVisualLayers.RLeg, "r_arm", "l_arm", "r_leg", "CMUlimbs_arms");
    private static readonly Triplet Hands = new(HumanoidVisualLayers.RFoot, HumanoidVisualLayers.LHand,
        HumanoidVisualLayers.RHand, "r_foot", "l_hand", "r_hand", "CMUlimbs_hands");
    private sealed record Triplet(Enum First, Enum Second, Enum Third, string A, string B, string C, string Packed);

    private static readonly Enum Damage = RMCDamageVisualLayers.Base;
    private static readonly Enum Ovipositor = XenoVisualLayers.Ovipositor;
    private const string Injured = "CMUinjured_";
    private readonly Dictionary<RSI.StateId, RSI.StateId> _injuredIds = new();
    private readonly HashSet<EntityUid> _groupedBodies = new();
    private readonly HashSet<EntityUid> _pendingBodies = new();
    private readonly record struct WoundPair(int Index, Layer Pose, Layer Wound, RSI.StateId Original, RSI.StateId Combined);
    private readonly Dictionary<EntityUid, WoundPair> _wounds = new();

    public override void Initialize()
    {
        base.Initialize();
        UpdatesAfter.Add(typeof(AppearanceSystem));
        UpdatesAfter.Add(typeof(VisualBodySystem));
        UpdatesAfter.Add(typeof(DamageVisualsSystem));
        SubscribeLocalEvent<VisualBodyComponent, ComponentInit>(OnBodyInit);
        SubscribeLocalEvent<VisualBodyComponent, ComponentShutdown>(OnBodyShutdown);
        SubscribeLocalEvent<RMCXenoDamageVisualsComponent, ComponentShutdown>(OnWoundShutdown);
    }

    private void OnBodyInit(Entity<VisualBodyComponent> entity, ref ComponentInit args)
        => QueueBody(entity.Owner);

    private void OnBodyShutdown(Entity<VisualBodyComponent> entity, ref ComponentShutdown args)
    {
        RestoreBody(entity.Owner);
        _pendingBodies.Remove(entity.Owner);
    }

    private void OnWoundShutdown(Entity<RMCXenoDamageVisualsComponent> entity, ref ComponentShutdown args)
        => RestoreWound(entity.Owner);

    // Body art is static between clothing, organ, damage and appearance edits.
    // Coalesce all edits, including repeated predicted updates, into one validation.
    internal void QueueBody(EntityUid uid) => _pendingBodies.Add(uid);

    public override void FrameUpdate(float frameTime)
    {
        if (_pendingBodies.Count == 0)
            return;

        foreach (var uid in _pendingBodies)
        {
            if (HasComp<VisualBodyComponent>(uid) && TryComp<SpriteComponent>(uid, out var sprite))
                RefreshBody((uid, sprite));
        }
        _pendingBodies.Clear();
    }

    private static bool Plain(Layer layer, RSI rsi) =>
        layer.ActualRsi == rsi && layer.ActualState is { IsAnimated: false, RsiDirections: RsiDirectionType.Dir4 }
        && layer.Shader == null && layer.ShaderPrototype == null && layer.CopyToShaderParameters == null
        && layer.Scale == Vector2.One && layer.Offset == Vector2.Zero && layer.Rotation == Angle.Zero
        && layer.DirOffset == DirectionOffset.None;

    // Copies can have their own opacity or shaders applied after they leave the actor systems.
    internal void RestoreForCopy(EntityUid uid)
    {
        if (_groupedBodies.Contains(uid))
            RestoreBody(uid);
        RestoreWound(uid);
    }

    internal void RestoreBody(EntityUid uid)
    {
        QueueBody(uid);
        if (!_groupedBodies.Remove(uid) || !TryComp<SpriteComponent>(uid, out var sprite))
            return;
        RestoreTriplet((uid, sprite), Arms);
        RestoreTriplet((uid, sprite), Hands);
    }

    private void RestoreTriplet(Entity<SpriteComponent?> sprite, Triplet group)
    {
        if (!_sprites.TryGetLayer(sprite, group.First, out var first, false) || first.State.Name != group.Packed)
            return;

        _sprites.LayerSetRsiState(first, group.A);
        if (_sprites.TryGetLayer(sprite, group.Second, out var second, false))
            _sprites.LayerSetVisible(second, true);
        if (_sprites.TryGetLayer(sprite, group.Third, out var third, false))
            _sprites.LayerSetVisible(third, true);
    }

    private void RefreshBody(Entity<SpriteComponent> body)
    {
        if (body.Comp.GranularLayersRendering || HasComp<CMUSurrenderComponent>(body))
        {
            if (_groupedBodies.Remove(body.Owner))
            {
                RestoreTriplet(body.AsNullable(), Arms);
                RestoreTriplet(body.AsNullable(), Hands);
            }
            return;
        }

        // Evaluate both sides independently. A tattoo or a missing arm doesn't affect hands.
        if (TryGroup(body, Arms) | TryGroup(body, Hands))
            _groupedBodies.Add(body.Owner);
        else
            _groupedBodies.Remove(body.Owner);
    }

    private bool TryGroup(Entity<SpriteComponent> body, Triplet group)
    {
        var sprite = body.AsNullable();
        if (!_sprites.LayerMapTryGet(sprite, group.First, out var index, false))
            return false;
        var layers = body.Comp.LayerData;
        var first = layers[index];
        var grouped = first.State.Name == group.Packed;
        if ((grouped || first.State.Name == group.A) && first.Visible && first.ActualRsi is { } rsi &&
            rsi.TryGetState(group.Packed, out _) &&
            _sprites.LayerMapTryGet(sprite, group.Second, out var second, false) && second > index &&
            _sprites.LayerMapTryGet(sprite, group.Third, out var third, false) && third > second &&
            NoDrawBetween(layers, index, second) && NoDrawBetween(layers, second, third) &&
            layers[second].State.Name == group.B && layers[third].State.Name == group.C &&
            layers[second].Visible == !grouped && layers[third].Visible == !grouped &&
            first.Color == layers[second].Color && first.Color == layers[third].Color &&
            Plain(first, rsi) && Plain(layers[second], rsi) && Plain(layers[third], rsi))
        {
            if (!grouped)
            {
                _sprites.LayerSetRsiState(first, group.Packed);
                _sprites.LayerSetVisible(layers[second], false);
                _sprites.LayerSetVisible(layers[third], false);
            }
            return true;
        }
        if (grouped)
            RestoreTriplet(sprite, group);
        return false;
    }

    // The standard body reserves hidden damage slots between limbs. Treat a newly
    // visible wound or marking as a draw-order barrier, even if only one pixel changes.
    private static bool NoDrawBetween(IReadOnlyList<Layer> layers, int first, int next)
    {
        for (var i = first + 1; i < next; i++)
        {
            if (layers[i].Visible && !layers[i].Blank)
                return false;
        }
        return true;
    }

    internal void RestoreWound(EntityUid uid)
    {
        if (!_wounds.Remove(uid, out var pair) || !TryComp<SpriteComponent>(uid, out var sprite))
            return;
        if (_sprites.TryGetLayer((uid, sprite), XenoVisualizerSystem.BaseKey, out var pose, false) && pose == pair.Pose)
            _sprites.LayerSetVisible(pose, true);
        if (_sprites.TryGetLayer((uid, sprite), Damage, out var wound, false) &&
            wound == pair.Wound && wound.State == pair.Combined)
            _sprites.LayerSetRsiState(wound, pair.Original);
    }

    internal bool HasCombinedWound(EntityUid uid, string state) =>
        _wounds.TryGetValue(uid, out var pair) && pair.Original.Name == state;

    private static bool Compatible(SpriteComponent sprite, Layer pose, Layer wound) =>
        sprite.Color.A == 1f && !sprite.GranularLayersRendering && wound.Visible &&
        pose.State.Name == "alive" && pose.Color == wound.Color && wound.Color.A == 1f &&
        wound.ActualRsi is { } rsi && Plain(pose, rsi) && Plain(wound, rsi);

    // Recheck the cheap draw properties, including fades, every frame. A layer
    // insertion invalidates the cached pair even when the texture names still match.
    internal bool KeepWound(Entity<SpriteComponent> entity)
    {
        if (!_wounds.TryGetValue(entity.Owner, out var pair))
            return false;
        var layers = entity.Comp.LayerData;
        if (pair.Index < layers.Count && layers[pair.Index] == pair.Wound && layers[pair.Index - 1] == pair.Pose &&
            !pair.Pose.Visible && pair.Wound.State == pair.Combined && Compatible(entity.Comp, pair.Pose, pair.Wound))
            return true;

        RestoreWound(entity.Owner);
        return false;
    }

    internal void TryCombineWound(Entity<SpriteComponent> entity, int index)
    {
        var layers = entity.Comp.LayerData;
        if (index <= 0 || !layers[index].Visible)
            return;

        var pose = layers[index - 1];
        var wound = layers[index];
        if (!pose.Visible || !Compatible(entity.Comp, pose, wound))
            return;

        var key = wound.State;
        if (!_injuredIds.TryGetValue(key, out var combined))
            _injuredIds[key] = combined = Injured + key.Name;

        var sprite = entity.AsNullable();
        if (!wound.ActualRsi!.TryGetState(combined, out _) ||
            !_sprites.LayerMapTryGet(sprite, XenoVisualizerSystem.BaseKey, out var poseIndex, false) ||
            poseIndex + 1 != index || _sprites.LayerMapTryGet(sprite, Ovipositor, out _, false))
            return;

        _wounds[entity.Owner] = new WoundPair(index, pose, wound, key, combined);
        _sprites.LayerSetRsiState(wound, combined);
        _sprites.LayerSetVisible(pose, false);
    }
}
