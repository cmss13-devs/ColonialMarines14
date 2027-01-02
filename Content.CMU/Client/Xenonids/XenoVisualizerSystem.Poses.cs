using Content.Shared._RMC14.Xenonids;
using Content.Shared._RMC14.Xenonids.Bulwark;
using Content.Shared._RMC14.Xenonids.Charge;
using Content.Shared._RMC14.Xenonids.Egg;
using Content.Shared._RMC14.Xenonids.Leap;
using Content.Shared._RMC14.Xenonids.Movement;
using Content.Shared._RMC14.Xenonids.Parasite;
using Content.Shared._RMC14.Xenonids.Zoom;
using Content.Shared.CMU14.Xenomorphs.Larva;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.Stunnable;
using Content.Shared.Throwing;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;

namespace Content.Client._RMC14.Xenonids;

public sealed partial class XenoVisualizerSystem
{
    // The engine takes System.Enum. Box each key once instead of once per xeno per check.
    internal static readonly Enum BaseKey = XenoVisualLayers.Base;
    private static readonly Enum FortifyKey = XenoVisualLayers.Fortify;
    private static readonly Enum CrestKey = XenoVisualLayers.Crest;
    private static readonly Enum BurrowKey = XenoVisualLayers.Burrow;
    private static readonly Enum OvipositorKey = XenoVisualLayers.Ovipositor;
    private static readonly Enum BloodyKey = BloodyLarvaVisuals.Bloody;
    private bool _refreshPoses = true;

    // Bind the inputs once per component lifetime. Read the final values directly after
    // prediction, including rollbacks that do not go through local input events.
    private readonly Dictionary<EntityUid, Pose> _poses = new();

    private readonly record struct Inputs(MobState State, bool Moving, bool Charging, bool Shield, string? Attached);

    private sealed class Pose(MetaDataComponent meta)
    {
        public readonly MetaDataComponent Meta = meta;
        public bool Dirty = true;
        public bool Animate;
        public SpriteComponent? Sprite;
        public AppearanceComponent? Appearance;
        public InputMoverComponent? Mover;
        public MobStateComponent? Mob;
        public ActiveXenoToggleChargingComponent? Charge;
        public XenoBulwarkComponent? Bulwark;
        public XenoZoomComponent? Zoom;
        public XenoOvipositorCapableComponent? Egg;
        public int Index;
        public SpriteComponent.Layer? Layer;
        public RSI? Sheet;
        public bool HasRunningArt;
        public RSI.StateId State;
        public Inputs Last;

        public Inputs Read() => new(Mob?.CurrentState ?? MobState.Alive,
            HasRunningArt && Mover?.HeldMoveButtons > MoveButtons.None && Mover.HeldMoveButtons != MoveButtons.Walk &&
            Zoom is not { Enabled: true, Speed: <= 0f }, Charge?.Stage > 0, Bulwark?.Encased == true, Egg?.AttachedState);
    }

    private void InitializePoses()
    {
        SubscribeLocalEvent<XenoComponent, ComponentStartup>(OnPoseStartup);
        SubscribeLocalEvent<XenoComponent, ComponentShutdown>(OnPoseShutdown);
        // Many of these components already have a lifecycle handler. Observe
        // structural changes centrally and rebind once after the whole state batch.
        EntityManager.ComponentAdded += OnPoseComponentAdded;
        EntityManager.ComponentRemoved += OnPoseComponentRemoved;
    }

    public override void Shutdown()
    {
        EntityManager.ComponentAdded -= OnPoseComponentAdded;
        EntityManager.ComponentRemoved -= OnPoseComponentRemoved;
        _poses.Clear();
        base.Shutdown();
    }

    private void OnPoseComponentAdded(AddedComponentEventArgs args) => InvalidatePose(args.BaseArgs);

    private void OnPoseComponentRemoved(RemovedComponentEventArgs args)
    {
        if (!args.Terminating)
            InvalidatePose(args.BaseArgs);
    }

    private void OnPoseStartup(Entity<XenoComponent> ent, ref ComponentStartup args)
    {
        _poses[ent.Owner] = new Pose(MetaData(ent.Owner));
        _refreshPoses = true;
    }

    private void OnPoseShutdown(Entity<XenoComponent> ent, ref ComponentShutdown args) => _poses.Remove(ent.Owner);

    private void InvalidatePose(ComponentEventArgs args)
    {
        if (!_poses.TryGetValue(args.Owner, out var pose) ||
            args.Component is not (InputMoverComponent or MobStateComponent or XenoAnimateMovementComponent or
                ActiveXenoToggleChargingComponent or XenoBulwarkComponent or XenoZoomComponent or
                XenoOvipositorCapableComponent or XenoAttachedOvipositorComponent or ThrownItemComponent or
                XenoLeapingComponent or ParasiteSpentComponent or KnockedDownComponent or
                SpriteComponent or AppearanceComponent))
            return;
        pose.Dirty = true;
        _refreshPoses = true;
    }

    private void Bind(EntityUid uid, Pose pose)
    {
        pose.Animate = _animateQuery.HasComp(uid);
        pose.Dirty = false;
        pose.Layer = null;
        TryComp(uid, out pose.Sprite);
        TryComp(uid, out pose.Appearance);
        TryComp(uid, out pose.Mover);
        TryComp(uid, out pose.Mob);
        TryComp(uid, out pose.Charge);
        TryComp(uid, out pose.Bulwark);
        TryComp(uid, out pose.Zoom);
        TryComp(uid, out pose.Egg);
    }

    internal int RefreshPredictedPoses()
    {
        if (!_refreshPoses)
            return 0;

        _refreshPoses = false;
        var resolved = 0;
        foreach (var (uid, pose) in _poses)
        {
            if (pose.Meta.EntityPaused)
                continue;
            if (pose.Dirty)
                Bind(uid, pose);
            if (!pose.Animate && RefreshPose(uid, pose))
                resolved++;
        }
        return resolved;
    }

    private bool RefreshPose(EntityUid uid, Pose pose)
    {
        if (pose.Dirty || pose.Sprite is not { Deleted: false } || pose.Appearance is not { Deleted: false })
            Bind(uid, pose);
        if (pose.Sprite is not { } sprite || pose.Appearance == null)
            return false;

        // The engine advances the RSI animation and direction independently. A turn
        // does not restart a run cycle or require reapplying the same base state.
        if (pose.Layer != null && pose.Sheet == sprite.BaseRSI && pose.Index < sprite.LayerData.Count &&
            sprite.LayerData[pose.Index] == pose.Layer && pose.Layer.State == pose.State && pose.Last == pose.Read())
            return false;

        UpdateSprite((uid, sprite, pose.Mob, pose.Appearance, pose.Mover, null));
        pose.Sheet = sprite.BaseRSI;
        pose.HasRunningArt = pose.Sheet?.TryGetState("running", out _) == true;
        pose.Last = pose.Read();
        pose.Layer = SpriteSystem.LayerMapTryGet((uid, sprite), BaseKey, out pose.Index, false)
            ? sprite.LayerData[pose.Index] : null;
        if (pose.Layer != null)
            pose.State = pose.Layer.State;
        return true;
    }
}
