using Content.Shared._RMC14.Water;
using Content.Shared.CMU14.Traits.Phobias;
using Content.Shared.Maps;
using Content.Shared.Tag;
using Content.Shared.Vehicle;
using Content.Shared.Vehicle.Components;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Shared.CMU14.Vehicle.Aev;

public sealed partial class CMUAevSystem
{
    private static readonly ProtoId<TagPrototype> BridgeCatwalkTag = "Catwalk";

    [Dependency] private TagSystem _tag = default!;
    [Dependency] private TurfSystem _turf = default!;

    private const string BridgeDecking = "Plating";

    /// <summary>The tiles the bridge will cover, and whether each is open space that needs decking.</summary>
    private readonly List<(Vector2i Tile, bool Open)> _bridgeTiles = new();
    private readonly Dictionary<int, List<(int Order, TileRef Tile)>> _bridgeLanes = new();

    private void InitializeBridge()
    {
        SubscribeLocalEvent<CMUAevBridgeComponent, VehicleOperatorSetEvent>(OnBridgeOperatorSet);
        SubscribeLocalEvent<CMUAevBridgeComponent, ComponentShutdown>(OnBridgeShutdown);
        SubscribeLocalEvent<VehicleOperatorComponent, CMUAevBridgeActionEvent>(OnBridgeAction);
        SubscribeLocalEvent<CMUAevBridgeSectionComponent, ComponentShutdown>(OnSectionShutdown);
    }

    /// <summary>A span that brought its own decking over open space takes it away again, recovered or destroyed.</summary>
    private void OnSectionShutdown(Entity<CMUAevBridgeSectionComponent> ent, ref ComponentShutdown args)
    {
        if (_net.IsClient || !ent.Comp.PlacedTile)
            return;

        var xform = Transform(ent);
        if (xform.GridUid is not { } grid ||
            TerminatingOrDeleted(grid) ||
            !TryComp(grid, out MapGridComponent? gridComp))
        {
            return;
        }

        var tile = _map.TileIndicesFor(grid, gridComp, xform.Coordinates);
        _map.SetTile(grid, gridComp, tile, Tile.Empty);
    }

    private void OnBridgeOperatorSet(Entity<CMUAevBridgeComponent> ent, ref VehicleOperatorSetEvent args)
    {
        if (_net.IsClient)
            return;

        CancelBridgeWork(ent, args.OldOperator);
        SwapDriverAction(ref ent.Comp.DriverAction, ent.Comp.Action, args.NewOperator);
        if (ent.Comp.DriverAction is { } action)
            _actions.SetToggled(action, !ent.Comp.Carried);
    }

    private void OnBridgeShutdown(Entity<CMUAevBridgeComponent> ent, ref ComponentShutdown args)
    {
        if (_net.IsClient)
            return;

        SwapDriverAction(ref ent.Comp.DriverAction, ent.Comp.Action, null);
    }

    private void OnBridgeAction(Entity<VehicleOperatorComponent> ent, ref CMUAevBridgeActionEvent args)
    {
        if (args.Handled ||
            !TryGetDrivenVehicle(ent, args.Performer, out var vehicle, out CMUAevBridgeComponent? bridge) ||
            !TryComp(vehicle, out GridVehicleMoverComponent? mover))
        {
            return;
        }

        args.Handled = true;
        if (_net.IsClient)
            return;

        var driver = args.Performer;
        if (bridge.FinishAt != null)
        {
            Popup(driver, "cmu-aev-bridge-busy");
            return;
        }

        if (MathF.Abs(mover.CurrentSpeed) > StoppedSpeed)
        {
            Popup(driver, "cmu-aev-bridge-moving");
            return;
        }

        if (bridge.Carried)
        {
            if (!TryGetBridgeTiles((vehicle, bridge), mover, out _, out var unsupported))
            {
                Popup(driver, unsupported ? "cmu-aev-bridge-no-far-side" : "cmu-aev-bridge-no-water");
                return;
            }

            Popup(driver, "cmu-aev-bridge-laying");
        }
        else
        {
            PruneSections(bridge);
            if (bridge.Sections.Count == 0)
            {
                // Every span was destroyed, so there is nothing left to pick up.
                bridge.Carried = false;
                Popup(driver, "cmu-aev-bridge-lost");
                return;
            }

            if (!IsBridgeInReach((vehicle, bridge)))
            {
                Popup(driver, "cmu-aev-bridge-too-far");
                return;
            }

            Popup(driver, "cmu-aev-bridge-recovering");
        }

        bridge.FinishAt = _timing.CurTime + bridge.WorkTime;
        bridge.StartTile = mover.CurrentTile;
        Dirty(vehicle, bridge);
        _audio.PlayPvs(bridge.WorkSound, vehicle);
    }

    private void UpdateBridge(TimeSpan now)
    {
        var query = EntityQueryEnumerator<CMUAevBridgeComponent, GridVehicleMoverComponent, VehicleComponent>();
        while (query.MoveNext(out var uid, out var bridge, out var mover, out var vehicle))
        {
            if (bridge.FinishAt is not { } finishAt)
                continue;

            var ent = (uid, bridge);
            if (mover.CurrentTile != bridge.StartTile || MathF.Abs(mover.CurrentSpeed) > StoppedSpeed)
            {
                CancelBridgeWork(ent, vehicle.Operator);
                continue;
            }

            if (now < finishAt)
                continue;

            bridge.FinishAt = null;
            if (bridge.Carried)
                LayBridge(ent, mover, vehicle.Operator);
            else
                RecoverBridge(ent, vehicle.Operator);

            Dirty(uid, bridge);
            if (bridge.DriverAction is { } action)
                _actions.SetToggled(action, !bridge.Carried);
        }
    }

    private void LayBridge(Entity<CMUAevBridgeComponent> ent, GridVehicleMoverComponent mover, EntityUid? driver)
    {
        if (!TryGetBridgeTiles(ent, mover, out var grid, out var unsupported))
        {
            if (driver != null)
                Popup(driver.Value, unsupported ? "cmu-aev-bridge-no-far-side" : "cmu-aev-bridge-no-water");

            return;
        }

        var decking = new Tile(_tiles[BridgeDecking].TileId);
        ent.Comp.Sections.Clear();
        foreach (var (tile, open) in _bridgeTiles)
        {
            // Over open space the span brings its own decking, so nothing falls through it.
            if (open)
                _map.SetTile(grid, grid, tile, decking);

            var section = SpawnAtPosition(ent.Comp.SectionPrototype, _map.GridTileToLocal(grid, grid, tile));
            EnsureComp<CMUAevBridgeSectionComponent>(section).PlacedTile = open;
            ent.Comp.Sections.Add(section);
        }

        ent.Comp.Carried = false;
        _audio.PlayPvs(ent.Comp.WorkSound, ent);
        if (driver != null)
            Popup(driver.Value, "cmu-aev-bridge-laid");
    }

    private void RecoverBridge(Entity<CMUAevBridgeComponent> ent, EntityUid? driver)
    {
        PruneSections(ent.Comp);
        if (ent.Comp.Sections.Count == 0)
        {
            if (driver != null)
                Popup(driver.Value, "cmu-aev-bridge-lost");

            return;
        }

        foreach (var section in ent.Comp.Sections)
        {
            QueueDel(section);
        }

        ent.Comp.Sections.Clear();
        ent.Comp.Carried = true;
        _audio.PlayPvs(ent.Comp.WorkSound, ent);
        if (driver != null)
            Popup(driver.Value, "cmu-aev-bridge-recovered");
    }

    private void CancelBridgeWork(Entity<CMUAevBridgeComponent> ent, EntityUid? driver)
    {
        if (ent.Comp.FinishAt == null)
            return;

        ent.Comp.FinishAt = null;
        Dirty(ent);
        if (driver != null)
            Popup(driver.Value, "cmu-aev-bridge-cancelled");
    }

    private void PruneSections(CMUAevBridgeComponent bridge)
    {
        bridge.Sections.RemoveAll(section => TerminatingOrDeleted(section));
    }

    private bool IsBridgeInReach(Entity<CMUAevBridgeComponent> ent)
    {
        var xform = Transform(ent);
        var reach = _lookup.GetWorldAABB(ent, xform).Enlarged(ent.Comp.RecoverReach);
        foreach (var section in ent.Comp.Sections)
        {
            var sectionXform = Transform(section);
            if (sectionXform.MapID == xform.MapID && reach.Contains(_transform.GetWorldPosition(sectionXform)))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Fills <see cref="_bridgeTiles"/> with what the bridge would cover ahead of the hull, lane by lane across the
    /// hull's width: uncovered water, and open space too, but only where ground on the far side holds the end of
    /// the span up within the bridge's length. <paramref name="unsupported"/> is set when there was open space with
    /// nothing to rest on beyond it.
    /// </summary>
    private bool TryGetBridgeTiles(
        Entity<CMUAevBridgeComponent> vehicle,
        GridVehicleMoverComponent mover,
        out Entity<MapGridComponent> grid,
        out bool unsupported)
    {
        _bridgeTiles.Clear();
        grid = default;
        unsupported = false;

        var facing = mover.CurrentDirection;
        if (facing == Vector2i.Zero ||
            Transform(vehicle).GridUid is not { } gridUid ||
            !TryComp(gridUid, out MapGridComponent? gridComp))
        {
            return false;
        }

        grid = (gridUid, gridComp);
        var length = Math.Max(1, vehicle.Comp.MaxLength);

        // One row further than the bridge reaches, to find the far bank.
        foreach (var lane in _bridgeLanes.Values)
        {
            lane.Clear();
        }

        var strip = GetStripAhead(vehicle, facing, length + 0.9f, 0.1f);
        foreach (var tileRef in _map.GetTilesIntersecting(gridUid, gridComp, strip, ignoreEmpty: false))
        {
            var indices = tileRef.GridIndices;
            var laneKey = facing.X != 0 ? indices.Y : indices.X;
            var order = indices.X * facing.X + indices.Y * facing.Y;
            if (!_bridgeLanes.TryGetValue(laneKey, out var lane))
            {
                lane = new List<(int Order, TileRef Tile)>();
                _bridgeLanes[laneKey] = lane;
            }

            lane.Add((order, tileRef));
        }

        var span = new List<(Vector2i Tile, bool Open)>();
        foreach (var lane in _bridgeLanes.Values)
        {
            if (lane.Count == 0)
                continue;

            lane.Sort((a, b) => a.Order.CompareTo(b.Order));
            span.Clear();
            var hasOpen = false;
            var farBank = false;

            for (var i = 0; i < lane.Count; i++)
            {
                var tileRef = lane[i].Tile;
                var open = IsOpenSpace(grid, tileRef);
                var water = !open && IsUncoveredWater(grid, tileRef);
                if (!open && !water)
                {
                    // Ground, or a span already laid: something to rest the end of the bridge on.
                    farBank = true;
                    break;
                }

                // Past the bridge's reach there is no more span to lay, only the bank to look for.
                if (span.Count >= length)
                    break;

                hasOpen |= open;
                span.Add((tileRef.GridIndices, open));
            }

            if (hasOpen && !farBank)
            {
                unsupported = true;
                continue;
            }

            _bridgeTiles.AddRange(span);
        }

        return _bridgeTiles.Count > 0;
    }

    /// <summary>A hole in the ground with nothing in it, such as an opening onto the level below.</summary>
    private bool IsOpenSpace(Entity<MapGridComponent> grid, TileRef tileRef)
    {
        if (!_turf.IsSpace(tileRef))
            return false;

        var anchored = _map.GetAnchoredEntitiesEnumerator(grid, grid, tileRef.GridIndices);
        return !anchored.MoveNext(out _);
    }

    private bool IsUncoveredWater(Entity<MapGridComponent> grid, TileRef tileRef)
    {
        var water = ((ContentTileDefinition) _tiles[tileRef.Tile.TypeId]).RMCWaterDepth > 0;
        var anchored = _map.GetAnchoredEntitiesEnumerator(grid, grid, tileRef.GridIndices);
        while (anchored.MoveNext(out var uid))
        {
            // Already bridged, or under a catwalk.
            if (_tag.HasTag(uid.Value, BridgeCatwalkTag))
                return false;

            // Water entities, the edges and shallows along a shore included, and the deep water drawn over a river.
            if (HasComp<RMCWaterComponent>(uid) || HasComp<CMUTraitDeepWaterComponent>(uid))
                water = true;
        }

        return water;
    }
}
