using System.Numerics;
using Content.Client._RMC14.Interaction;
using Content.Client.Clickable;
using Robust.Client.ComponentTrees;
using Robust.Client.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Physics;

namespace Content.Client.Gameplay;

public partial class GameplayStateBase
{
    /// <summary>
    /// Fade only needs the matching sprites and, for ordinary mouse hover, the
    /// bottom of the click stack. Preserve the click sort's tie breakers without
    /// allocating a complete hit list or sorting it on every frame.
    /// </summary>
    internal EntityUid? CMUCollectFadeTargets<T>(MapCoordinates coordinates, EntityQuery<T> fades,
        List<EntityUid> targets, bool ignoreTransparency, bool findBottom) where T : class, IComponent
    {
        targets.Clear();
        if (_entityManager.System<CMU14.ThreeD.Scene.CMU3DLiveSceneSystem>().TryFirstPersonAim(out var aim, out var target)
            && aim == coordinates && target is { } firstPerson)
        {
            if (fades.HasComp(firstPerson))
                targets.Add(firstPerson);
            return firstPerson;
        }

        if (_eyeManager.CurrentEye is not { } eye)
            return null;

        var click = new CMUClickQuery(
            _entityManager.System<ClickableSystem>(),
            _entityManager.System<RMCClientInteractionSystem>(),
            _playerManager.LocalEntity,
            coordinates.Position,
            eye,
            _comparer);
        var state = new CMUFadeQuery<T>(click, fades, targets, ignoreTransparency, findBottom);
        _entityManager.System<SpriteTreeSystem>().QueryAabb(
            ref state,
            static (ref CMUFadeQuery<T> query, in ComponentTreeEntry<SpriteComponent> entry) =>
            {
                var fade = query.Fades.HasComp(entry.Uid);
                if (!fade && !query.FindBottom)
                    return true;

                ref var pick = ref query.Click;
                if (!query.IgnoreTransparency &&
                    pick.Interaction.IsInteractionTransparency(entry.Uid, pick.Viewer, pick.Eye))
                    return true;

                if (!pick.Clickable.CheckClick((entry.Uid, null, entry.Component, entry.Transform),
                        pick.Position, pick.Eye, false, out var depth, out var order, out var bottom))
                    return true;

                if (fade)
                    query.Targets.Add(entry.Uid);

                // A non-fading sprite underneath a fading sprite still counts.
                var hit = (entry.Uid, depth, order, bottom);
                if (query.FindBottom && (!pick.Found || pick.Comparer.Compare(hit, pick.Best) > 0))
                {
                    pick.Found = true;
                    pick.Best = hit;
                }
                return true;
            },
            coordinates.MapId,
            Box2.CenteredAround(coordinates.Position, Vector2.One));
        return state.Click.Found ? state.Click.Best.Uid : null;
    }

    private struct CMUFadeQuery<T>(CMUClickQuery click, EntityQuery<T> fades, List<EntityUid> targets,
        bool ignoreTransparency, bool findBottom) where T : class, IComponent
    {
        public CMUClickQuery Click = click;
        public readonly EntityQuery<T> Fades = fades;
        public readonly List<EntityUid> Targets = targets;
        public readonly bool IgnoreTransparency = ignoreTransparency;
        public readonly bool FindBottom = findBottom;
    }
}
