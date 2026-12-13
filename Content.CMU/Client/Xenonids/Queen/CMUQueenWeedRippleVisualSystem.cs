using Content.Shared._RMC14.Xenonids.Weeds;
using Content.Shared.CMU14.Xenonids.Queen;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Map.Components;
using Robust.Shared.Timing;

namespace Content.Client.CMU14.Xenonids.Queen;

/// <summary>
/// Emulates CMSS13's Weed Ripple shift_weeds() animation by cycling floor weed variants every 0.2s
/// during the 2-second telegraph, and registers the Weed Ripple perimeter/reticle/shockwave overlay.
/// </summary>
public sealed partial class CMUQueenWeedRippleVisualSystem : EntitySystem
{
    private const double ShiftIntervalSeconds = 0.2;

    private static readonly string[] WeedStates =
    [
        "weed0", "weed1", "weed2", "weed3",
        "weed4", "weed5", "weed6", "weed7",
        "weed8", "weed9", "weed10", "weed11",
        "weed12", "weed13", "weed14", "weed15",
    ];

    private static readonly string[] HiveWeedStates =
    [
        "hive_weed0", "hive_weed1", "hive_weed2", "hive_weed3",
        "hive_weed4", "hive_weed5", "hive_weed6", "hive_weed7",
        "hive_weed8", "hive_weed9", "hive_weed10", "hive_weed11",
        "hive_weed12", "hive_weed13", "hive_weed14", "hive_weed15",
    ];

    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private IOverlayManager _overlays = default!;
    [Dependency] private SpriteSystem _sprite = default!;
    [Dependency] private IGameTiming _timing = default!;

    private readonly Dictionary<EntityUid, OriginalWeedState> _originalStates = new();
    private readonly HashSet<EntityUid> _animatedThisFrame = new();
    private readonly List<EntityUid> _toForget = new();

    public override void Initialize()
    {
        base.Initialize();
        _overlays.AddOverlay(new CMUQueenWeedRippleOverlay());
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _overlays.RemoveOverlay<CMUQueenWeedRippleOverlay>();
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        _animatedThisFrame.Clear();
        var curTime = _timing.CurTime;
        var ripples = EntityQueryEnumerator<CMUQueenWeedRippleTelegraphComponent, TransformComponent>();
        while (ripples.MoveNext(out _, out var ripple, out var xform))
        {
            if (curTime >= ripple.ResolvesAt || ripple.AffectedTiles.Count == 0)
                continue;

            if (xform.GridUid is not { } gridUid || !TryComp<MapGridComponent>(gridUid, out var grid))
                continue;

            var elapsed = Math.Max(0.0, (curTime - ripple.StartedAt).TotalSeconds);
            var step = (int) Math.Floor(elapsed / ShiftIntervalSeconds);

            foreach (var tile in ripple.AffectedTiles)
            {
                foreach (var weed in _map.GetAnchoredEntities(gridUid, grid, tile))
                {
                    if (!HasComp<XenoWeedsComponent>(weed) ||
                        !TryComp<SpriteComponent>(weed, out var sprite))
                    {
                        continue;
                    }

                    if (!_sprite.TryGetLayer((weed, sprite), 0, out _, false) ||
                        _sprite.LayerGetRsiState((weed, sprite), 0).Name is not { } currentStateName)
                    {
                        continue;
                    }

                    if (!_originalStates.TryGetValue(weed, out var original))
                    {
                        if (!TryGetWeedVariantSet(currentStateName, out var isHive))
                            continue;

                        original = new OriginalWeedState(currentStateName, isHive, -1, -1);
                        _originalStates.Add(weed, original);
                    }

                    _animatedThisFrame.Add(weed);

                    if (original.LastStep == step)
                        continue;

                    var hash = unchecked((weed.Id * 73856093) ^ (step * 19349663));
                    var variant = (hash & 0x7FFFFFFF) % 16;
                    if (variant == original.LastVariant)
                        variant = (variant + 1) % 16;

                    var nextState = original.IsHive ? HiveWeedStates[variant] : WeedStates[variant];
                    _sprite.LayerSetRsiState((weed, sprite), 0, nextState);
                    _originalStates[weed] = original with { LastStep = step, LastVariant = variant };
                }
            }
        }

        _toForget.Clear();
        foreach (var (weed, original) in _originalStates)
        {
            if (_animatedThisFrame.Contains(weed))
                continue;

            if (TryComp<SpriteComponent>(weed, out var sprite) &&
                _sprite.TryGetLayer((weed, sprite), 0, out _, false))
            {
                _sprite.LayerSetRsiState((weed, sprite), 0, original.OriginalState);
            }

            _toForget.Add(weed);
        }

        foreach (var weed in _toForget)
            _originalStates.Remove(weed);
    }

    private static bool TryGetWeedVariantSet(string stateName, out bool isHive)
    {
        if (stateName.StartsWith("hive_weed", StringComparison.Ordinal) &&
            int.TryParse(stateName.AsSpan("hive_weed".Length), out _))
        {
            isHive = true;
            return true;
        }

        if (stateName.StartsWith("weed", StringComparison.Ordinal) &&
            int.TryParse(stateName.AsSpan("weed".Length), out _))
        {
            isHive = false;
            return true;
        }

        isHive = false;
        return false;
    }

    private readonly record struct OriginalWeedState(string OriginalState, bool IsHive, int LastStep, int LastVariant);
}
