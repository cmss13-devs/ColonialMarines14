using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Content.Shared._RMC14.Construction;
using Content.Shared._RMC14.Vehicle;
using Content.Shared.Actions;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Maps;
using Content.Shared.Popups;
using Content.Shared.Vehicle;
using Content.Shared.Vehicle.Components;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Shared.CMU14.Vehicle.Aev;

/// <summary>
/// Armored engineering vehicle helpers: whether its plow works, what lies just ahead of the hull,
/// and the driver's action to push up a dirt berm across its front.
/// </summary>
public sealed partial class CMUAevSystem : EntitySystem
{
    // Keeps tiles and mines diagonally beside the hull from counting as ahead of it.
    private const float SideInset = 0.15f;

    // Stationary means the mover has all but stopped.
    private const float StoppedSpeed = 0.01f;

    [Dependency] private SharedActionsSystem _actions = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private HardpointSystem _hardpoints = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private INetManager _net = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private RMCConstructionSystem _rmcConstruction = default!;
    [Dependency] private ITileDefinitionManager _tiles = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private readonly List<Vector2i> _bermTiles = new();

    public override void Initialize()
    {
        SubscribeLocalEvent<CMUAevBermComponent, VehicleOperatorSetEvent>(OnBermOperatorSet);
        SubscribeLocalEvent<CMUAevBermComponent, ComponentShutdown>(OnBermShutdown);
        SubscribeLocalEvent<VehicleOperatorComponent, CMUAevBuildBermActionEvent>(OnBuildBermAction);

        InitializeBlade();
        InitializeService();
        InitializeSmoke();
        InitializeBridge();
        InitializeHose();
        InitializeLines();
        InitializeTow();
    }

    /// <summary>
    /// Swaps the driver's copy of an AEV action when the driver changes. Server-side, like the rest of the actions.
    /// </summary>
    private void SwapDriverAction(ref EntityUid? slot, EntProtoId action, EntityUid? newDriver)
    {
        _actions.RemoveAction(slot);
        slot = null;

        if (newDriver is { } driver)
            _actions.AddAction(driver, ref slot, action);
    }

    /// <summary>Gets the vehicle a driver's action is for, if they really are driving it.</summary>
    private bool TryGetDrivenVehicle<T>(
        Entity<VehicleOperatorComponent> driver,
        EntityUid performer,
        out EntityUid vehicle,
        [NotNullWhen(true)] out T? component) where T : IComponent
    {
        component = default;
        vehicle = default;
        if (driver.Comp.Vehicle is not { } driven ||
            !TryComp(driven, out component) ||
            !TryComp(driven, out VehicleComponent? vehicleComp) ||
            vehicleComp.Operator != performer)
        {
            return false;
        }

        vehicle = driven;
        return true;
    }

    /// <summary>
    /// Finds an installed plow hardpoint that still works. Unless <paramref name="requireLowered"/> is false,
    /// a raised blade counts as no plow.
    /// </summary>
    public bool TryGetWorkingPlow(EntityUid vehicle, out EntityUid plowUid, bool requireLowered = true)
    {
        plowUid = default;
        if (requireLowered && TryComp(vehicle, out CMUAevBladeComponent? blade) && !blade.Lowered)
            return false;

        if (!TryComp(vehicle, out ItemSlotsComponent? slots))
            return false;

        foreach (var slot in slots.Slots.Values)
        {
            if (slot.Item is not { } item ||
                !HasComp<VehiclePlowComponent>(item) ||
                !_hardpoints.IsHardpointFunctional(item))
            {
                continue;
            }

            plowUid = item;
            return true;
        }

        return false;
    }

    /// <summary>
    /// The world-space strip of ground from the front of the hull out to <paramref name="reach"/> tiles ahead,
    /// as wide as the hull. <paramref name="gridDirection"/> is the mover's facing in grid space.
    /// </summary>
    public Box2 GetStripAhead(EntityUid vehicle, Vector2i gridDirection, float reach, float startOffset = 0f)
    {
        var xform = Transform(vehicle);
        var hull = _lookup.GetWorldAABB(vehicle, xform);

        // Turn the grid-space facing into world space and snap it to an axis.
        var gridRotation = xform.GridUid is { } grid ? _transform.GetWorldRotation(grid) : Angle.Zero;
        var world = gridRotation.RotateVec(new Vector2(gridDirection.X, gridDirection.Y));

        if (MathF.Abs(world.X) >= MathF.Abs(world.Y))
        {
            var bottom = hull.Bottom + SideInset;
            var top = hull.Top - SideInset;
            return world.X > 0
                ? new Box2(hull.Right + startOffset, bottom, hull.Right + reach, top)
                : new Box2(hull.Left - reach, bottom, hull.Left - startOffset, top);
        }

        var left = hull.Left + SideInset;
        var right = hull.Right - SideInset;
        return world.Y > 0
            ? new Box2(left, hull.Top + startOffset, right, hull.Top + reach)
            : new Box2(left, hull.Bottom - reach, right, hull.Bottom - startOffset);
    }

    private void OnBermOperatorSet(Entity<CMUAevBermComponent> ent, ref VehicleOperatorSetEvent args)
    {
        if (_net.IsClient)
            return;

        // A new driver, or none, drops a berm that was half built.
        CancelBerm(ent, args.OldOperator);
        SwapDriverAction(ref ent.Comp.DriverAction, ent.Comp.Action, args.NewOperator);
    }

    private void OnBermShutdown(Entity<CMUAevBermComponent> ent, ref ComponentShutdown args)
    {
        if (_net.IsClient)
            return;

        _actions.RemoveAction(ent.Comp.DriverAction);
        ent.Comp.DriverAction = null;
    }

    private void OnBuildBermAction(Entity<VehicleOperatorComponent> ent, ref CMUAevBuildBermActionEvent args)
    {
        if (args.Handled ||
            ent.Comp.Vehicle is not { } vehicle ||
            !TryComp(vehicle, out CMUAevBermComponent? berm) ||
            !TryComp(vehicle, out VehicleComponent? vehicleComp) ||
            vehicleComp.Operator != args.Performer ||
            !TryComp(vehicle, out GridVehicleMoverComponent? mover))
        {
            return;
        }

        args.Handled = true;
        if (_net.IsClient)
            return;

        var driver = args.Performer;
        if (berm.FinishAt != null)
        {
            Popup(driver, "cmu-aev-berm-busy");
            return;
        }

        if (MathF.Abs(mover.CurrentSpeed) > StoppedSpeed)
        {
            Popup(driver, "cmu-aev-berm-moving");
            return;
        }

        if (!TryGetWorkingPlow(vehicle, out _, requireLowered: false))
        {
            Popup(driver, "cmu-aev-berm-no-plow");
            return;
        }

        if (!TryGetBermTiles((vehicle, berm), mover, out _, out _))
        {
            Popup(driver, "cmu-aev-berm-no-ground");
            return;
        }

        // The berm needs the blade down; drop it if the driver hasn't.
        if (TryComp(vehicle, out CMUAevBladeComponent? blade))
            SetBladeLowered((vehicle, blade), true, driver);

        berm.FinishAt = _timing.CurTime + berm.BuildTime;
        berm.StartTile = mover.CurrentTile;
        Dirty(vehicle, berm);

        _audio.PlayPvs(berm.BuildSound, vehicle);
        Popup(driver, "cmu-aev-berm-start");
    }

    public override void Update(float frameTime)
    {
        if (_net.IsClient)
            return;

        var now = _timing.CurTime;
        UpdateService(now);
        UpdateBridge(now);
        UpdateHose(now);
        UpdateTow(now);

        var query = EntityQueryEnumerator<CMUAevBermComponent, GridVehicleMoverComponent, VehicleComponent>();
        while (query.MoveNext(out var uid, out var berm, out var mover, out var vehicle))
        {
            if (berm.FinishAt is not { } finishAt)
                continue;

            // Driving off, or the plow breaking, spoils the berm.
            if (mover.CurrentTile != berm.StartTile ||
                MathF.Abs(mover.CurrentSpeed) > StoppedSpeed ||
                !TryGetWorkingPlow(uid, out _))
            {
                CancelBerm((uid, berm), vehicle.Operator);
                continue;
            }

            if (now < finishAt)
                continue;

            berm.FinishAt = null;
            Dirty(uid, berm);
            BuildBerm((uid, berm), mover, vehicle.Operator);
        }
    }

    private void BuildBerm(Entity<CMUAevBermComponent> ent, GridVehicleMoverComponent mover, EntityUid? driver)
    {
        if (!TryGetBermTiles(ent, mover, out var grid, out var direction))
        {
            if (driver != null)
                Popup(driver.Value, "cmu-aev-berm-no-ground");

            return;
        }

        foreach (var tile in _bermTiles)
        {
            var coordinates = _map.GridTileToLocal(grid, grid, tile);
            var mound = SpawnAtPosition(ent.Comp.MoundPrototype, coordinates);
            _transform.SetLocalRotation(mound, direction.ToAngle());
        }

        _audio.PlayPvs(ent.Comp.BuildSound, ent);
        if (driver != null)
            Popup(driver.Value, "cmu-aev-berm-done");
    }

    private void CancelBerm(Entity<CMUAevBermComponent> ent, EntityUid? driver)
    {
        if (ent.Comp.FinishAt == null)
            return;

        ent.Comp.FinishAt = null;
        Dirty(ent);

        if (driver != null)
            Popup(driver.Value, "cmu-aev-berm-cancelled");
    }

    /// <summary>
    /// Fills <see cref="_bermTiles"/> with the diggable, buildable tiles in the row just ahead of the hull.
    /// </summary>
    private bool TryGetBermTiles(
        Entity<CMUAevBermComponent> vehicle,
        GridVehicleMoverComponent mover,
        out Entity<MapGridComponent> grid,
        out Direction direction)
    {
        _bermTiles.Clear();
        grid = default;
        direction = mover.CurrentDirection.GetCardinalDir();

        if (mover.CurrentDirection == Vector2i.Zero ||
            Transform(vehicle).GridUid is not { } gridUid ||
            !TryComp(gridUid, out MapGridComponent? gridComp))
        {
            return false;
        }

        grid = (gridUid, gridComp);

        // Only the first row ahead: start a little past the hull and stop short of the second row.
        var strip = GetStripAhead(vehicle, mover.CurrentDirection, 0.9f, 0.1f);
        foreach (var tileRef in _map.GetTilesIntersecting(gridUid, gridComp, strip))
        {
            if (!((ContentTileDefinition) _tiles[tileRef.Tile.TypeId]).CanDig)
                continue;

            // Same placement check the entrenching tool runs for a hand-dug mound, at the tile's own centre.
            var buildAt = _map.GridTileToLocal(gridUid, gridComp, tileRef.GridIndices);
            if (!_rmcConstruction.CanBuildAt(buildAt, vehicle.Comp.MoundPrototype, out _, direction: direction))
                continue;

            _bermTiles.Add(tileRef.GridIndices);
        }

        return _bermTiles.Count > 0;
    }

    private void Popup(EntityUid driver, string message)
    {
        _popup.PopupCursor(Loc.GetString(message), driver);
    }
}
