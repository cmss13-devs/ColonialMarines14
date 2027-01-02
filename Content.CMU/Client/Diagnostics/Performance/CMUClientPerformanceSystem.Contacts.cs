using System.Text;
using Content.Client.Viewport;
using Content.Shared._RMC14.Xenonids;
using Content.Shared._RMC14.Xenonids.Weeds;
using Content.Shared.Body;
using Content.Shared.Movement.Components;
using Robust.Shared.Map;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;

namespace Content.Client.CMU14.Diagnostics.Performance;

public sealed partial class CMUClientPerformanceSystem
{
    // Only at the five-second report boundary. The main inventory can hit its
    // component budget before reaching players in a large battle.
    internal void AppendCombatContacts(StringBuilder text)
    {
        var view = ScalingViewport.LastZRenderDebugStats;
        var haveView = view.UsedZRender && view.BaseMapId != MapId.Nullspace && view.ViewportWorldArea > 0f;
        var transform = EntityManager.System<SharedTransformSystem>();
        var physics = EntityManager.System<SharedPhysicsSystem>();
        var weeds = GetEntityQuery<XenoWeedsComponent>();
        var xenos = GetEntityQuery<XenoComponent>();
        var humans = GetEntityQuery<VisualBodyComponent>();
        var actors = 0;
        var awake = 0;
        var predicted = 0;
        var links = 0;
        var weedLinks = 0;
        var inViewXenos = 0;
        var inViewHumans = 0;
        var truncated = false;
        // Remote actors can lack InputMover on the client.
        var query = EntityQueryEnumerator<MovementSpeedModifierComponent, PhysicsComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out var body, out var xform))
        {
            if (actors >= 2048 || links >= 16384)
            {
                truncated = true;
                break;
            }
            if ((MetaData(uid).Flags & MetaDataFlags.Detached) != 0)
                continue;
            actors++;
            if (body.Awake)
                awake++;
            if (body.Predict)
                predicted++;
            if (haveView && xform.MapID == view.BaseMapId &&
                view.ViewportWorldAabb.Contains(transform.GetWorldPosition(xform)))
            {
                if (xenos.HasComp(uid))
                    inViewXenos++;
                else if (humans.HasComp(uid))
                    inViewHumans++;
            }
            if (body.ContactCount == 0)
                continue;
            var contacts = physics.GetContacts(uid);
            while (contacts.MoveNext(out var contact))
            {
                if (links >= 16384)
                {
                    truncated = true;
                    break;
                }
                links++;
                if (weeds.HasComp(contact.EntityA == uid ? contact.EntityB : contact.EntityA))
                    weedLinks++;
            }
        }

        text.AppendLine($"combat-contacts: actors={actors} awake={awake} predicted={predicted} links={links} weedLinks={weedLinks} viewKnown={haveView} humanoidCenters={inViewHumans} xenoCenters={inViewXenos} truncated={truncated}; report-time mover links across maps, centers in base viewport before visibility checks");
    }
}
