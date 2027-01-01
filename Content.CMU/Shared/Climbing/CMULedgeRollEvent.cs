using Robust.Shared.Serialization;

namespace Content.Shared.CMU14.Climbing;

[Serializable, NetSerializable]
public sealed class CMULedgeRollEvent(NetEntity user) : EntityEventArgs
{
    public readonly NetEntity User = user;
}
