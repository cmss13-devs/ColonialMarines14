using System.Numerics;
using Content.Shared._RMC14.Xenonids.Alchemist;
using Content.Shared.Interaction;
using Content.Shared.Item;
using Content.Shared.Mobs.Components;
using Content.Shared.Storage.Components;
using Robust.Client.Audio;
using Robust.Client.GameObjects;
using Robust.Client.Player;
using Robust.Shared.Audio;
using Robust.Shared.Map;
using Robust.Shared.Random;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Client.CMU14.Xenomorphs.Alchemist;

/// <summary>Purely local images. No mob, collision, combat or replicated audio is created.</summary>
public sealed partial class CMUAlchemistHallucinationSystem : EntitySystem
{
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private TransformSystem _transform = default!;
    [Dependency] private SpriteSystem _sprites = default!;
    [Dependency] private AudioSystem _audio = default!;

    private static readonly SpriteSpecifier.Rsi Drone = new(new ResPath("CMU14/Mobs/Xenos/Drone/drone.rsi"), "alive");
    private static readonly SpriteSpecifier.Rsi Runner = new(new ResPath("CMU14/Mobs/Xenos/Runner/runner.rsi"), "runner_walk_0");
    private static readonly SpriteSpecifier.Rsi Lurker = new(new ResPath("CMU14/Mobs/Xenos/Lurker/lurker.rsi"), "alive");
    private static readonly SoundPathSpecifier Leap = new("/Audio/_RMC14/Xeno/alien_pounce.ogg");

    private readonly HashSet<EntityUid> _nearby = new();
    private EntityUid? _viewer;
    private MapId _map;
    private TimeSpan _nextDisguise;
    private TimeSpan _nextPounce;
    private Disguise? _disguise;
    private Pounce? _pounce;

    private sealed record Disguise(Entity<SpriteComponent> Object, EntityCoordinates Position, EntityUid Image, TimeSpan Until);
    private sealed record Pounce(Entity<SpriteComponent> Image, Vector2 From, Vector2 To, TimeSpan Start);

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);
        var now = _timing.CurTime;
        if (_player.LocalEntity is not { } viewer ||
            !TryComp(viewer, out CMUAlchemistEffectsComponent? effects) ||
            !TryComp(viewer, out TransformComponent? xform) ||
            xform.MapID == MapId.Nullspace)
        {
            Clear();
            return;
        }

        var intense = now >= effects.XenosterineOnset && now < effects.XenosterineUntil;
        if (!intense && (now < effects.NoctineOnset || now >= effects.NoctineUntil))
        {
            Clear();
            return;
        }

        if (_viewer != viewer || _map != xform.MapID)
        {
            Clear();
            _viewer = viewer;
            _map = xform.MapID;
            _nextDisguise = now;
            _nextPounce = now + TimeSpan.FromSeconds(_random.NextFloat(0.5f, 1.25f));
        }

        if (_disguise is { } mask && (now >= mask.Until || mask.Object.Comp.Deleted ||
            !Exists(mask.Image) || Transform(mask.Object.Owner).Coordinates != mask.Position))
            ClearDisguise();

        if (_disguise == null && now >= _nextDisguise)
        {
            TryDisguise(viewer, now);
            _nextDisguise = now + TimeSpan.FromSeconds(_disguise == null ? 1 : intense ? 3 : 4.5);
        }

        if (now >= _nextPounce)
        {
            StartPounce(viewer, now);
            _nextPounce = now + TimeSpan.FromSeconds(intense ? _random.NextFloat(2, 3.5f) : _random.NextFloat(3.5f, 5.5f));
        }

        if (_pounce is { } leap)
            AnimatePounce(leap, now);
    }

    private void TryDisguise(EntityUid viewer, TimeSpan now)
    {
        // Reservoir sampling keeps every eligible floor item or crate equally likely.
        _nearby.Clear();
        _lookup.GetEntitiesInRange(viewer, 5f, _nearby, LookupFlags.Uncontained);
        Entity<SpriteComponent>? chosen = null;
        var count = 0;
        foreach (var uid in _nearby)
        {
            if ((!HasComp<ItemComponent>(uid) && !HasComp<EntityStorageComponent>(uid)) ||
                HasComp<MobStateComponent>(uid) ||
                !TryComp(uid, out SpriteComponent? sprite) || !sprite.Visible ||
                !TryComp(uid, out TransformComponent? xform) ||
                (xform.ParentUid != xform.GridUid && xform.ParentUid != xform.MapUid) ||
                !_interaction.InRangeUnobstructed(viewer, uid, 5f))
                continue;

            if (_random.Next(++count) == 0)
                chosen = (uid, sprite);
        }

        _nearby.Clear();
        if (chosen is not { } item)
            return;

        var position = Transform(item.Owner).Coordinates;
        var facing = _transform.GetWorldPosition(viewer) - _transform.GetWorldPosition(item.Owner);
        var image = SpawnImage(position, _random.Prob(0.5f) ? Drone : Lurker, facing);
        _disguise = new Disguise(item, position, image.Owner, now + TimeSpan.FromSeconds(2.5));
        _sprites.SetVisible(item.AsNullable(), false);
    }

    private void StartPounce(EntityUid viewer, TimeSpan now)
    {
        // Aim at the tile occupied at takeoff, so a moving player can dodge the apparent leap.
        var target = _transform.GetMapCoordinates(viewer);
        var offset = _random.NextAngle().ToVec() * _random.NextFloat(4f, 6f);
        var origin = new MapCoordinates(target.Position + offset, _map);
        var coords = _transform.ToCoordinates(Transform(viewer).ParentUid, origin);
        var image = SpawnImage(coords, _random.Prob(0.5f) ? Runner : Lurker, -offset);
        _pounce = new Pounce(image, origin.Position, target.Position, now);
        _audio.PlayStatic(Leap, viewer, coords);
    }

    private Entity<SpriteComponent> SpawnImage(EntityCoordinates position, SpriteSpecifier.Rsi state, Vector2 facing)
    {
        var uid = SpawnAttachedTo("clientsideclone", position);
        var sprite = Comp<SpriteComponent>(uid);
        sprite.NoRotation = true;
        _sprites.AddLayer((uid, sprite), state);
        _sprites.SetDrawDepth((uid, sprite), (int) Shared.DrawDepth.DrawDepth.OverMobs);
        _transform.SetWorldRotationNoLerp(uid, facing.ToWorldAngle());
        return (uid, sprite);
    }

    private void AnimatePounce(Pounce leap, TimeSpan now)
    {
        var elapsed = (float) (now - leap.Start).TotalSeconds;
        const float flight = 0.45f;
        const float fade = 0.2f;
        if (elapsed >= flight + fade || leap.Image.Comp.Deleted)
        {
            QueueDel(leap.Image.Owner);
            _pounce = null;
            return;
        }

        var t = Math.Clamp(elapsed / flight, 0f, 1f);
        _transform.SetMapCoordinates(leap.Image.Owner, new MapCoordinates(Vector2.Lerp(leap.From, leap.To, t), _map));
        _sprites.SetOffset(leap.Image.AsNullable(), new Vector2(0, 2f * t * (1 - t)));
        if (elapsed > flight)
            _sprites.SetColor(leap.Image.AsNullable(), Color.White.WithAlpha(1f - (elapsed - flight) / fade));
    }

    private void ClearDisguise()
    {
        if (_disguise is not { } mask)
            return;

        if (!mask.Object.Comp.Deleted)
            _sprites.SetVisible(mask.Object.AsNullable(), true);
        QueueDel(mask.Image);
        _disguise = null;
    }

    private void Clear()
    {
        if (_viewer == null)
            return;

        ClearDisguise();
        if (_pounce is { } leap)
            QueueDel(leap.Image.Owner);
        _pounce = null;
        _viewer = null;
    }

    public override void Shutdown()
    {
        Clear();
        base.Shutdown();
    }
}
