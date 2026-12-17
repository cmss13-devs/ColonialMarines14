using Robust.Shared.Serialization;

namespace Content.Shared.CMU14.CorporateRelations;

[Serializable, NetSerializable]
public enum CMUInternalAffairsTabletUi
{
    Key,
}

/// <summary>
///     One member of WY staff on the site, as the tablet lists them.
/// </summary>
[Serializable, NetSerializable]
public sealed record CMUInternalAffairsStaff(NetEntity Entity, string Name, string Job, string Department, bool Suspended);

[Serializable, NetSerializable]
public sealed class CMUInternalAffairsTabletBuiState(List<CMUInternalAffairsStaff> staff) : BoundUserInterfaceState
{
    public readonly List<CMUInternalAffairsStaff> Staff = staff;
}

[Serializable, NetSerializable]
public sealed class CMUInternalAffairsSetSuspendedBuiMsg(NetEntity target, bool suspend) : BoundUserInterfaceMessage
{
    public readonly NetEntity Target = target;
    public readonly bool Suspend = suspend;
}
