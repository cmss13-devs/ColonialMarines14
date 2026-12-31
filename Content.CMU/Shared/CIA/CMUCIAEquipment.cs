using Content.Shared.ActionBlocker;
using Content.Shared.Actions;
using Content.Shared.Movement.Events;
using Content.Shared.Speech;
using Content.Shared.DoAfter;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared.CMU14.CIA;

[RegisterComponent, NetworkedComponent]
public sealed partial class CMUCIABinocularComponent : Component
{
    // Client-side cache only. The item's ItemToggle is authoritative.
    public bool RenderedDown;
    public EntityUid RenderedParent;
    public EntityUid? Wearer;
    public EntityUid? ActionEntity;
    public int LastCharge = -1;
}

public sealed partial class CMUCIAToggleNVGEvent : InstantActionEvent;

[RegisterComponent]
public sealed partial class CMUCIACaseComponent : Component
{
    [DataField] public int Points = 200;
    [DataField] public int Capacity = 300;
    [DataField] public bool Covert;
    [DataField] public Dictionary<EntProtoId, int> Goods = new();
    [DataField] public Dictionary<EntProtoId, EntProtoId> Exchange = new();
    public TimeSpan NextVend;
}

[RegisterComponent]
public sealed partial class CMUCIATokenComponent : Component
{
    [DataField] public int Points;
}

[RegisterComponent]
public sealed partial class CMUCIACarbonComponent : Component
{
    [DataField] public bool Used;
}

[RegisterComponent]
public sealed partial class CMUCIABookComponent : Component;

[RegisterComponent]
public sealed partial class CMUCIATunerComponent : Component;

[RegisterComponent]
public sealed partial class CMUCIAClothComponent : Component
{
    [DataField] public int Uses = 8;
    public EntityUid? Target;
}

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(true)]
public sealed partial class CMUCIABugComponent : Component
{
    [DataField, AutoNetworkedField] public EntProtoId? Disguise;
    [DataField] public string Label = "CIA";
    [DataField] public CMUCIABugMode Mode = CMUCIABugMode.Both;
    public TimeSpan Started;
    public readonly List<string> Transcript = new();
}

public enum CMUCIABugMode : byte { Both, Radio, Record }

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(true)]
public sealed partial class CMUCIAPlateComponent : Component
{
    [DataField, AutoNetworkedField] public float Durability = 100;
}

[RegisterComponent, NetworkedComponent]
public sealed partial class CMUCIARestrainedComponent : Component
{
    public EntityUid Cloth;
    public EntityUid User;
    public TimeSpan Expires;
    public EntityUid? Cover;
}

public sealed partial class CMUCIARestraintSystem : EntitySystem
{
    [Dependency] private ActionBlockerSystem _blocker = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<CMUCIARestrainedComponent, UpdateCanMoveEvent>((_, grip, args) =>
        {
            if (grip.LifeStage <= ComponentLifeStage.Running)
                args.Cancel();
        });
        SubscribeLocalEvent<CMUCIARestrainedComponent, SpeakAttemptEvent>((_, _, args) => args.Cancel());
        SubscribeLocalEvent<CMUCIARestrainedComponent, ComponentStartup>((uid, _, _) => _blocker.UpdateCanMove(uid));
        SubscribeLocalEvent<CMUCIARestrainedComponent, ComponentShutdown>((uid, _, ref _) => _blocker.UpdateCanMove(uid));
    }
}

[Serializable, NetSerializable]
public enum CMUCIACaseUi : byte { Key }

[Serializable, NetSerializable]
public sealed class CMUCIACaseState(int points, int capacity, Dictionary<string, int> goods) : BoundUserInterfaceState
{
    public readonly int Points = points;
    public readonly int Capacity = capacity;
    public readonly Dictionary<string, int> Goods = goods;
}

[Serializable, NetSerializable]
public sealed class CMUCIAVendMessage(string product) : BoundUserInterfaceMessage
{
    public readonly string Product = product;
}

[Serializable, NetSerializable]
public sealed partial class CMUCIAToolDoAfterEvent : SimpleDoAfterEvent;
