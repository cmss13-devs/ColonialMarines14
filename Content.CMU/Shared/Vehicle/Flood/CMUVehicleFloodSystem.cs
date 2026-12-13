using Content.Shared._RMC14.Vehicle;
using Content.Shared._RMC14.Water;
using Content.Shared.CMU14.Vehicle.Aev;
using Content.Shared.CMU14.Vehicle;
using Content.Shared.Examine;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Content.Shared.Tag;
using Content.Shared.Tools;
using Content.Shared.Tools.Systems;
using Content.Shared.Vehicle;
using Content.Shared.Vehicle.Components;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map.Components;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Shared.CMU14.Vehicle.Flood;

/// <summary>
/// Ground vehicles that drive into deep water bog down, drown their engines after a few seconds and flood
/// their interiors if left there. A flooded vehicle has to be towed out to drain, then its engine needs its
/// drain plugs opened with a wrench and its ignition dried with a screwdriver before it will start again.
/// </summary>
public sealed partial class CMUVehicleFloodSystem : EntitySystem
{
    private static readonly ProtoId<ToolQualityPrototype> WrenchQuality = "Anchoring";
    private static readonly ProtoId<ToolQualityPrototype> ScrewQuality = "Screwing";
    private static readonly ProtoId<TagPrototype> WallTag = "Wall";

    /// <summary>
    /// Water deeper than this swamps a vehicle. Shallow water runs up to 12 deep and only slows vehicles down;
    /// deep water is 18.
    /// </summary>
    private const float DeepDepth = 14f;

    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(0.5);

    private static readonly SoundSpecifier StallSound = new SoundPathSpecifier("/Audio/Effects/Fluids/splat.ogg");
    private static readonly SoundSpecifier FloodSound = new SoundPathSpecifier("/Audio/Effects/Fluids/glug.ogg");

    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private INetManager _net = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private VehiclePowerSourceSharedSystem _powerSource = default!;
    [Dependency] private TagSystem _tag = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedToolSystem _tool = default!;
    [Dependency] private Content.Shared.Vehicle.Systems.VehicleSystem _vehicles = default!;
    [Dependency] private RMCWaterSystem _water = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;

    private readonly HashSet<Entity<CMUAevBridgeSectionComponent>> _bridgeSpans = new();

    private TimeSpan _nextCheck;

    public override void Initialize()
    {
        SubscribeLocalEvent<CMUVehicleFloodComponent, VehicleCanRunEvent>(OnCanRun);
        SubscribeLocalEvent<CMUVehicleFloodComponent, CMUVehicleEngineStartAttemptEvent>(OnEngineStartAttempt);
        SubscribeLocalEvent<CMUVehicleFloodComponent, ExaminedEvent>(OnExamined);
        SubscribeLocalEvent<CMUVehicleFloodComponent, InteractUsingEvent>(OnInteractUsing);
        SubscribeLocalEvent<CMUVehicleFloodComponent, CMUVehicleFloodWrenchDoAfterEvent>(OnWrenchDoAfter);
        SubscribeLocalEvent<CMUVehicleFloodComponent, CMUVehicleFloodScrewDoAfterEvent>(OnScrewDoAfter);
        SubscribeLocalEvent<CMUVehicleFloodComponent, ComponentShutdown>(OnShutdown);
    }

    private void OnCanRun(Entity<CMUVehicleFloodComponent> ent, ref VehicleCanRunEvent args)
    {
        if (ent.Comp.Stalled || ent.Comp.Stage != CMUVehicleFloodStage.Dry)
            args.CanRun = false;
    }

    private void OnEngineStartAttempt(Entity<CMUVehicleFloodComponent> ent, ref CMUVehicleEngineStartAttemptEvent args)
    {
        if (args.Cancelled)
            return;

        LocId? reason = ent.Comp.Stage switch
        {
            CMUVehicleFloodStage.Flooded => "cmu-vehicle-flood-engine-flooded",
            CMUVehicleFloodStage.Waterlogged => "cmu-vehicle-flood-engine-waterlogged",
            CMUVehicleFloodStage.PlugsOut => "cmu-vehicle-flood-engine-plugs-out",
            _ => ent.Comp.Stalled ? "cmu-vehicle-flood-engine-stalled" : null,
        };

        if (reason == null)
            return;

        args.Cancelled = true;
        args.Reason = reason;
    }

    private void OnExamined(Entity<CMUVehicleFloodComponent> ent, ref ExaminedEvent args)
    {
        LocId? text = ent.Comp.Stage switch
        {
            CMUVehicleFloodStage.Flooded => "cmu-vehicle-flood-examine-flooded",
            CMUVehicleFloodStage.Waterlogged => "cmu-vehicle-flood-examine-waterlogged",
            CMUVehicleFloodStage.PlugsOut => "cmu-vehicle-flood-examine-plugs-out",
            _ => ent.Comp.Bogged ? "cmu-vehicle-flood-examine-bogged" : null,
        };

        if (text != null)
            args.PushMarkup(Loc.GetString(text.Value));
    }

    private void OnInteractUsing(Entity<CMUVehicleFloodComponent> ent, ref InteractUsingEvent args)
    {
        if (args.Handled)
            return;

        switch (ent.Comp.Stage)
        {
            case CMUVehicleFloodStage.Waterlogged when _tool.HasQuality(args.Used, WrenchQuality):
                args.Handled = true;
                _tool.UseTool(args.Used, args.User, ent, (float) ent.Comp.WrenchTime.TotalSeconds, WrenchQuality,
                    new CMUVehicleFloodWrenchDoAfterEvent());
                _popup.PopupClient(Loc.GetString("cmu-vehicle-flood-wrench-start"), args.User, args.User);
                break;
            case CMUVehicleFloodStage.PlugsOut when _tool.HasQuality(args.Used, ScrewQuality):
                args.Handled = true;
                _tool.UseTool(args.Used, args.User, ent, (float) ent.Comp.ScrewTime.TotalSeconds, ScrewQuality,
                    new CMUVehicleFloodScrewDoAfterEvent());
                _popup.PopupClient(Loc.GetString("cmu-vehicle-flood-screw-start"), args.User, args.User);
                break;
        }
    }

    private void OnWrenchDoAfter(Entity<CMUVehicleFloodComponent> ent, ref CMUVehicleFloodWrenchDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled || ent.Comp.Stage != CMUVehicleFloodStage.Waterlogged)
            return;

        args.Handled = true;
        ent.Comp.Stage = CMUVehicleFloodStage.PlugsOut;
        Dirty(ent);
        _popup.PopupClient(Loc.GetString("cmu-vehicle-flood-wrench-done"), args.User, args.User);
    }

    private void OnScrewDoAfter(Entity<CMUVehicleFloodComponent> ent, ref CMUVehicleFloodScrewDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled || ent.Comp.Stage != CMUVehicleFloodStage.PlugsOut)
            return;

        args.Handled = true;
        ent.Comp.Stage = CMUVehicleFloodStage.Dry;
        Dirty(ent);
        _popup.PopupClient(Loc.GetString("cmu-vehicle-flood-screw-done"), args.User, args.User);
        RefreshCanRun(ent);
    }

    private void OnShutdown(Entity<CMUVehicleFloodComponent> ent, ref ComponentShutdown args)
    {
        if (_net.IsClient)
            return;

        foreach (var water in ent.Comp.Water)
        {
            QueueDel(water);
        }

        ent.Comp.Water.Clear();
    }

    /// <summary>Whether the vehicle sits in uncovered water too deep to drive through.</summary>
    public bool IsInDeepWater(EntityUid vehicle)
    {
        var xform = Transform(vehicle);
        if (xform.GridUid is not { } grid || xform.ParentUid != grid)
            return false;

        return _water.TryGetWaterSurface(vehicle, out _, out var depth, out var covered) &&
               !covered &&
               depth > DeepDepth &&
               !IsOnBridge(vehicle, xform);
    }

    /// <summary>True when any part of the hull rests on a laid bridge span, which holds it up out of the water.</summary>
    private bool IsOnBridge(EntityUid vehicle, TransformComponent xform)
    {
        _bridgeSpans.Clear();
        _lookup.GetEntitiesIntersecting(xform.MapID, _lookup.GetWorldAABB(vehicle, xform), _bridgeSpans);
        return _bridgeSpans.Count > 0;
    }

    /// <summary>Top speed multiplier: bogged down in deep water, unless something is dragging it out.</summary>
    public float GetSpeedMultiplier(EntityUid vehicle)
    {
        if (!TryComp(vehicle, out CMUVehicleFloodComponent? flood) ||
            !flood.Bogged ||
            HasComp<CMUVehicleTowedComponent>(vehicle))
        {
            return 1f;
        }

        return Math.Clamp(flood.BogSpeed, 0f, 1f);
    }

    /// <summary>
    /// Lets up to <paramref name="tiles"/> tiles' worth of water out of a flooded interior. Once the last of it is
    /// gone the vehicle is left waterlogged, waiting on the engine repair.
    /// </summary>
    public void Drain(EntityUid vehicle, float tiles)
    {
        if (_net.IsClient ||
            !TryComp(vehicle, out CMUVehicleFloodComponent? flood) ||
            flood.Stage != CMUVehicleFloodStage.Flooded)
        {
            return;
        }

        flood.DrainCarry += tiles;
        while (flood.DrainCarry >= 1f && flood.Water.Count > 0)
        {
            flood.DrainCarry -= 1f;
            QueueDel(flood.Water[^1]);
            flood.Water.RemoveAt(flood.Water.Count - 1);
        }

        if (flood.Water.Count > 0)
            return;

        flood.DrainCarry = 0f;
        flood.Stage = CMUVehicleFloodStage.Waterlogged;
        Dirty(vehicle, flood);
        PopupCrew(vehicle, "cmu-vehicle-flood-drained", PopupType.Medium);
        _popup.PopupEntity(Loc.GetString("cmu-vehicle-flood-drained-outside"), vehicle);
    }

    public override void Update(float frameTime)
    {
        if (_net.IsClient)
            return;

        var now = _timing.CurTime;
        if (now < _nextCheck)
            return;

        _nextCheck = now + CheckInterval;

        var query = EntityQueryEnumerator<GridVehicleMoverComponent, VehicleComponent>();
        while (query.MoveNext(out var uid, out _, out var vehicle))
        {
            var deep = IsInDeepWater(uid);
            if (!TryComp(uid, out CMUVehicleFloodComponent? flood))
            {
                if (!deep)
                    continue;

                flood = EnsureComp<CMUVehicleFloodComponent>(uid);
            }

            var ent = new Entity<CMUVehicleFloodComponent>(uid, flood);
            if (deep)
                UpdateInDeepWater(ent, vehicle, now);
            else
                UpdateOutOfDeepWater(ent);

            // The interior may only exist once someone first climbs in.
            if (flood.Stage == CMUVehicleFloodStage.Flooded && flood.Water.Count == 0 && deep)
                FillInterior(ent);
        }
    }

    private void UpdateInDeepWater(Entity<CMUVehicleFloodComponent> ent, VehicleComponent vehicle, TimeSpan now)
    {
        var flood = ent.Comp;
        if (!flood.Bogged)
        {
            flood.Bogged = true;
            Dirty(ent);
            PopupCrew(ent, "cmu-vehicle-flood-bogged", PopupType.MediumCaution);
        }

        flood.DeepSince ??= now;
        var submerged = now - flood.DeepSince.Value;

        if (!flood.Stalled && submerged >= flood.StallDelay)
        {
            flood.Stalled = true;
            StallEngine(ent);
            _audio.PlayPvs(StallSound, ent);
            PopupCrew(ent, "cmu-vehicle-flood-stalled", PopupType.LargeCaution);
        }

        if (flood.Stage == CMUVehicleFloodStage.Dry && submerged >= flood.FloodDelay)
        {
            flood.Stage = CMUVehicleFloodStage.Flooded;
            Dirty(ent);
            FillInterior(ent);
            _audio.PlayPvs(FloodSound, ent);
            PopupCrew(ent, "cmu-vehicle-flood-flooding", PopupType.LargeCaution);
        }
    }

    private void UpdateOutOfDeepWater(Entity<CMUVehicleFloodComponent> ent)
    {
        var flood = ent.Comp;
        flood.DeepSince = null;
        var changed = flood.Bogged || flood.Stalled;
        flood.Bogged = false;
        flood.Stalled = false;

        if (changed)
        {
            Dirty(ent);
            RefreshCanRun(ent);
        }

        if (flood.Stage == CMUVehicleFloodStage.Dry)
            RemCompDeferred<CMUVehicleFloodComponent>(ent);
    }

    private void StallEngine(EntityUid vehicle)
    {
        if (TryComp(vehicle, out VehicleMovementModeComponent? mode) &&
            mode.Enabled &&
            TryComp(vehicle, out VehiclePowerSourceTankComponent? tank))
        {
            // Switching a running engine turns it off.
            _powerSource.SwitchEngine((vehicle, tank));
        }

        RefreshCanRun(vehicle);
    }

    private void RefreshCanRun(EntityUid vehicle)
    {
        if (TryComp(vehicle, out VehicleComponent? vehicleComp))
            _vehicles.RefreshCanRun((vehicle, vehicleComp));
    }

    /// <summary>Puts the crew compartment under water, a tile at a time, the way Shepherd's riverbed is.</summary>
    private void FillInterior(Entity<CMUVehicleFloodComponent> ent)
    {
        if (!TryComp(ent, out VehicleInteriorComponent? interior) ||
            !TryComp(interior.Grid, out MapGridComponent? gridComp))
        {
            return;
        }

        var grid = interior.Grid;
        var tiles = _map.GetAllTilesEnumerator(grid, gridComp);
        while (tiles.MoveNext(out var tileRef))
        {
            var indices = tileRef.Value.GridIndices;
            if (IsWall(grid, gridComp, indices))
                continue;

            var water = SpawnAtPosition(ent.Comp.WaterPrototype, _map.GridTileToLocal(grid, gridComp, indices));
            ent.Comp.Water.Add(water);
        }
    }

    private bool IsWall(EntityUid grid, MapGridComponent gridComp, Vector2i indices)
    {
        var anchored = _map.GetAnchoredEntitiesEnumerator(grid, gridComp, indices);
        while (anchored.MoveNext(out var uid))
        {
            if (_tag.HasTag(uid.Value, WallTag))
                return true;
        }

        return false;
    }

    /// <summary>Tells everyone aboard: the driver, and whoever is in the back.</summary>
    private void PopupCrew(EntityUid vehicle, LocId message, PopupType type)
    {
        var text = Loc.GetString(message);
        var told = new HashSet<EntityUid>();
        if (TryComp(vehicle, out VehicleComponent? vehicleComp) && vehicleComp.Operator is { } driver)
        {
            told.Add(driver);
            _popup.PopupCursor(text, driver, type);
        }

        if (!TryComp(vehicle, out VehicleInteriorComponent? interior))
            return;

        foreach (var passenger in interior.Passengers)
        {
            if (told.Add(passenger) && !TerminatingOrDeleted(passenger))
                _popup.PopupEntity(text, passenger, passenger, type);
        }
    }
}
