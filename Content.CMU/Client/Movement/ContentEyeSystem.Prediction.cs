using Content.Shared.Movement.Components;
using Robust.Shared.Graphics;

namespace Content.Client.Movement.Systems;

public sealed partial class ContentEyeSystem
{
    // A scope, cursor or Z offset can affect a replayed local interaction.
    // Other eyes get their final offset in FrameUpdate. If a camera has been
    // handed off, leave the full update in place for the alternate view.
    internal bool CMUTryReplayLocalEye(EntityUid? local, IEye current)
    {
        if (local is not { } uid ||
            !TryComp(uid, out EyeComponent? eye) ||
            !ReferenceEquals(eye.Eye, current) ||
            !HasComp<ContentEyeComponent>(uid) ||
            !TryComp(uid, out MetaDataComponent? meta) ||
            (meta.Flags & MetaDataFlags.Detached) != 0)
            return false;

        UpdateEyeOffset((uid, eye));
        return true;
    }
}
