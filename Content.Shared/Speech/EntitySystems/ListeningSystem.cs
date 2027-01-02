using Content.Shared.Chat;
using Content.Shared.CMU14.CIA; // CMU14
using Content.Shared.Speech.Components;
using Content.Shared._RMC14.Xenonids;
using Content.Shared._RMC14.Mentor.ImaginaryFriend; // CMU14

namespace Content.Shared.Speech.EntitySystems;

/// <summary>
/// This system redirects local chat messages to listening entities (e.g., radio microphones).
/// </summary>
public sealed partial class ListeningSystem : EntitySystem
{
    [Dependency] private SharedTransformSystem _xforms = default!;

    [SubscribeLocalEvent]
    private void OnSpeak(EntitySpokeEvent ev)
    {
        PingListeners(ev.Source, ev.Message, ev.ObfuscatedMessage);
    }

    /// <summary>
    /// Sends a speech message to entities listening within range.
    /// </summary>
    public void PingListeners(EntityUid source, string message, string? obfuscatedMessage)
    {
        // CMU14: microphones rebroadcast as the receiver, losing the private recipient filter.
        // CMU14: if (HasComp<XenoComponent>(source) || HasComp<ImaginaryFriendComponent>(source))
        if (HasComp<ImaginaryFriendComponent>(source))
            return;
        var xeno = HasComp<XenoComponent>(source); // CMU14

        // TODO whispering / audio volume? Microphone sensitivity?
        // for now, whispering just arbitrarily reduces the listener's max range.

        var sourceXform = Transform(source);
        var sourcePos = _xforms.GetWorldPosition(sourceXform);

        var attemptEv = new ListenAttemptEvent(source);
        var ev = new ListenEvent(message, source);
        var obfuscatedEv = obfuscatedMessage == null ? null : new ListenEvent(obfuscatedMessage, source);
        var query = EntityQueryEnumerator<ActiveListenerComponent, TransformComponent>();

        while(query.MoveNext(out var listenerUid, out var listener, out var xform))
        {
            // CMU14: if (xform.MapID != sourceXform.MapID)
            if (xform.MapID != sourceXform.MapID || (xeno && !HasComp<CMUCIABugComponent>(listenerUid))) // CMU14
                continue;

            // range checks
            // TODO proper speech occlusion
            var distance = (sourcePos - _xforms.GetWorldPosition(xform)).LengthSquared();
            if (distance > listener.Range * listener.Range)
                continue;

            RaiseLocalEvent(listenerUid, attemptEv);
            if (attemptEv.Cancelled)
            {
                attemptEv.Uncancel();
                continue;
            }

            // CMU14 The listening device uses the squared whisper radius.
            // if (obfuscatedEv != null && distance > SharedChatSystem.WhisperClearRange)
            var clear = SharedChatSystem.WhisperClearRange;
            if (obfuscatedEv != null && distance > (HasComp<CMUCIABugComponent>(listenerUid) ? clear * clear : clear))
                RaiseLocalEvent(listenerUid, obfuscatedEv);
            else
                RaiseLocalEvent(listenerUid, ev);
        }
    }
}
