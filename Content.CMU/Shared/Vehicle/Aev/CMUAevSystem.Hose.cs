using System.Linq;
using Content.Shared._RMC14.Water;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Examine;
using Content.Shared.Fluids.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction.Events;
using Content.Shared.Verbs;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Content.Shared.Maps;

namespace Content.Shared.CMU14.Vehicle.Aev;

/// <summary>
/// The firefighting line on the back of the AEV: pull the nozzle off the reel and spray from the vehicle's tank.
/// </summary>
public sealed partial class CMUAevSystem
{
    [Dependency] private SharedContainerSystem _container = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedSolutionContainerSystem _solutions = default!;
    [Dependency] private RMCWaterSystem _water = default!;

    private const string HoseWater = "Water";


    private readonly HashSet<Entity<RMCWaterComponent>> _waterNearby = new();

    private static readonly Color HoseColor = Color.FromHex("#1c1a18");

    private void InitializeHose()
    {
        SubscribeLocalEvent<CMUAevHoseReelComponent, GetVerbsEvent<Verb>>(OnReelGetVerbs);
        SubscribeLocalEvent<CMUAevHoseReelComponent, ExaminedEvent>(OnReelExamined);
        SubscribeLocalEvent<CMUAevHoseReelComponent, ComponentShutdown>(OnReelShutdown);
        SubscribeLocalEvent<CMUAevHoseNozzleComponent, MapInitEvent>(OnNozzleMapInit);
        SubscribeLocalEvent<CMUAevHoseNozzleComponent, UseInHandEvent>(OnNozzleUseInHand);
        SubscribeLocalEvent<CMUAevHoseNozzleComponent, ExaminedEvent>(OnNozzleExamined);
    }

    private void OnNozzleMapInit(Entity<CMUAevHoseNozzleComponent> ent, ref MapInitEvent args)
    {
        ApplyNozzleSetting(ent);
    }

    /// <summary>Z twists the nozzle between a wide spray and a single hard jet.</summary>
    private void OnNozzleUseInHand(Entity<CMUAevHoseNozzleComponent> ent, ref UseInHandEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = true;
        ent.Comp.Narrow = !ent.Comp.Narrow;
        Dirty(ent);
        ApplyNozzleSetting(ent);

        _audio.PlayPredicted(ent.Comp.AdjustSound, ent, args.User);
        _popup.PopupClient(Loc.GetString(ent.Comp.Narrow ? "cmu-aev-hose-narrowed" : "cmu-aev-hose-widened"),
            args.User,
            args.User);
    }

    private void OnNozzleExamined(Entity<CMUAevHoseNozzleComponent> ent, ref ExaminedEvent args)
    {
        args.PushMarkup(Loc.GetString(ent.Comp.Narrow ? "cmu-aev-hose-examine-narrow" : "cmu-aev-hose-examine-wide"));
    }

    private void ApplyNozzleSetting(Entity<CMUAevHoseNozzleComponent> ent)
    {
        if (!TryComp(ent, out SprayComponent? spray))
            return;

        var narrow = ent.Comp.Narrow;
        // The spray component has no setter API, and the nozzle is the only thing that reshapes it.
        #pragma warning disable RA0002
        spray.SprayedPrototype = narrow ? ent.Comp.NarrowSpray : ent.Comp.WideSpray;
        spray.VaporAmount = narrow ? ent.Comp.NarrowVaporAmount : ent.Comp.WideVaporAmount;
        spray.VaporSpread = narrow ? ent.Comp.NarrowVaporSpread : ent.Comp.WideVaporSpread;
        spray.SprayDistance = narrow ? ent.Comp.NarrowDistance : ent.Comp.WideDistance;
        #pragma warning restore RA0002
    }

    private void OnReelGetVerbs(Entity<CMUAevHoseReelComponent> ent, ref GetVerbsEvent<Verb> args)
    {
        var user = args.User;

        // Whoever holds a nozzle gets the stow verb for their own hose; anyone else can take a free one.
        var cable = GetHeldHose(ent.Comp, user);
        if (cable == null && ent.Comp.Cables.Count >= ent.Comp.Hoses && ent.Comp.Cables.Count > 0)
            cable = ent.Comp.Cables[0];

        AddReelVerb(ref args,
            ent,
            cable,
            CMUAevLineKind.Hose,
            "cmu-aev-hose-take-verb",
            "cmu-aev-hose-stow-verb",
            ent.Comp.Hoses > 1 ? "cmu-aev-hose-all-in-use" : "cmu-aev-hose-in-use",
            () => TakeNozzle(ent, user));
    }

    /// <summary>The hose whose nozzle <paramref name="user"/> is holding, if any.</summary>
    private EntityUid? GetHeldHose(CMUAevHoseReelComponent reel, EntityUid user)
    {
        foreach (var cable in reel.Cables)
        {
            if (TryComp(cable, out CMUAevCableComponent? comp) &&
                comp.Item is { } nozzle &&
                _hands.IsHolding(user, nozzle))
            {
                return cable;
            }
        }

        return null;
    }

    private void OnReelExamined(Entity<CMUAevHoseReelComponent> ent, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange)
            return;

        args.PushMarkup(Loc.GetString("cmu-aev-hose-examine",
            ("water", (int) ent.Comp.Water),
            ("max", (int) ent.Comp.MaxWater)));
    }

    private void OnReelShutdown(Entity<CMUAevHoseReelComponent> ent, ref ComponentShutdown args)
    {
        if (_net.IsClient)
            return;

        foreach (var cable in ent.Comp.Cables)
        {
            EntityUid? remove = cable;
            RemoveCable(ref remove);
        }

        ent.Comp.Cables.Clear();
    }

    private void TakeNozzle(Entity<CMUAevHoseReelComponent> ent, EntityUid user)
    {
        if (ent.Comp.Cables.Count >= ent.Comp.Hoses ||
            GetHeldHose(ent.Comp, user) != null ||
            !TryRunOutCable(ent, user, ent.Comp.NozzlePrototype, CMUAevLineKind.Hose, ent.Comp.LineLength,
                HoseColor, out var cable, out var nozzle))
        {
            return;
        }

        ent.Comp.Cables.Add(cable);
        ent.Comp.NextTick = _timing.CurTime + ent.Comp.TickInterval;
        Dirty(ent);

        // The nozzle comes off the reel empty; fill it from the tank.
        TopUpNozzle(ent, nozzle);
        _popup.PopupEntity(Loc.GetString("cmu-aev-hose-taken"), user, user);
    }

    /// <summary>Puts the nozzle back on the reel, pouring what it still holds back into the tank.</summary>
    private void ReelInHose(Entity<CMUAevHoseReelComponent> ent, EntityUid cable, EntityUid? user, LocId? popup)
    {
        if (!ent.Comp.Cables.Remove(cable))
            return;

        if (TryComp(cable, out CMUAevCableComponent? cableComp) &&
            cableComp.Item is { } nozzle &&
            !TerminatingOrDeleted(nozzle) &&
            TryComp(nozzle, out SprayComponent? spray) &&
            _solutions.TryGetSolution(nozzle, spray.Solution, out _, out var solution))
        {
            ent.Comp.Water = MathF.Min(ent.Comp.MaxWater, ent.Comp.Water + solution.Volume.Float());
        }

        if (TryComp(cable, out CMUAevCableComponent? endComp) && endComp.Item is { } end && ent.Comp.DraftNozzle == end ||
            ent.Comp.DraftNozzle is { } drafting && TerminatingOrDeleted(drafting))
        {
            ent.Comp.DraftFrom = null;
            ent.Comp.DraftNozzle = null;
        }

        EntityUid? remove = cable;
        RemoveCable(ref remove);
        Dirty(ent);

        _audio.PlayPvs(ent.Comp.ReelSound, ent.Owner);
        if (user != null && popup != null)
            _popup.PopupEntity(Loc.GetString(popup.Value), user.Value, user.Value);
    }

    /// <summary>Keeps the nozzle charged from the tank, so it sprays until the tank itself runs dry.</summary>
    private void TopUpNozzle(Entity<CMUAevHoseReelComponent> ent, EntityUid nozzle)
    {
        if (ent.Comp.Water <= 0f ||
            !TryComp(nozzle, out SprayComponent? spray) ||
            !_solutions.TryGetSolution(nozzle, spray.Solution, out var soln, out var solution))
        {
            return;
        }

        var wanted = MathF.Min((solution.MaxVolume - solution.Volume).Float(), ent.Comp.Water);
        if (wanted <= 0f)
            return;

        if (_solutions.TryAddReagent(soln.Value, HoseWater, wanted, out var accepted))
            ent.Comp.Water -= accepted.Float();
    }

    private void UpdateHose(TimeSpan now)
    {
        var query = EntityQueryEnumerator<CMUAevHoseReelComponent>();
        while (query.MoveNext(out var uid, out var reel))
        {
            if (now < reel.NextTick)
                continue;

            var interval = reel.TickInterval;
            reel.NextTick = now + interval;
            var ent = new Entity<CMUAevHoseReelComponent>(uid, reel);

            // Parked in water, the pump draws the tank back up.
            if (reel.Water < reel.MaxWater && _water.IsOnWater(uid))
            {
                reel.Water = MathF.Min(reel.MaxWater, reel.Water + reel.PumpPerSecond * (float) interval.TotalSeconds);
                Dirty(ent);
            }

            if (reel.Cables.Count == 0)
                continue;

            foreach (var cable in reel.Cables.ToArray())
            {
                switch (UpdateCable(cable, out var carrier))
                {
                    case CableState.Dropped:
                        ReelInHose(ent, cable, null, null);
                        break;
                    case CableState.TooFar:
                        ReelInHose(ent, cable, carrier == default ? null : carrier, "cmu-aev-hose-line-end");
                        break;
                    case CableState.Carried when TryComp(cable, out CMUAevCableComponent? cableComp) &&
                                                 cableComp.Item is { } nozzle:
                        if (reel.DraftNozzle == nozzle)
                            UpdateDraft(ent, carrier, (float) interval.TotalSeconds);

                        TopUpNozzle(ent, nozzle);
                        break;
                }
            }
        }
    }

    /// <summary>
    /// Clicking open water with the nozzle drops it in to draw the tank back up, or lifts it out again.
    /// Returns false when <paramref name="click"/> isn't water, so the nozzle sprays as usual.
    /// </summary>
    public bool TryToggleDraft(EntityUid nozzle, EntityUid user, EntityCoordinates click)
    {
        if (!TryComp(nozzle, out CMUAevLineEndComponent? end) ||
            end.Kind != CMUAevLineKind.Hose ||
            !TryComp(end.Vehicle, out CMUAevHoseReelComponent? reel))
        {
            return false;
        }

        var target = _transform.ToMapCoordinates(click);
        if (!IsWaterAt(target))
            return false;

        if (_net.IsClient)
            return true;

        var ent = new Entity<CMUAevHoseReelComponent>(end.Vehicle.Value, reel);
        if (reel.DraftFrom != null)
        {
            if (reel.DraftNozzle == nozzle)
                StopDraft(ent, user, "cmu-aev-hose-draft-stopped");
            else
                _popup.PopupEntity(Loc.GetString("cmu-aev-hose-draft-busy"), user, user);

            return true;
        }

        var userPos = _transform.GetMapCoordinates(user);
        if (userPos.MapId != target.MapId || (userPos.Position - target.Position).Length() > reel.DraftReach + 0.5f)
        {
            _popup.PopupEntity(Loc.GetString("cmu-aev-hose-draft-too-far"), user, user);
            return true;
        }

        if (reel.Water >= reel.MaxWater)
        {
            _popup.PopupEntity(Loc.GetString("cmu-aev-hose-draft-full"), user, user);
            return true;
        }

        reel.DraftFrom = target;
        reel.DraftNozzle = nozzle;
        _audio.PlayPvs(reel.DraftSound, user);
        _popup.PopupEntity(Loc.GetString("cmu-aev-hose-draft-started"), user, user);
        return true;
    }

    /// <summary>Whether the nozzle is down in the water filling the tank, so it shouldn't spray.</summary>
    public bool IsDrafting(EntityUid nozzle)
    {
        return TryComp(nozzle, out CMUAevLineEndComponent? end) &&
               TryComp(end.Vehicle, out CMUAevHoseReelComponent? reel) &&
               reel.DraftFrom != null &&
               reel.DraftNozzle == nozzle;
    }

    /// <summary>Whether there is water to draw from at <paramref name="coordinates"/>: a water tile or a body of water on it.</summary>
    public bool IsWaterAt(MapCoordinates coordinates)
    {
        if (coordinates.MapId == MapId.Nullspace)
            return false;

        _waterNearby.Clear();
        _lookup.GetEntitiesInRange(coordinates, 0.3f, _waterNearby);
        if (_waterNearby.Count > 0)
            return true;

        if (!_map.TryFindGridAt(coordinates, out var grid, out var gridComp))
            return false;

        var tile = _map.GetTileRef(grid, gridComp, coordinates);
        return !tile.Tile.IsEmpty && ((ContentTileDefinition) _tiles[tile.Tile.TypeId]).RMCWaterDepth > 0;
    }

    private void UpdateDraft(Entity<CMUAevHoseReelComponent> ent, EntityUid carrier, float seconds)
    {
        if (ent.Comp.DraftFrom is not { } from)
            return;

        var pos = _transform.GetMapCoordinates(carrier);
        if (pos.MapId != from.MapId || (pos.Position - from.Position).Length() > ent.Comp.DraftReach)
        {
            StopDraft(ent, carrier, "cmu-aev-hose-draft-moved");
            return;
        }

        ent.Comp.Water = MathF.Min(ent.Comp.MaxWater, ent.Comp.Water + ent.Comp.DraftPerSecond * seconds);
        Dirty(ent);

        if (ent.Comp.Water >= ent.Comp.MaxWater)
            StopDraft(ent, carrier, "cmu-aev-hose-draft-full");
    }

    private void StopDraft(Entity<CMUAevHoseReelComponent> ent, EntityUid user, LocId message)
    {
        ent.Comp.DraftFrom = null;
        ent.Comp.DraftNozzle = null;
        _popup.PopupEntity(Loc.GetString(message, ("water", (int) ent.Comp.Water), ("max", (int) ent.Comp.MaxWater)), user, user);
    }
}
