using System.Numerics;
using Content.Shared._RMC14.Xenonids;
using Content.Shared.Hands.Components;
using Content.Shared.Interaction;
using Content.Shared.Vehicle.Components;
using Content.Shared.Verbs;
using Robust.Shared.Audio;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Shared.CMU14.Vehicle.Aev;

/// <summary>
/// The cables run off the back of the AEV: the firefighting hose, the service line and the tow cable. Each is
/// pulled off the rear of the hull by hand, paid out along the ground behind whoever carries it, and reels itself
/// back in when dropped, stowed or dragged past the end of the line.
/// </summary>
public sealed partial class CMUAevSystem
{
    private static readonly SoundSpecifier ReelSound = new SoundPathSpecifier("/Audio/Effects/rustle1.ogg");

    private static readonly SpriteSpecifier TakeIcon =
        new SpriteSpecifier.Texture(new ResPath("/Textures/Interface/VerbIcons/pickup.svg.192dpi.png"));

    private static readonly SpriteSpecifier StowIcon =
        new SpriteSpecifier.Texture(new ResPath("/Textures/Interface/VerbIcons/eject.svg.192dpi.png"));

    // Slack is laid down every half tile walked, and picked back up when its carrier walks back over it.
    private const float PathStep = 0.5f;
    private const float PathPickup = 0.35f;
    private const int MaxPathPoints = 96;

    /// <summary>How far, in tiles, someone can be from a vehicle's hull to clip a line onto it.</summary>
    private const float HookReach = 1.5f;

    /// <summary>How far behind the hull someone can stand to reach the reels.</summary>
    private const float ReelReach = 1.5f;

    private enum CableState : byte
    {
        Carried,
        Hooked,
        Dropped,
        TooFar,
    }

    private void InitializeLines()
    {
        SubscribeLocalEvent<CMUAevLineEndComponent, AfterInteractEvent>(OnLineEndAfterInteract);
        SubscribeLocalEvent<CMUAevCableComponent, ComponentShutdown>(OnCableShutdown);
    }

    private void OnCableShutdown(Entity<CMUAevCableComponent> ent, ref ComponentShutdown args)
    {
        if (_net.IsClient)
            return;

        if (ent.Comp.Item is { } item)
            QueueDel(item);
    }

    /// <summary>
    /// Clicking a vehicle with a service coupling or tow hook clips it on. Clicking the AEV stows the tow hook, and
    /// couples the service line onto its own fuel inlet; the stow verb puts the service line away.
    /// </summary>
    private void OnLineEndAfterInteract(Entity<CMUAevLineEndComponent> ent, ref AfterInteractEvent args)
    {
        if (args.Handled ||
            ent.Comp.Kind == CMUAevLineKind.Hose ||
            args.Target is not { } target ||
            ent.Comp.Vehicle is not { } vehicle ||
            !HasComp<VehicleComponent>(target))
        {
            return;
        }

        args.Handled = true;
        if (_net.IsClient)
            return;

        var user = args.User;
        if (target == vehicle)
        {
            // The service line couples onto the vehicle's own fuel inlet; the others go back on their reels.
            if (ent.Comp.Kind == CMUAevLineKind.Service &&
                TryComp(vehicle, out CMUAevServiceComponent? ownService) &&
                ownService.Cable is { } ownCable &&
                TryCoupleService((vehicle, ownService), user, vehicle))
            {
                HookCable(ownCable, vehicle);
                _audio.PlayPvs(ReelSound, vehicle);
                return;
            }

            if (ent.Comp.Kind != CMUAevLineKind.Service)
                StowLine(vehicle, ent.Comp.Kind, user);

            return;
        }

        if (!IsNearHull(target, user, HookReach))
        {
            _popup.PopupEntity(Loc.GetString("cmu-aev-line-too-far-to-hook", ("target", target)), user, user);
            return;
        }

        switch (ent.Comp.Kind)
        {
            case CMUAevLineKind.Service when TryComp(vehicle, out CMUAevServiceComponent? service):
                if (service.Cable is { } serviceCable && TryCoupleService((vehicle, service), user, target))
                {
                    HookCable(serviceCable, target);
                    _audio.PlayPvs(ReelSound, target);
                }

                break;
            case CMUAevLineKind.Tow when TryComp(vehicle, out CMUAevTowComponent? tow):
                TryHookTow((vehicle, tow), user, target);
                break;
        }
    }

    /// <summary>Puts whichever line <paramref name="user"/> is carrying back on its reel.</summary>
    private void StowLine(EntityUid vehicle, CMUAevLineKind kind, EntityUid user)
    {
        switch (kind)
        {
            case CMUAevLineKind.Hose when TryComp(vehicle, out CMUAevHoseReelComponent? hose) &&
                                          GetHeldHose(hose, user) is { } heldHose:
                ReelInHose((vehicle, hose), heldHose, user, "cmu-aev-hose-stowed");
                break;
            case CMUAevLineKind.Service when TryComp(vehicle, out CMUAevServiceComponent? service):
                RemoveCable(ref service.Cable);
                _audio.PlayPvs(ReelSound, vehicle);
                _popup.PopupEntity(Loc.GetString("cmu-aev-service-stowed"), user, user);
                break;
            case CMUAevLineKind.Tow when TryComp(vehicle, out CMUAevTowComponent? tow):
                RemoveCable(ref tow.Cable);
                _audio.PlayPvs(ReelSound, vehicle);
                _popup.PopupEntity(Loc.GetString("cmu-aev-tow-stowed"), user, user);
                break;
        }
    }

    /// <summary>Adds the take or stow verb for one of the vehicle's reels.</summary>
    private void AddReelVerb(
        ref GetVerbsEvent<Verb> args,
        EntityUid vehicle,
        EntityUid? cable,
        CMUAevLineKind kind,
        LocId takeText,
        LocId stowText,
        LocId busyText,
        Action take)
    {
        if (!args.CanInteract || args.Hands == null || HasComp<XenoComponent>(args.User))
            return;

        var user = args.User;
        if (TryComp(cable, out CMUAevCableComponent? cableComp) &&
            cableComp.Item is { } item &&
            _hands.IsHolding(user, item))
        {
            args.Verbs.Add(new Verb
            {
                Text = Loc.GetString(stowText),
                Icon = StowIcon,
                Act = () =>
                {
                    if (!_net.IsClient)
                        StowLine(vehicle, kind, user);
                },
            });
            return;
        }

        if (!CanReachReel(vehicle, user, kind))
            return;

        args.Verbs.Add(new Verb
        {
            Text = Loc.GetString(takeText),
            Icon = TakeIcon,
            Disabled = cable != null,
            Message = cable != null ? Loc.GetString(busyText) : null,
            Act = () =>
            {
                if (!_net.IsClient && CanReachReel(vehicle, user, kind))
                    take();
            },
        });
    }

    /// <summary>
    /// Pulls a line off the reel: puts its end item in <paramref name="user"/>'s hands and runs a cable to it.
    /// </summary>
    private bool TryRunOutCable(
        EntityUid vehicle,
        EntityUid user,
        EntProtoId itemPrototype,
        CMUAevLineKind kind,
        float length,
        Color color,
        out EntityUid cable,
        out EntityUid item)
    {
        cable = default;
        item = SpawnAtPosition(itemPrototype, Transform(user).Coordinates);
        if (!_hands.TryPickupAnyHand(user, item))
        {
            Del(item);
            _popup.PopupEntity(Loc.GetString("cmu-aev-line-hands-full"), user, user);
            return false;
        }

        cable = Spawn(null, new EntityCoordinates(vehicle, Vector2.Zero));
        var cableComp = AddComp<CMUAevCableComponent>(cable);
        cableComp.Vehicle = vehicle;
        cableComp.End = item;
        cableComp.Item = item;
        cableComp.Kind = kind;
        cableComp.Length = length;
        cableComp.Color = color;
        cableComp.PathMap = Transform(vehicle).MapID;
        Dirty(cable, cableComp);

        var end = EnsureComp<CMUAevLineEndComponent>(item);
        end.Cable = cable;
        end.Vehicle = vehicle;
        end.Kind = kind;
        Dirty(item, end);

        _audio.PlayPvs(ReelSound, vehicle);
        return true;
    }

    /// <summary>Clips the end of the cable onto <paramref name="target"/>, freeing the carrier's hands.</summary>
    private void HookCable(EntityUid cable, EntityUid target)
    {
        if (!TryComp(cable, out CMUAevCableComponent? comp))
            return;

        if (comp.Item is { } item)
            QueueDel(item);

        comp.Item = null;
        comp.End = target;
        comp.Path.Clear();
        Dirty(cable, comp);
    }

    /// <summary>
    /// Takes the end of a hooked cable off whatever it is clipped to and puts it back in <paramref name="user"/>'s
    /// hands, still run out from the reel, to stow or hook onto something else.
    /// </summary>
    private bool TryUnhookCableToHand(EntityUid cable, EntityUid user, EntProtoId itemPrototype)
    {
        if (!TryComp(cable, out CMUAevCableComponent? comp) || comp.Item != null)
            return false;

        var item = SpawnAtPosition(itemPrototype, Transform(user).Coordinates);
        if (!_hands.TryPickupAnyHand(user, item))
        {
            Del(item);
            _popup.PopupEntity(Loc.GetString("cmu-aev-line-hands-full"), user, user);
            return false;
        }

        var end = EnsureComp<CMUAevLineEndComponent>(item);
        end.Cable = cable;
        end.Vehicle = comp.Vehicle;
        end.Kind = comp.Kind;
        Dirty(item, end);

        comp.Item = item;
        comp.End = item;
        comp.Path.Clear();
        Dirty(cable, comp);

        _audio.PlayPvs(ReelSound, user);
        return true;
    }

    /// <summary>Reels the cable in, deleting it and whatever item is on its end.</summary>
    private void RemoveCable(ref EntityUid? cable)
    {
        if (cable is { } uid && !TerminatingOrDeleted(uid))
            QueueDel(uid);

        cable = null;
    }

    private bool IsCableHookedTo(EntityUid? cable, EntityUid target)
    {
        return TryComp(cable, out CMUAevCableComponent? comp) && comp.Item == null && comp.End == target;
    }

    /// <summary>
    /// Lays slack behind whoever carries the end of the cable, and picks it back up as they walk back along it.
    /// </summary>
    private CableState UpdateCable(EntityUid cable, out EntityUid carrier)
    {
        carrier = default;
        if (!TryComp(cable, out CMUAevCableComponent? comp))
            return CableState.Dropped;

        if (comp.Item is not { } item)
            return comp.End != null ? CableState.Hooked : CableState.Dropped;

        if (TerminatingOrDeleted(item) ||
            !_container.TryGetContainingContainer((item, null, null), out var container) ||
            !TryComp(container.Owner, out HandsComponent? hands) ||
            !_hands.IsHolding((container.Owner, hands), item))
        {
            return CableState.Dropped;
        }

        carrier = container.Owner;
        var vehicleXform = Transform(comp.Vehicle);
        var carrierXform = Transform(carrier);
        if (vehicleXform.MapID != carrierXform.MapID)
            return CableState.TooFar;

        var position = _transform.GetWorldPosition(carrierXform);
        var rear = GetRearAnchor(comp.Vehicle);
        var changed = false;

        if (comp.PathMap != vehicleXform.MapID)
        {
            comp.Path.Clear();
            comp.PathMap = vehicleXform.MapID;
            changed = true;
        }

        // Walking back over slack gathers it up.
        if ((position - rear).Length() < PathPickup * 2f)
        {
            if (comp.Path.Count > 0)
            {
                comp.Path.Clear();
                changed = true;
            }
        }
        else
        {
            for (var i = 0; i < comp.Path.Count; i++)
            {
                if ((comp.Path[i] - position).Length() >= PathPickup)
                    continue;

                comp.Path.RemoveRange(i, comp.Path.Count - i);
                changed = true;
                break;
            }

            var last = comp.Path.Count > 0 ? comp.Path[^1] : rear;
            if ((position - last).Length() >= PathStep)
            {
                comp.Path.Add(position);
                if (comp.Path.Count > MaxPathPoints)
                    comp.Path.RemoveAt(0);

                changed = true;
            }
        }

        if (changed)
            Dirty(cable, comp);

        // Measured along the ground it lies on, not as the crow flies.
        var laid = 0f;
        var from = rear;
        foreach (var point in comp.Path)
        {
            laid += (point - from).Length();
            from = point;
        }

        laid += (position - from).Length();
        return laid > comp.Length ? CableState.TooFar : CableState.Carried;
    }

    /// <summary>World position of the middle of the back of the hull, where the reels are.</summary>
    public Vector2 GetRearAnchor(EntityUid vehicle)
    {
        var xform = Transform(vehicle);
        var hull = _lookup.GetWorldAABB(vehicle, xform);
        if (!TryComp(vehicle, out GridVehicleMoverComponent? mover) || mover.CurrentDirection == Vector2i.Zero)
            return hull.Center;

        var gridRotation = xform.GridUid is { } grid ? _transform.GetWorldRotation(grid) : Angle.Zero;
        var facing = gridRotation.RotateVec(new Vector2(mover.CurrentDirection.X, mover.CurrentDirection.Y));
        var half = hull.Size / 2f;
        return hull.Center - new Vector2(facing.X * half.X, facing.Y * half.Y);
    }

    /// <summary>Whether <paramref name="user"/> is within <paramref name="reach"/> tiles of the vehicle's hull.</summary>
    private bool IsNearHull(EntityUid vehicle, EntityUid user, float reach)
    {
        var vehicleXform = Transform(vehicle);
        var userXform = Transform(user);
        if (vehicleXform.MapID != userXform.MapID)
            return false;

        var pos = _transform.GetWorldPosition(userXform);
        var hull = _lookup.GetWorldAABB(vehicle, vehicleXform);
        var dx = MathF.Max(MathF.Max(hull.Left - pos.X, 0f), pos.X - hull.Right);
        var dy = MathF.Max(MathF.Max(hull.Bottom - pos.Y, 0f), pos.Y - hull.Top);
        return dx * dx + dy * dy <= reach * reach;
    }

    /// <summary>
    /// Whether <paramref name="user"/> can reach the reel for <paramref name="kind"/>: from the back of the hull, or
    /// from either side as well for a hose reel fitted for side access.
    /// </summary>
    private bool CanReachReel(EntityUid vehicle, EntityUid user, CMUAevLineKind kind)
    {
        if (IsBehindHull(vehicle, user, ReelReach))
            return true;

        if (kind != CMUAevLineKind.Hose ||
            !TryComp(vehicle, out CMUAevHoseReelComponent? reel) || !reel.SideAccess ||
            !TryComp(vehicle, out GridVehicleMoverComponent? mover) || mover.CurrentDirection == Vector2i.Zero)
            return false;

        var userXform = Transform(user);
        if (Transform(vehicle).MapID != userXform.MapID)
            return false;

        var userPos = _transform.GetWorldPosition(userXform);
        var dir = mover.CurrentDirection;
        var left = GetStripAhead(vehicle, new Vector2i(-dir.Y, dir.X), ReelReach);
        var right = GetStripAhead(vehicle, new Vector2i(dir.Y, -dir.X), ReelReach);
        return left.Enlarged(0.5f).Contains(userPos) || right.Enlarged(0.5f).Contains(userPos);
    }

    /// <summary>Whether <paramref name="user"/> stands within <paramref name="reach"/> tiles of the back of the hull.</summary>
    private bool IsBehindHull(EntityUid vehicle, EntityUid user, float reach)
    {
        var vehicleXform = Transform(vehicle);
        var userXform = Transform(user);
        if (vehicleXform.MapID != userXform.MapID)
            return false;

        var userPos = _transform.GetWorldPosition(userXform);
        var hull = _lookup.GetWorldAABB(vehicle, vehicleXform);

        // A vehicle that has never moved has no facing yet, so any side of the hull will do.
        if (!TryComp(vehicle, out GridVehicleMoverComponent? mover) || mover.CurrentDirection == Vector2i.Zero)
            return hull.Enlarged(reach).Contains(userPos);

        var rear = GetStripAhead(vehicle, new Vector2i(-mover.CurrentDirection.X, -mover.CurrentDirection.Y), reach);
        // The strip is inset from the hull's sides; let someone at the corners reach it too.
        return rear.Enlarged(0.5f).Contains(userPos);
    }
}
