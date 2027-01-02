using Content.Shared._RMC14.Xenonids.Weeds;
using Content.Shared.Movement.Components;
using Robust.Shared.Network;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Player;

namespace Content.Shared.Movement.Systems;

public sealed partial class MovementSpeedModifierSystem
{
    [Dependency] private INetManager _cmuNet = default!;
    [Dependency] private ISharedPlayerManager _cmuPlayers = default!;

    // The server already sends weed state and the final walk/sprint multipliers.
    // Client-only actors and locally simulated bodies still need the real contacts.
    public bool CMUUsesServerWeedContacts(EntityUid uid, PhysicsComponent body)
    {
        return _cmuNet.IsClient && !body.Predict && body.BodyType == BodyType.KinematicController &&
               _cmuPlayers.LocalEntity != uid && !IsClientSide(uid) &&
               HasComp<AffectableByWeedsComponent>(uid) &&
               HasComp<MovementSpeedModifierComponent>(uid);
    }

    private bool CMUKeepServerWeedSpeed(EntityUid uid)
    {
        return _cmuNet.IsClient &&
               TryComp(uid, out AffectableByWeedsComponent? weeds) && weeds.OnXenoWeeds &&
               TryComp(uid, out PhysicsComponent? body) && CMUUsesServerWeedContacts(uid, body);
    }
}
