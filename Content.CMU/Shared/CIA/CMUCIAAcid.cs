namespace Content.Shared._RMC14.Xenonids.Acid;

public abstract partial class SharedXenoAcidSystem
{
    public bool CMUIsAcidProof(EntityUid uid) => TryComp<CorrodibleComponent>(uid, out var comp) && !comp.IsCorrodible;
}
