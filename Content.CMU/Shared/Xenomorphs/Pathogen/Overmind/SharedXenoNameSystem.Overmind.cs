namespace Content.Shared._RMC14.Xenonids.Name;

public abstract partial class SharedXenoNameSystem
{
    public void TransferXenoName(EntityUid oldXeno, EntityUid newXeno)
    {
        TransferName(oldXeno, newXeno);
    }
}
