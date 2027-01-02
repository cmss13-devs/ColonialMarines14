using Robust.Shared.GameStates;
using Robust.Shared.Map;
using Robust.Shared.Serialization;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared._RMC14.Dropship.Weapon;

/// <summary>One committed M90 burst per gunnery console. Clients only send the tile and a trigger press.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause]
public sealed partial class CMUMohawkAimComponent : Component
{
    public static readonly TimeSpan Sweep = TimeSpan.FromSeconds(1.6);
    public static readonly TimeSpan Window = TimeSpan.FromMilliseconds(220);
    public const int MissScatter = 4;

    [DataField, AutoNetworkedField]
    public int Id;

    [DataField, AutoNetworkedField]
    public bool First;

    [DataField, AutoNetworkedField]
    public EntityUid Gunner;

    [DataField, AutoNetworkedField]
    public EntityCoordinates Point;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoNetworkedField, AutoPausedField]
    public TimeSpan StartedAt;

    [DataField, AutoNetworkedField]
    public TimeSpan WindowStart;

    // Server-side identity checks for a changed mark, weapon, or magazine.
    public NetEntity Target;
    public EntityUid Weapon;
    public EntityUid Ammo;
    public Vector2i Offset;
}

[Serializable, NetSerializable]
public sealed class CMUMohawkAimMsg(bool first, NetEntity target, Vector2i offset) : BoundUserInterfaceMessage
{
    public readonly bool First = first;
    public readonly NetEntity Target = target;
    public readonly Vector2i Offset = offset;
}

[Serializable, NetSerializable]
public sealed class CMUMohawkTriggerMsg(int id) : BoundUserInterfaceMessage
{
    public readonly int Id = id;
}
