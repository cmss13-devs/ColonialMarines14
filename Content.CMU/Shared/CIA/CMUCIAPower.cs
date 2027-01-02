namespace Content.Shared._RMC14.Power;

public abstract partial class SharedRMCPowerSystem
{
    public void CMUUnlockPanel(Entity<RMCApcComponent> apc)
    {
        if (!apc.Comp.Locked)
            return;
        apc.Comp.Locked = false;
        Dirty(apc);
    }
}
