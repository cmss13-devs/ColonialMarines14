using System.Numerics;
using Content.Client.Animations;

namespace Content.Client.Weapons.Melee;

public sealed partial class MeleeWeaponSystem
{
    private readonly Dictionary<EntityUid, (Vector2 Position, Angle Rotation)> _effectSources = new();

    private void FollowCombatEffects()
    {
        // Several live flashes can follow the same automatic weapon. Resolve its
        // full parent chain once for this frame. Every flash keeps its firing angle.
        _effectSources.Clear();
        var query = EntityQueryEnumerator<TrackUserComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var track, out var xform))
        {
            if (track.User is not { } user)
                continue;
            if (!_effectSources.TryGetValue(user, out var source))
            {
                if (TerminatingOrDeleted(user))
                    continue;
                source = TransformSystem.GetWorldPositionRotation(user);
                _effectSources.Add(user, source);
            }

            var target = source.Position;
            if (track.Offset != Vector2.Zero)
                target += TransformSystem.GetWorldRotation(xform).RotateVec(track.Offset);
            if (track.OriginOffset is { } origin && origin != Vector2.Zero)
                target += source.Rotation.RotateVec(origin);
            TransformSystem.SetWorldPosition((uid, xform), target);
        }
    }
}
