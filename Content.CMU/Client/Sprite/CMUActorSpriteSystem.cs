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

    // Box each key once. A group is a contiguous run of drawable layers, with any
    // number of empty reservation slots between them. Never cross live artwork.
    private readonly record struct Part(Enum Key, string State);
    private sealed record Group(string Packed, params Part[] Parts);
    private static readonly Group TorsoM = new("CMUbody_m",
        new(HumanoidVisualLayers.Chest, "torso_m"), new(HumanoidVisualLayers.Head, "head_m"));
    private static readonly Group TorsoF = new("CMUbody_f",
        new(HumanoidVisualLayers.Chest, "torso_f"), new(HumanoidVisualLayers.Head, "head_f"));
    private static readonly Group Limbs = new("CMUbody_limbs",
        new(HumanoidVisualLayers.RArm, "r_arm"), new(HumanoidVisualLayers.LArm, "l_arm"),
        new(HumanoidVisualLayers.RLeg, "r_leg"), new(HumanoidVisualLayers.LLeg, "l_leg"));
    private static readonly Group Extremities = new("CMUbody_ends",
        new(HumanoidVisualLayers.LFoot, "l_foot"), new(HumanoidVisualLayers.RFoot, "r_foot"),
        new(HumanoidVisualLayers.LHand, "l_hand"), new(HumanoidVisualLayers.RHand, "r_hand"));
    private static readonly Group Arms = new("CMUlimbs_arms", Limbs.Parts[..3]);
    private static readonly Group Hands = new("CMUlimbs_hands", Extremities.Parts[1..]);

    private readonly record struct Body(SpriteComponent Sprite, bool Opaque, Group? Torso, Group? Arms, Group? Hands);

    private static readonly Enum Damage = RMCDamageVisualLayers.Base;
    private static readonly Enum Ovipositor = XenoVisualLayers.Ovipositor;
    private const string Injured = "CMUinjured_";
    private readonly Dictionary<(RSI.StateId, RSI.StateId), RSI.StateId> _injuredIds = new();
    private readonly Dictionary<EntityUid, Body> _groupedBodies = new();
    // A group has at most four parts. Validation runs on the client thread.
    private readonly int[] _indices = new int[4];
    private readonly HashSet<EntityUid> _pendingBodies = new();
    private readonly record struct WoundPair(int Index, Layer Pose, Layer Wound, RSI.StateId Base,
        RSI.StateId Original, RSI.StateId Combined);
    private readonly Dictionary<EntityUid, WoundPair> _wounds = new();

    public override void Initialize()
    {
        base.Initialize();
        UpdatesAfter.Add(typeof(AppearanceSystem));
        UpdatesAfter.Add(typeof(VisualBodySystem));
        UpdatesAfter.Add(typeof(DamageVisualsSystem));
        UpdatesAfter.Add(typeof(Content.Client._RMC14.Sprite.RMCSpriteFadeSystem));
        UpdatesAfter.Add(typeof(Content.Client.Sprite.SpriteFadeSystem));
        SubscribeLocalEvent<VisualBodyComponent, ComponentInit>(OnBodyInit);
        SubscribeLocalEvent<VisualBodyComponent, ComponentShutdown>(OnBodyShutdown);
    }

    private void OnBodyInit(Entity<VisualBodyComponent> entity, ref ComponentInit args)
        => QueueBody(entity.Owner);

    private void OnBodyShutdown(Entity<VisualBodyComponent> entity, ref ComponentShutdown args)
    {
        RestoreBody(entity.Owner);
        _pendingBodies.Remove(entity.Owner);
    }

    // Body art is static between clothing, organ, damage and appearance edits.
    // Coalesce all edits, including repeated predicted updates, into one validation.
    internal void QueueBody(EntityUid uid) => _pendingBodies.Add(uid);

    public override void FrameUpdate(float frameTime)
    {
        // Fades change the whole sprite directly. Only the transition across full
        // opacity changes whether overlapping opaque pixels can share one draw.
        foreach (var (uid, body) in _groupedBodies)
        {
            if (body.Sprite.Deleted || body.Opaque != (body.Sprite.Color.A == 1f))
                QueueBody(uid);
        }
        if (_pendingBodies.Count == 0)
            return;

        foreach (var uid in _pendingBodies)
        {
            if (HasComp<VisualBodyComponent>(uid) && TryComp<SpriteComponent>(uid, out var sprite))
                RefreshBody((uid, sprite));
            else
                _groupedBodies.Remove(uid);
        }
        _pendingBodies.Clear();
    }

    private static bool Plain(Layer layer, RSI rsi) =>
        layer.ActualRsi == rsi && layer.ActualState is { IsAnimated: false, RsiDirections: RsiDirectionType.Dir4 or RsiDirectionType.Dir1 }
        && layer.Shader == null && layer.ShaderPrototype == null && layer.CopyToShaderParameters == null
        && layer.Scale == Vector2.One && layer.Offset == Vector2.Zero && layer.Rotation == Angle.Zero
        && layer.DirOffset == DirectionOffset.None;

    // Copies can have their own opacity or shaders applied after they leave the actor systems.
    internal void RestoreForCopy(EntityUid uid)
    {
        if (_groupedBodies.ContainsKey(uid))
            RestoreBody(uid);
        RestoreWound(uid);
    }

    internal void RestoreBody(EntityUid uid)
    {
        QueueBody(uid);
        if (!_groupedBodies.Remove(uid, out var body) || body.Sprite.Deleted)
            return;
        RestoreGroup((uid, body.Sprite), body.Torso);
        RestoreGroup((uid, body.Sprite), body.Arms);
        RestoreGroup((uid, body.Sprite), body.Hands);
    }

    private void RestoreGroup(Entity<SpriteComponent?> sprite, Group? group)
    {
        if (group == null || !_sprites.TryGetLayer(sprite, group.Parts[0].Key, out var first, false) ||
            first.State.Name != group.Packed)
            return;

        _sprites.LayerSetRsiState(first, group.Parts[0].State);
        for (var i = 1; i < group.Parts.Length; i++)
        {
            if (_sprites.TryGetLayer(sprite, group.Parts[i].Key, out var layer, false))
                _sprites.LayerSetVisible(layer, true);
        }
    }

    private void RefreshBody(Entity<SpriteComponent> body)
    {
        _groupedBodies.TryGetValue(body.Owner, out var previous);
        if (body.Comp.GranularLayersRendering || HasComp<CMUSurrenderComponent>(body))
        {
            if (_groupedBodies.Remove(body.Owner))
            {
                RestoreGroup(body.AsNullable(), previous.Torso);
                RestoreGroup(body.AsNullable(), previous.Arms);
                RestoreGroup(body.AsNullable(), previous.Hands);
            }
            return;
        }

        var opaque = body.Comp.Color.A == 1f;
        var torso = SelectGroup(body, previous.Torso, opaque, TorsoM, TorsoF, null);
        var arms = SelectGroup(body, previous.Arms, opaque, Limbs, null, Arms);
        var hands = SelectGroup(body, previous.Hands, opaque, Extremities, null, Hands);
        if (!opaque || torso != null || arms != null || hands != null)
            _groupedBodies[body.Owner] = new Body(body.Comp, opaque, torso, arms, hands);
        else
            _groupedBodies.Remove(body.Owner);
    }

    private Group? SelectGroup(Entity<SpriteComponent> body, Group? current, bool opaque, Group full,
        Group? variant, Group? disjoint)
    {
        // Validate an existing group in place. Only touch the sprite when its
        // composition changes. Reconsider a partial group when an injury heals.
        if (current != null)
        {
            if ((opaque ? current != disjoint : current == disjoint) &&
                TryGroup(body, current, true, current != disjoint))
                return current;
            RestoreGroup(body.AsNullable(), current);
        }

        if (opaque && TryGroup(body, full, false, true))
            return full;
        if (opaque && variant != null && TryGroup(body, variant, false, true))
            return variant;
        return disjoint != null && TryGroup(body, disjoint, false, false) ? disjoint : null;
    }

    private bool TryGroup(Entity<SpriteComponent> body, Group group, bool grouped, bool requireOpaque)
    {
        var sprite = body.AsNullable();
        var layers = body.Comp.LayerData;
        var parts = group.Parts;
        if (!_sprites.LayerMapTryGet(sprite, parts[0].Key, out var start, false))
            return false;
        var first = layers[start];
        if (!first.Visible || first.State.Name != (grouped ? group.Packed : parts[0].State) ||
            requireOpaque && first.Color.A != 1f || first.ActualRsi is not { } rsi ||
            !Plain(first, rsi) || !rsi.TryGetState(group.Packed, out _))
            return false;

        _indices[0] = start;
        for (var i = 1; i < parts.Length; i++)
        {
            if (!_sprites.LayerMapTryGet(sprite, parts[i].Key, out var index, false) ||
                index <= _indices[i - 1] || !NoDrawBetween(layers, _indices[i - 1], index))
                return false;
            var layer = layers[index];
            if (layer.State.Name != parts[i].State || layer.Visible == grouped ||
                layer.Color != first.Color || !Plain(layer, rsi))
                return false;
            _indices[i] = index;
        }

        if (!grouped)
        {
            _sprites.LayerSetRsiState(first, group.Packed);
            for (var i = 1; i < parts.Length; i++)
                _sprites.LayerSetVisible(layers[_indices[i]], false);
        }
        return true;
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
        pose.Color == wound.Color && wound.Color.A == 1f && pose.ActualState?.RsiDirections == wound.ActualState?.RsiDirections &&
        wound.ActualRsi is { } rsi && Plain(pose, rsi) && Plain(wound, rsi);

    // Recheck the cheap draw properties, including fades, every frame. A layer
    // insertion invalidates the cached pair even when the texture names still match.
    internal bool KeepWound(Entity<SpriteComponent> entity)
    {
        if (!_wounds.TryGetValue(entity.Owner, out var pair))
            return false;
        var layers = entity.Comp.LayerData;
        if (pair.Index < layers.Count && layers[pair.Index] == pair.Wound && layers[pair.Index - 1] == pair.Pose &&
            !pair.Pose.Visible && pair.Pose.State == pair.Base && pair.Wound.State == pair.Combined &&
            Compatible(entity.Comp, pair.Pose, pair.Wound))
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
        if (!_injuredIds.TryGetValue((pose.State, key), out var combined))
            _injuredIds[(pose.State, key)] = combined = Injured + pose.State.Name + "_" + key.Name;

        var sprite = entity.AsNullable();
        if (!wound.ActualRsi!.TryGetState(combined, out _) ||
            !_sprites.LayerMapTryGet(sprite, XenoVisualizerSystem.BaseKey, out var poseIndex, false) ||
            poseIndex + 1 != index || _sprites.LayerMapTryGet(sprite, Ovipositor, out _, false))
            return;

        _wounds[entity.Owner] = new WoundPair(index, pose, wound, pose.State, key, combined);
        _sprites.LayerSetRsiState(wound, combined);
        _sprites.LayerSetVisible(pose, false);
    }
}
